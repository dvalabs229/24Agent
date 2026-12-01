using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Activation par code, renvoi et changement d'adresse (ADR-015). Aucun journal ne contient d'adresse ni de code.
/// Aucun tenant requis : tout se passe avant la première connexion (AuthCode et utilisateurs ne sont pas filtrés par tenant).
/// </summary>
public sealed class AccountActivationService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    CodeHasher hasher,
    ActivationCodeIssuer issuer,
    IAuthAttemptLimiter limiter,
    TimeProvider clock) : IAccountActivationService
{
    private const AuthCodePurpose Purpose = AuthCodePurpose.Activation;

    public async Task<VerifyActivationResult> VerifyAsync(string email, string code, string? ipAddress = null, CancellationToken ct = default)
    {
        var limit = limiter.TryAcquire(AuthAction.Activate, ipAddress, email);
        if (!limit.Allowed)
            return VerifyActivationResult.TooManyAttempts(limit.RetryAfter);

        var user = await FindPendingUserAsync(email);
        if (user is null)
            return VerifyActivationResult.NothingToActivate();

        var stored = await db.AuthCodes.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UserId == user.Id && c.Purpose == Purpose, ct);

        // Jamais émis, ou déjà utilisé : il n'y a pas de code actif, l'utilisateur doit en demander un.
        if (stored is null || stored.IsConsumed)
            return VerifyActivationResult.CodeExpired();
        if (stored.IsLocked(ActivationCodePolicy.MaxAttempts))
            return VerifyActivationResult.TooManyWrongCodes();
        if (stored.IsExpired(clock.GetUtcNow()))
            return VerifyActivationResult.CodeExpired();

        // Une saisie mal formée (5 chiffres, lettres) n'a rien « deviné » : elle ne consomme pas d'essai.
        if (!CodeHasher.TryNormalize(code, out var normalized))
            return VerifyActivationResult.Invalid(ActivationCodePolicy.MaxAttempts - stored.Attempts);

        // L'essai est compté AVANT la comparaison, de façon atomique côté base : des requêtes parallèles ne peuvent pas
        // multiplier les tentatives en lisant toutes le même compteur. Le nom de table et de colonnes suit le modèle EF.
        var reserved = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"AuthCodes\" SET \"Attempts\" = \"Attempts\" + 1 WHERE \"Id\" = {stored.Id} AND \"ConsumedAt\" IS NULL AND \"Attempts\" < {ActivationCodePolicy.MaxAttempts}",
            ct);
        if (reserved == 0)
            return VerifyActivationResult.TooManyWrongCodes(); // les essais ont été épuisés (ou le code consommé) entre-temps

        if (!hasher.Verify(Purpose, user.Id, normalized, stored.CodeHash))
        {
            var attempts = await db.AuthCodes.AsNoTracking()
                .Where(c => c.Id == stored.Id)
                .Select(c => c.Attempts)
                .FirstAsync(ct);
            var remaining = ActivationCodePolicy.MaxAttempts - attempts;
            return remaining <= 0 ? VerifyActivationResult.TooManyWrongCodes() : VerifyActivationResult.Invalid(remaining);
        }

        return await ActivateAsync(user, stored.Id, ct);
    }

    public async Task<ResendCodeResult> ResendAsync(string email, string? ipAddress = null, CancellationToken ct = default)
    {
        var limit = limiter.TryAcquire(AuthAction.ResendCode, ipAddress, email);
        if (!limit.Allowed)
            return ResendCodeResult.TooManyAttempts(limit.RetryAfter);

        var user = await FindPendingUserAsync(email);
        if (user is null)
            return ResendCodeResult.NothingToSend();

        var current = await db.AuthCodes.FirstOrDefaultAsync(c => c.UserId == user.Id && c.Purpose == Purpose, ct);
        if (current is not null)
        {
            var wait = current.LastSentAt + ActivationCodePolicy.ResendCooldown - clock.GetUtcNow();
            if (wait > TimeSpan.Zero)
                return ResendCodeResult.WaitBeforeResending(wait);
        }

        try
        {
            if (current is null)
                await issuer.IssueFirstAsync(user, ct);
            else
                await issuer.ReissueAsync(user, current, ct);
        }
        catch (DbUpdateException)
        {
            // Course : un autre envoi vient d'écrire la ligne (index unique) ou de consommer le code.
            db.ChangeTracker.Clear();
            return ResendCodeResult.WaitBeforeResending(ActivationCodePolicy.ResendCooldown);
        }

        return ResendCodeResult.CodeSent();
    }

    public async Task<ChangeEmailResult> ChangeEmailAsync(string currentEmail, string newEmail, string? ipAddress = null, CancellationToken ct = default)
    {
        var target = newEmail?.Trim() ?? string.Empty;
        if (!EmailAddressParser.TryParse(target, out _))
            return ChangeEmailResult.Rejected(ChangeEmailStatus.InvalidEmail);

        // Envoyer un code à une adresse choisie par l'appelant est un envoi comme un autre : même politique que le renvoi,
        // comptée sur la NOUVELLE adresse (on protège le destinataire d'un envoi en rafale).
        var limit = limiter.TryAcquire(AuthAction.ResendCode, ipAddress, target);
        if (!limit.Allowed)
            return ChangeEmailResult.TooManyAttempts(limit.RetryAfter);

        var user = await FindPendingUserAsync(currentEmail);
        if (user is null)
            return ChangeEmailResult.Rejected(ChangeEmailStatus.NoPendingAccount);

        if (string.Equals(target, user.Email, StringComparison.OrdinalIgnoreCase))
            return ChangeEmailResult.Rejected(ChangeEmailStatus.SameEmail);

        if (await userManager.FindByEmailAsync(target) is { } other && other.Id != user.Id)
            return ChangeEmailResult.Rejected(ChangeEmailStatus.EmailAlreadyUsed);

        try
        {
            // Adresse, nom d'utilisateur (identique à l'adresse), nouveau code et e-mail : tout ou rien.
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // SetEmailAsync remet EmailConfirmed à false : sans effet ici, le compte n'est pas activé.
            var emailSet = await userManager.SetEmailAsync(user, target);
            var nameSet = emailSet.Succeeded ? await userManager.SetUserNameAsync(user, target) : emailSet;
            if (!nameSet.Succeeded)
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return nameSet.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName))
                    ? ChangeEmailResult.Rejected(ChangeEmailStatus.EmailAlreadyUsed)
                    : ChangeEmailResult.Rejected(ChangeEmailStatus.InvalidEmail);
            }

            var current = await db.AuthCodes.FirstOrDefaultAsync(c => c.UserId == user.Id && c.Purpose == Purpose, ct);
            if (current is null)
                await issuer.IssueFirstAsync(user, ct);
            else
                await issuer.ReissueAsync(user, current, ct); // l'ancien code (envoyé à l'ancienne adresse) est invalidé

            await tx.CommitAsync(ct);
            return ChangeEmailResult.EmailChanged(target);
        }
        catch (DbUpdateException)
        {
            // Course : le nom d'utilisateur vient d'être pris par un autre compte (index unique).
            db.ChangeTracker.Clear();
            if (await userManager.FindByEmailAsync(target) is { } owner && owner.Id != user.Id)
                return ChangeEmailResult.Rejected(ChangeEmailStatus.EmailAlreadyUsed);
            throw;
        }
    }

    /// <summary>Le compte n'est activé que si le code est consommé ET l'adresse confirmée, dans la même sauvegarde.</summary>
    private async Task<VerifyActivationResult> ActivateAsync(ApplicationUser user, Guid codeId, CancellationToken ct)
    {
        // Relu après la réservation de l'essai : on modifie la ligne telle qu'elle est maintenant en base.
        var row = await db.AuthCodes.FirstAsync(c => c.Id == codeId, ct);
        if (row.IsConsumed)
            return VerifyActivationResult.NothingToActivate();

        row.MarkConsumed(clock.GetUtcNow());
        user.EmailConfirmed = true;

        // Une seule sauvegarde : le code consommé et le compte activé sont enregistrés ensemble. ConsumedAt est un jeton de
        // concurrence : si une autre requête a consommé le code entre-temps, la sauvegarde échoue (usage unique garanti).
        var updated = await userManager.UpdateAsync(user);
        if (updated.Succeeded)
            return VerifyActivationResult.Activated(user.Id);

        db.ChangeTracker.Clear();
        if (updated.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure)))
            return VerifyActivationResult.NothingToActivate(); // un appel parallèle vient d'activer le compte

        throw new InvalidOperationException(
            "Activation du compte impossible : " + string.Join(", ", updated.Errors.Select(e => e.Code)));
    }

    /// <summary>Le compte de cette adresse, s'il attend son activation. Inconnu et déjà activé donnent la même réponse (null).</summary>
    private async Task<ApplicationUser?> FindPendingUserAsync(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var user = await userManager.FindByEmailAsync(email.Trim());
        return user is { EmailConfirmed: false } ? user : null;
    }
}
