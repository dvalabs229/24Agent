using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>Compte qui attend son activation, tel que l'écran /activate le décrit.</summary>
/// <param name="Email">Adresse du compte (relue en base : « Modifier l'e-mail » la change sans changer le cookie).</param>
/// <param name="ResendAvailableAt">Instant où un nouveau code peut être demandé ; null si aucun code n'a été émis.</param>
public sealed record PendingAccount(Guid UserId, string Email, DateTimeOffset? ResendAvailableAt);

public enum ActivationStep
{
    /// <summary>Code exact : compte activé et session ouverte (cookie posé par cet appel).</summary>
    Succeeded,

    /// <summary>Plus de parcours valide (cookie absent, expiré, compte disparu ou déjà activé) : renvoyer vers la connexion.</summary>
    NoJourney,

    /// <summary>Saisie qui n'a pas la forme d'un code (pas 6 chiffres) : rien n'a été vérifié ni compté.</summary>
    MalformedCode,

    /// <summary>Code faux ; <see cref="ActivationAttempt.AttemptsRemaining"/> dit combien d'essais restent.</summary>
    WrongCode,

    /// <summary>Code périmé, ou jamais émis : en demander un nouveau.</summary>
    Expired,

    /// <summary>Essais épuisés : le code est invalidé, même le bon ne marche plus. En demander un nouveau.</summary>
    Blocked,

    /// <summary>Trop de tentatives récentes ; réessayer après <see cref="ActivationAttempt.RetryAfter"/>.</summary>
    RateLimited,
}

public sealed record ActivationAttempt(ActivationStep Step, int? AttemptsRemaining = null, TimeSpan RetryAfter = default)
{
    public bool Succeeded => Step == ActivationStep.Succeeded;
}

/// <summary>
/// Parcours d'activation vu de l'écran /activate (A3.4) : relie le cookie protégé (PendingActivation, qui ne porte que
/// l'identifiant de l'utilisateur) aux services d'activation (qui travaillent sur l'adresse e-mail).
/// Règle centrale : l'adresse e-mail ne vient JAMAIS de la requête, toujours du compte désigné par le cookie ; une page
/// ne peut donc pas viser le code d'un autre compte. Aucun journal ne contient d'adresse ni de code.
/// Suppose une requête HTTP (cookies) : à utiliser depuis une page à rendu statique.
/// </summary>
public sealed class ActivationJourney(
    PendingActivation pending,
    IAccountActivationService activation,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    AppDbContext db)
{
    /// <summary>
    /// Le compte du parcours en cours, ou null. Un cookie qui ne désigne plus un compte à activer (compte purgé, déjà activé
    /// depuis un autre appareil) est supprimé : il ne servirait qu'à rediriger en boucle.
    /// </summary>
    public async Task<PendingAccount?> CurrentAsync(CancellationToken ct = default)
    {
        if (pending.Current() is not { } userId)
            return null;

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
        {
            pending.Clear();
            return null;
        }

        var code = await db.AuthCodes.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UserId == userId && c.Purpose == AuthCodePurpose.Activation, ct);
        DateTimeOffset? availableAt = code is null ? null : code.LastSentAt + ActivationCodePolicy.ResendCooldown;

        return new PendingAccount(userId, user.Email, availableAt);
    }

    /// <summary>
    /// Connexion réussie sur un compte non activé : mémorise le compte pour /activate. À n'appeler qu'APRÈS un mot de passe
    /// exact (LoginOutcome.NotActivated) : sans cela, on révélerait quelles adresses attendent une activation.
    /// Faux si le compte n'existe plus ou vient d'être activé : l'appelant retombe alors sur « identifiants incorrects ».
    /// </summary>
    public async Task<bool> StartForLoginAsync(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        var user = await userManager.FindByEmailAsync(email.Trim());
        if (user is not { EmailConfirmed: false })
            return false;

        pending.Start(user.Id);
        return true;
    }

    /// <summary>
    /// Vérifie le code saisi pour le compte du parcours. Succès : le compte est activé, la session ouverte (cookie de
    /// connexion) et le parcours terminé. Sinon la session n'est jamais ouverte, et le parcours continue
    /// (sauf NoJourney : il n'y en a plus).
    /// </summary>
    public async Task<ActivationAttempt> SubmitCodeAsync(string? code, string? ipAddress = null, CancellationToken ct = default)
    {
        var account = await CurrentAsync(ct);
        if (account is null)
            return new ActivationAttempt(ActivationStep.NoJourney);

        // Une saisie mal formée n'a rien « deviné » : elle ne consomme ni essai ni tentative du limiteur.
        // « 123 456 » est accepté (espaces retirés par TryNormalize).
        if (!CodeHasher.TryNormalize(code, out var normalized))
            return new ActivationAttempt(ActivationStep.MalformedCode);

        var result = await activation.VerifyAsync(account.Email, normalized, ipAddress, ct);
        switch (result.Status)
        {
            case VerifyStatus.Succeeded:
                return await SignInAsync(account, result.UserId);

            case VerifyStatus.InvalidCode:
                return new ActivationAttempt(ActivationStep.WrongCode, AttemptsRemaining: result.AttemptsRemaining);

            case VerifyStatus.Expired:
                return new ActivationAttempt(ActivationStep.Expired);

            case VerifyStatus.Blocked:
                return new ActivationAttempt(ActivationStep.Blocked);

            case VerifyStatus.RateLimited:
                return new ActivationAttempt(ActivationStep.RateLimited, RetryAfter: result.RetryAfter);

            default:
                // NoPendingAccount : activé entre-temps (autre onglet, autre appareil) ou compte purgé.
                pending.Clear();
                return new ActivationAttempt(ActivationStep.NoJourney);
        }
    }

    /// <summary>
    /// Renvoie un code au compte du parcours (60 s minimum entre deux envois, imposé par le service). Null : plus de parcours.
    /// Un envoi réussi prolonge le cookie : le code vit 15 minutes, le parcours doit durer au moins autant.
    /// </summary>
    public async Task<ResendCodeResult?> ResendAsync(string? ipAddress = null, CancellationToken ct = default)
    {
        var account = await CurrentAsync(ct);
        if (account is null)
            return null;

        var result = await activation.ResendAsync(account.Email, ipAddress, ct);
        if (result.Status == ResendStatus.NoPendingAccount)
        {
            pending.Clear();
            return null;
        }

        if (result.Status == ResendStatus.Sent)
            pending.Start(account.UserId);

        return result;
    }

    /// <summary>
    /// « Modifier l'e-mail » : corrige l'adresse du compte du parcours et envoie un nouveau code à la nouvelle adresse.
    /// Null : plus de parcours. Le cookie désigne l'utilisateur, pas l'adresse : il reste valable, et il est prolongé.
    /// </summary>
    public async Task<ChangeEmailResult?> ChangeEmailAsync(string? newEmail, string? ipAddress = null, CancellationToken ct = default)
    {
        var account = await CurrentAsync(ct);
        if (account is null)
            return null;

        var result = await activation.ChangeEmailAsync(account.Email, newEmail ?? string.Empty, ipAddress, ct);
        if (result.Status == ChangeEmailStatus.NoPendingAccount)
        {
            pending.Clear();
            return null;
        }

        if (result.Status == ChangeEmailStatus.Changed)
            pending.Start(account.UserId);

        return result;
    }

    private async Task<ActivationAttempt> SignInAsync(PendingAccount account, Guid? activatedUserId)
    {
        // Ceinture et bretelles : le service a activé le compte de cette adresse, qui doit être celui du cookie.
        var user = activatedUserId == account.UserId
            ? await userManager.FindByIdAsync(account.UserId.ToString())
            : null;

        if (user is null || !user.EmailConfirmed)
        {
            pending.Clear();
            return new ActivationAttempt(ActivationStep.NoJourney);
        }

        // Session persistante comme à la connexion (14 jours glissants). Le cookie est posé par cet appel : requête HTTP requise.
        await signInManager.SignInAsync(user, isPersistent: true);
        pending.Clear();
        return new ActivationAttempt(ActivationStep.Succeeded);
    }
}
