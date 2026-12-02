using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;

namespace DvaLabs.Agent24.Infrastructure.Auth;

public enum ForgotPasswordStep
{
    /// <summary>Demande prise en compte (que l'adresse ait un compte ou non) : le cookie de parcours est posé, aller sur « E-mail envoyé ».</summary>
    Sent,

    /// <summary>Saisie vide ou qui n'a pas la forme d'une adresse e-mail.</summary>
    InvalidEmail,

    /// <summary>Trop de demandes (par IP ou par adresse) ; réessayer après <see cref="ForgotPasswordOutcome.RetryAfter"/>.</summary>
    RateLimited,
}

public sealed record ForgotPasswordOutcome(ForgotPasswordStep Step, TimeSpan RetryAfter = default);

public enum ResendResetStep
{
    /// <summary>Nouvelle demande prise en compte : le délai repart de zéro (cookie mis à jour).</summary>
    Sent,

    /// <summary>Une demande vient d'être faite pour cette adresse : attendre <see cref="ResendResetOutcome.RetryAfter"/>.</summary>
    TooSoon,

    RateLimited,

    /// <summary>Plus de parcours valide (cookie absent, expiré, altéré) : retourner sur /forgot-password.</summary>
    NoJourney,
}

public sealed record ResendResetOutcome(ResendResetStep Step, TimeSpan RetryAfter = default);

/// <summary>Demande en cours, telle que l'écran « E-mail envoyé » la décrit.</summary>
/// <param name="Email">Adresse normalisée saisie (lue dans le cookie protégé, jamais dans l'URL).</param>
/// <param name="ResendAvailableAt">Instant où l'e-mail pourra être renvoyé (dernière demande + délai de la politique).</param>
public sealed record PasswordResetPending(string Email, DateTimeOffset ResendAvailableAt);

/// <summary>
/// Parcours « mot de passe oublié » côté écrans (A4.2a, ADR-015) : relie le service de réinitialisation au cookie de parcours.
/// Aucun résultat ici ne dépend de l'existence du compte : seuls l'adresse saisie, l'IP et le temps comptent.
/// Le SERVEUR impose le délai de renvoi (le service le suit par adresse) ; le cookie ne sert qu'à l'affichage du décompte.
/// </summary>
public sealed class PasswordResetJourney(IPasswordResetService resets, PendingActivation cookies, TimeProvider clock)
{
    /// <summary>Adresse telle que le parcours la mémorise : sans espaces autour, en minuscules (même adresse = même écran, même délai).</summary>
    public static string? Normalize(string? email)
    {
        var trimmed = email?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Étape « Mot de passe oublié ? » : demande le lien puis mémorise l'adresse. Délai de renvoi encore en cours : on va
    /// quand même sur « E-mail envoyé », dont le décompte reprend le temps réellement restant (réponse identique, rien n'est dit sur le compte).
    /// </summary>
    public async Task<ForgotPasswordOutcome> RequestAsync(string? email, string? ipAddress, CancellationToken ct = default)
    {
        var address = Normalize(email);
        if (address is null)
            return new ForgotPasswordOutcome(ForgotPasswordStep.InvalidEmail);

        var result = await resets.RequestAsync(address, ipAddress, ct);
        var now = clock.GetUtcNow();

        switch (result.Status)
        {
            case PasswordResetRequestStatus.Accepted:
                cookies.StartReset(address, now);
                return new ForgotPasswordOutcome(ForgotPasswordStep.Sent);

            case PasswordResetRequestStatus.TooSoon:
                cookies.StartReset(address, RequestedAtFor(now, result.RetryAfter));
                return new ForgotPasswordOutcome(ForgotPasswordStep.Sent);

            case PasswordResetRequestStatus.RateLimited:
                return new ForgotPasswordOutcome(ForgotPasswordStep.RateLimited, result.RetryAfter);

            default:
                return new ForgotPasswordOutcome(ForgotPasswordStep.InvalidEmail);
        }
    }

    /// <summary>La demande en cours, ou null sans cookie de parcours valide.</summary>
    public PasswordResetPending? Current()
    {
        var pending = cookies.CurrentReset();
        return pending is null
            ? null
            : new PasswordResetPending(pending.Email, pending.RequestedAt + PasswordResetPolicy.ResendCooldown);
    }

    /// <summary>« Renvoyer l'e-mail » : redemande le lien pour l'adresse du parcours. Trop tôt : le service répond « attendre », sans envoi.</summary>
    public async Task<ResendResetOutcome> ResendAsync(string? ipAddress, CancellationToken ct = default)
    {
        var pending = cookies.CurrentReset();
        if (pending is null)
            return new ResendResetOutcome(ResendResetStep.NoJourney);

        var result = await resets.RequestAsync(pending.Email, ipAddress, ct);
        switch (result.Status)
        {
            case PasswordResetRequestStatus.Accepted:
                cookies.StartReset(pending.Email, clock.GetUtcNow());
                return new ResendResetOutcome(ResendResetStep.Sent);

            case PasswordResetRequestStatus.TooSoon:
                return new ResendResetOutcome(ResendResetStep.TooSoon, result.RetryAfter);

            case PasswordResetRequestStatus.RateLimited:
                return new ResendResetOutcome(ResendResetStep.RateLimited, result.RetryAfter);

            default:
                // Adresse du cookie refusée : ne devrait pas arriver (elle a déjà été acceptée) ; on repart du formulaire.
                return new ResendResetOutcome(ResendResetStep.NoJourney);
        }
    }

    /// <summary>Instant de la demande d'origine, déduit du délai restant ; jamais dans le futur.</summary>
    private static DateTimeOffset RequestedAtFor(DateTimeOffset now, TimeSpan retryAfter)
    {
        var requestedAt = now + retryAfter - PasswordResetPolicy.ResendCooldown;
        return requestedAt > now ? now : requestedAt;
    }
}
