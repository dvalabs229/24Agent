namespace DvaLabs.Agent24.Application.Auth;

/// <summary>
/// Règles de la réinitialisation du mot de passe (ADR-015), source unique pour les services, le lien envoyé par e-mail
/// et les écrans : lien valable 30 minutes, à usage unique, une demande au plus toutes les 60 secondes par adresse.
/// </summary>
public static class PasswordResetPolicy
{
    public const int ValidityMinutes = 30;
    public const int ResendCooldownSeconds = 60;

    /// <summary>Page qui reçoit le lien (A4.2). Chemin relatif à <c>Auth:PublicBaseUrl</c>.</summary>
    public const string ResetPath = "/reset-password";

    /// <summary>Paramètres de requête du lien : identifiant opaque du compte (pas d'adresse e-mail dans l'URL) et jeton.</summary>
    public const string UserIdParameter = "uid";
    public const string TokenParameter = "token";

    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(ValidityMinutes);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(ResendCooldownSeconds);
}
