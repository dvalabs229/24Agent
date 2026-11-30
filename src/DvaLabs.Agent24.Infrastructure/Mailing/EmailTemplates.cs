using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Mailing;

/// <summary>
/// Gabarits des e-mails d'authentification (textes en français, sans jargon).
/// Sans état : singleton. Le logo vient de Email:LogoUrl ; sans URL valide, la marque s'écrit en texte.
/// </summary>
public sealed class EmailTemplates(IOptions<EmailOptions> options) : IEmailTemplates
{
    private const int MaxCodeLength = 32;

    public EmailMessage ActivationCode(string to, string code, int validityMinutes)
    {
        RequireRecipient(to);
        if (string.IsNullOrWhiteSpace(code) || code.Length > MaxCodeLength || code.Any(char.IsWhiteSpace))
            throw new ArgumentException("Le code est obligatoire (32 caractères maximum, sans espace).", nameof(code));
        RequireValidity(validityMinutes);

        // L'objet et l'aperçu ne contiennent pas le code : ils s'affichent sur l'écran verrouillé
        // et l'objet est conservé après l'envoi, alors que le corps est vidé.
        return Build(to, new EmailContent(
            Subject: "Votre code d’activation 24Agent",
            Preheader: "Voici le code pour activer votre compte 24Agent.",
            Heading: "Activez votre compte",
            Blocks:
            [
                new ParagraphBlock("Bonjour,"),
                new ParagraphBlock("Merci d’avoir créé votre compte 24Agent. Pour confirmer votre adresse e-mail, saisissez ce code dans la page d’activation :"),
                new CodeBlock(code),
                new ParagraphBlock($"Ce code est valable {Minutes(validityMinutes)}. Ne le communiquez à personne : l’équipe 24Agent ne vous le demandera jamais."),
            ],
            FooterReason: "Vous recevez cet e-mail parce que cette adresse a été utilisée pour créer un compte 24Agent. Si ce n’est pas vous, ignorez-le : le compte ne pourra pas être activé sans ce code."));
    }

    public EmailMessage PasswordResetLink(string to, string link, int validityMinutes)
    {
        RequireRecipient(to);
        // Seulement http(s) : un lien « javascript: » ou un guillemet glissé dans l'URL n'a rien à faire ici.
        if (!IsSafeHttpUrl(link))
            throw new ArgumentException("Le lien doit être une adresse web absolue (http ou https), sans espace.", nameof(link));
        RequireValidity(validityMinutes);

        return Build(to, new EmailContent(
            Subject: "Réinitialisez votre mot de passe 24Agent",
            Preheader: "Vous avez demandé à changer votre mot de passe 24Agent.",
            Heading: "Choisissez un nouveau mot de passe",
            Blocks:
            [
                new ParagraphBlock("Bonjour,"),
                new ParagraphBlock("Nous avons reçu une demande pour changer le mot de passe de votre compte 24Agent. Cliquez sur le bouton ci-dessous pour en choisir un nouveau."),
                new ButtonBlock("Choisir un nouveau mot de passe", link),
                new ParagraphBlock($"Ce lien est valable {Minutes(validityMinutes)} et ne peut servir qu’une seule fois."),
                new ParagraphBlock("Vous n’avez rien demandé ? Ignorez simplement cet e-mail : votre mot de passe actuel reste inchangé."),
            ],
            FooterReason: "Vous recevez cet e-mail parce qu’un changement de mot de passe a été demandé pour cette adresse sur 24Agent."));
    }

    public EmailMessage PasswordChanged(string to)
    {
        RequireRecipient(to);

        return Build(to, new EmailContent(
            Subject: "Votre mot de passe 24Agent a été modifié",
            Preheader: "Le mot de passe de votre compte vient d’être changé.",
            Heading: "Votre mot de passe a été modifié",
            Blocks:
            [
                new ParagraphBlock("Bonjour,"),
                new ParagraphBlock("Le mot de passe de votre compte 24Agent vient d’être modifié. Pour votre sécurité, vous avez été déconnecté de tous vos appareils : il faudra vous reconnecter avec le nouveau mot de passe."),
                new ParagraphBlock("Si c’est bien vous, vous n’avez rien d’autre à faire."),
                new ParagraphBlock("Si ce n’est pas vous, changez-le tout de suite : sur la page de connexion, choisissez « Mot de passe oublié ? »."),
            ],
            FooterReason: "Vous recevez cet e-mail pour vous prévenir d’un changement de sécurité sur votre compte 24Agent."));
    }

    private EmailMessage Build(string to, EmailContent content)
    {
        var (html, text) = EmailLayout.Render(content, ResolveLogoUrl());
        return new EmailMessage(to, content.Subject, html, text);
    }

    /// <summary>Logo configuré, s'il s'agit d'une URL web absolue ; sinon null (la marque s'écrit alors en texte).</summary>
    private string? ResolveLogoUrl()
    {
        var url = options.Value.LogoUrl?.Trim();
        return !string.IsNullOrEmpty(url) && IsSafeHttpUrl(url) ? url : null;
    }

    private static bool IsSafeHttpUrl(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.All(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && c is not ('"' or '<' or '>'))
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private static string Minutes(int count) => count == 1 ? "1 minute" : $"{count} minutes";

    private static void RequireRecipient(string to)
    {
        if (string.IsNullOrWhiteSpace(to))
            throw new ArgumentException("Le destinataire est obligatoire.", nameof(to));
    }

    private static void RequireValidity(int minutes)
    {
        if (minutes is < 1 or > 1440)
            throw new ArgumentOutOfRangeException(nameof(minutes), "La durée de validité doit être comprise entre 1 et 1440 minutes.");
    }
}
