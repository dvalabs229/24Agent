using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Options;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Réinitialisation du mot de passe (ADR-015). Aucun journal ne contient d'adresse, de lien ni de jeton.
/// Aucun tenant requis : tout se passe avant la connexion.
/// Réponse neutre : tout ce qui est visible de l'extérieur (résultat, limitation, délai de renvoi) ne dépend que de l'adresse
/// saisie et de l'IP, jamais de l'existence du compte. Limite assumée (ADR-015) : un écart de temps de quelques millisecondes
/// subsiste entre adresse connue (jeton + file d'envoi) et inconnue ; le rate limiting le compense.
/// </summary>
public sealed class PasswordResetService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    CodeHasher hasher,
    IAuthAttemptLimiter limiter,
    IEmailTemplates templates,
    IEmailOutbox outbox,
    IOptions<AuthOptions> options,
    TimeProvider clock) : IPasswordResetService
{
    /// <summary>Au-delà de cet âge, une ligne de délai ne sert plus à rien (le délai est de 60 s) : elle est purgée à la demande suivante.</summary>
    private static readonly TimeSpan ThrottleRetention = TimeSpan.FromHours(1);

    /// <summary>Un jeton Identity fait quelques centaines de caractères ; au-delà, inutile de le décoder.</summary>
    private const int TokenMaxLength = 2048;

    public async Task<PasswordResetRequestResult> RequestAsync(string email, string? ipAddress = null, CancellationToken ct = default)
    {
        // Avant tout : une configuration absente est une erreur de déploiement, identique pour toutes les adresses
        // (elle ne doit jamais ne se produire que pour les comptes existants).
        var baseUrl = ResolveBaseUrl();

        var address = email?.Trim() ?? string.Empty;
        if (!EmailAddressParser.TryParse(address, out _))
            return PasswordResetRequestResult.Malformed();

        // Après la validation (une saisie invalide ne consomme pas de tentative), avant tout accès à la base.
        var limit = limiter.TryAcquire(AuthAction.ForgotPassword, ipAddress, address);
        if (!limit.Allowed)
            return PasswordResetRequestResult.TooManyAttempts(limit.RetryAfter);

        // Le créneau est pris pour TOUTE adresse valide, qu'elle ait un compte ou non : le délai ne trahit rien.
        var wait = await ClaimRequestSlotAsync(address, ct);
        if (wait > TimeSpan.Zero)
            return PasswordResetRequestResult.WaitBeforeRetrying(wait);

        var user = await userManager.FindByEmailAsync(address);
        if (user is { EmailConfirmed: true, Email: { Length: > 0 } recipient })
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var link = BuildLink(baseUrl, user.Id, token);
            await outbox.EnqueueAsync(templates.PasswordResetLink(recipient, link, PasswordResetPolicy.ValidityMinutes), ct);
        }

        return PasswordResetRequestResult.Neutral();
    }

    public async Task<bool> ValidateTokenAsync(Guid userId, string token, CancellationToken ct = default)
    {
        var user = await FindActivatedUserAsync(userId);
        return user is not null && await VerifyTokenAsync(user, token);
    }

    public async Task<string?> FindEmailForTokenAsync(Guid userId, string token, CancellationToken ct = default)
    {
        var user = await FindActivatedUserAsync(userId);
        if (user is not { Email: { Length: > 0 } email } || !await VerifyTokenAsync(user, token))
            return null;

        return email;
    }

    public async Task<PasswordResetResult> ResetAsync(Guid userId, string token, string newPassword, CancellationToken ct = default)
    {
        // Le jeton d'abord : un lien invalide ne doit rien apprendre de plus (ni règles de mot de passe, ni état du compte).
        var user = await FindActivatedUserAsync(userId);
        if (user is null || !await VerifyTokenAsync(user, token))
            return PasswordResetResult.BadToken();

        // Règles de mot de passe avant de toucher à la base : le jeton n'est pas consommé, la personne peut corriger et réessayer.
        var violations = PasswordRules.Validate(newPassword);
        if (violations.Count > 0)
            return PasswordResetResult.Rejected(violations.Select(PasswordRules.Describe).ToArray());

        try
        {
            // Mot de passe, sessions invalidées (nouveau SecurityStamp), compteur d'échecs et e-mail de notification : tout ou rien.
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Revérifie le jeton, applique les validateurs Identity, change le hachage ET le SecurityStamp : le lien, comme
            // toute session ouverte, cesse de valoir (le cookie est rejeté au prochain contrôle du SecurityStamp, 1 minute au plus).
            var reset = await userManager.ResetPasswordAsync(user, token, newPassword);
            if (!reset.Succeeded)
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return FromIdentityErrors(reset.Errors);
            }

            // Prouver la possession de la boîte e-mail suffit à lever un verrouillage dû à des essais ratés.
            await userManager.ResetAccessFailedCountAsync(user);
            await userManager.SetLockoutEndDateAsync(user, null);

            await outbox.EnqueueAsync(templates.PasswordChanged(user.Email!), ct);

            await tx.CommitAsync(ct);
            return PasswordResetResult.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Deux soumissions simultanées avec le même lien : l'autre a gagné, ce lien est déjà utilisé.
            db.ChangeTracker.Clear();
            return PasswordResetResult.BadToken();
        }
    }

    /// <summary>
    /// Prend le créneau de demande de cette adresse. Renvoie zéro si la demande peut partir, sinon le temps à attendre.
    /// La ligne est identifiée par le HMAC de l'adresse normalisée comme Identity (majuscules invariantes) : « Awa@x.com » et
    /// « awa@x.com » partagent le même délai.
    /// </summary>
    private async Task<TimeSpan> ClaimRequestSlotAsync(string address, CancellationToken ct)
    {
        var hash = hasher.HashAddress(userManager.NormalizeEmail(address) ?? address.ToUpperInvariant());
        var now = clock.GetUtcNow();

        var row = await db.PasswordResetThrottles.FirstOrDefaultAsync(t => t.AddressHash == hash, ct);
        if (row is not null)
        {
            var wait = row.RemainingCooldown(now, PasswordResetPolicy.ResendCooldown);
            if (wait > TimeSpan.Zero)
                return wait;
            row.MarkRequested(now);
        }
        else
        {
            db.PasswordResetThrottles.Add(new PasswordResetThrottle(hash, now));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Course : une demande parallèle pour la même adresse vient d'écrire la ligne (clé primaire) ou de la mettre à jour
            // (jeton de concurrence). Elle a pris le créneau : celle-ci attend le délai complet.
            db.ChangeTracker.Clear();
            return PasswordResetPolicy.ResendCooldown;
        }

        // Ménage au passage : sans cela, des adresses aléatoires feraient grossir la table sans fin.
        var cutoff = now - ThrottleRetention;
        await db.PasswordResetThrottles.Where(t => t.LastRequestedAt < cutoff).ExecuteDeleteAsync(ct);

        return TimeSpan.Zero;
    }

    /// <summary>
    /// Lien absolu vers la page de réinitialisation. La racine vient de la configuration (Auth:PublicBaseUrl), JAMAIS de la
    /// requête : un en-tête Host falsifié ferait pointer le lien vers le site d'un attaquant (empoisonnement du lien).
    /// </summary>
    private static string BuildLink(Uri baseUrl, Guid userId, string token)
    {
        var root = baseUrl.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return $"{root}{PasswordResetPolicy.ResetPath}"
               + $"?{PasswordResetPolicy.UserIdParameter}={userId:N}"
               + $"&{PasswordResetPolicy.TokenParameter}={Uri.EscapeDataString(token)}";
    }

    private Uri ResolveBaseUrl()
    {
        if (!AuthOptions.TryParsePublicBaseUrl(options.Value.PublicBaseUrl, requireHttps: false, out var baseUrl))
            throw new InvalidOperationException("Auth:PublicBaseUrl doit être une URL absolue http(s) pour construire le lien de réinitialisation.");
        return baseUrl;
    }

    /// <summary>Le compte, s'il existe et est activé. Un compte non activé n'a pas de mot de passe à réinitialiser.</summary>
    private async Task<ApplicationUser?> FindActivatedUserAsync(Guid userId)
    {
        if (userId == Guid.Empty) return null;
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user is { EmailConfirmed: true } ? user : null;
    }

    /// <summary>Vérifie le jeton sans le consommer. Un jeton vide, démesuré, mal formé, expiré ou déjà utilisé donne la même réponse (faux).</summary>
    private async Task<bool> VerifyTokenAsync(ApplicationUser user, string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > TokenMaxLength)
            return false;

        return await userManager.VerifyUserTokenAsync(
            user, AuthSetup.PasswordResetTokenProviderName, UserManager<ApplicationUser>.ResetPasswordTokenPurpose, token);
    }

    private static PasswordResetResult FromIdentityErrors(IEnumerable<IdentityError> identityErrors)
    {
        var list = identityErrors.ToList();
        // Jeton refusé à la revérification, ou ligne modifiée entre-temps (lien déjà utilisé par une requête parallèle).
        if (list.Any(e => e.Code is nameof(IdentityErrorDescriber.InvalidToken) or nameof(IdentityErrorDescriber.ConcurrencyFailure)))
            return PasswordResetResult.BadToken();

        // Distinct : plusieurs validateurs peuvent signaler le même problème.
        return PasswordResetResult.Rejected(list.Select(e => e.Description).Distinct().ToArray());
    }
}
