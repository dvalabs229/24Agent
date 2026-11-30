namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// Modèles des e-mails d'authentification : mise en page de marque commune, version HTML (CSS en ligne)
/// et version texte, textes en français. Chaque méthode renvoie un message prêt pour <see cref="IEmailOutbox"/>.
/// Règle de confidentialité : l'objet et le texte d'aperçu ne contiennent jamais le code ni le lien
/// (ils s'affichent sur l'écran verrouillé et restent après le vidage du corps).
/// </summary>
public interface IEmailTemplates
{
    /// <summary>Code d'activation du compte. <paramref name="validityMinutes"/> est la durée de validité du code (15 par décision).</summary>
    EmailMessage ActivationCode(string to, string code, int validityMinutes);

    /// <summary>
    /// Lien de réinitialisation du mot de passe. <paramref name="link"/> doit être une URL absolue http(s) ;
    /// <paramref name="validityMinutes"/> est la durée de validité du lien (30 par décision).
    /// </summary>
    EmailMessage PasswordResetLink(string to, string link, int validityMinutes);

    /// <summary>Notification : le mot de passe vient d'être modifié (prévient en cas d'accès frauduleux).</summary>
    EmailMessage PasswordChanged(string to);
}
