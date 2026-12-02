namespace DvaLabs.Agent24.Application.Auth;

/// <summary>Lecture du lien de réinitialisation reçu par e-mail (paramètres définis dans <see cref="PasswordResetPolicy"/>).</summary>
public static class PasswordResetLink
{
    /// <summary>
    /// Identifiant du compte tel que le lien le porte : 32 chiffres hexadécimaux sans tirets (format « N », voir PasswordResetService).
    /// Tout le reste (absent, tronqué, avec tirets, identifiant vide) est refusé : l'écran affiche alors « Lien expiré ».
    /// </summary>
    public static bool TryParseUserId(string? value, out Guid userId)
    {
        userId = Guid.Empty;
        return value is { Length: 32 } && Guid.TryParseExact(value, "N", out userId) && userId != Guid.Empty;
    }
}
