namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>Actions d'authentification soumises à une limitation des tentatives (une politique par action).</summary>
public enum AuthAction
{
    Login,
    Register,
    Activate,
    ResendCode,
    ForgotPassword,
}

/// <summary>Résultat d'une demande de tentative. <see cref="RetryAfter"/> n'a de sens que si la tentative est refusée.</summary>
public readonly record struct AuthLimitResult(bool Allowed, TimeSpan RetryAfter)
{
    public static AuthLimitResult Permitted { get; } = new(true, TimeSpan.Zero);
}

/// <summary>
/// Limite les tentatives d'authentification par adresse IP et par e-mail (fenêtre glissante).
/// Complète le verrouillage Identity (par compte) et le rate limiting HTTP par IP : ici, la limite suit
/// l'action métier et l'adresse visée, même si l'attaquant change d'IP.
/// </summary>
public interface IAuthAttemptLimiter
{
    /// <summary>
    /// Réserve une tentative. Elle n'est comptée que si l'IP ET l'e-mail (s'il est fourni) sont sous leur seuil :
    /// une tentative refusée ne consomme rien, ni ne prolonge le blocage. Sans IP connue, une clé commune « inconnue »
    /// s'applique (le plus strict). Un e-mail vide n'est pas limité (la validation du formulaire le refusera).
    /// </summary>
    AuthLimitResult TryAcquire(AuthAction action, string? ipAddress, string? email);
}
