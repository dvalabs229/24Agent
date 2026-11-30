namespace DvaLabs.Agent24.Infrastructure.Options;

/// <summary>
/// Section « Email ». Production : relais SMTP Brevo (smtp-relay.brevo.com, 587, STARTTLS) ;
/// développement : Mailpit (localhost:1025, sans authentification ni TLS).
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    /// <summary>Identifiant SMTP. Vide = pas d'authentification (Mailpit).</summary>
    public string User { get; set; } = string.Empty;
    /// <summary>Fournie par les secrets (Email__Password), jamais dans le dépôt.</summary>
    public string Password { get; set; } = string.Empty;
    /// <summary>Adresse d'expédition ; en production, elle doit appartenir à un expéditeur validé chez Brevo.</summary>
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "24Agent";
    /// <summary>Exige STARTTLS (production). À false uniquement pour Mailpit en local.</summary>
    public bool UseStartTls { get; set; } = true;
    /// <summary>Délai réseau court : un relais lent ne doit pas bloquer le worker d'envoi.</summary>
    public int TimeoutSeconds { get; set; } = 15;
    /// <summary>
    /// URL absolue et publique du logo PNG des e-mails (les clients de messagerie ne peuvent pas lire un chemin local),
    /// par exemple https://app.exemple.com/brand/email/24agent-logo-email_3x.png. Vide ou invalide : la marque
    /// s'écrit en texte. Non vérifiée par Validate : un logo absent ne doit jamais empêcher l'envoi.
    /// </summary>
    public string LogoUrl { get; set; } = string.Empty;

    public bool HasCredentials => !string.IsNullOrEmpty(User);

    /// <summary>
    /// Liste les problèmes de configuration (vide si tout va bien). Les messages nomment les clés,
    /// jamais leurs valeurs, pour ne pas exposer de secret.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(Host))
            errors.Add("Email:Host est obligatoire.");
        if (Port is < 1 or > 65535)
            errors.Add("Email:Port doit être compris entre 1 et 65535.");
        if (!Mailing.EmailAddressParser.TryParse(FromAddress, out _))
            errors.Add("Email:FromAddress doit être une adresse e-mail valide.");
        if (FromName is not null && (FromName.Length > 100 || FromName.Any(char.IsControl)))
            errors.Add("Email:FromName est trop long (100 caractères maximum) ou contient des caractères de contrôle.");
        if (TimeoutSeconds is < 1 or > 120)
            errors.Add("Email:TimeoutSeconds doit être compris entre 1 et 120.");

        // Identifiant et mot de passe vont de pair.
        if (string.IsNullOrEmpty(User) != string.IsNullOrEmpty(Password))
            errors.Add("Email:User et Email:Password doivent être renseignés ensemble ou laissés vides tous les deux.");
        // Ne jamais envoyer d'identifiants sur une connexion non chiffrée.
        if (HasCredentials && !UseStartTls)
            errors.Add("Email:UseStartTls doit être activé lorsque Email:User est renseigné.");

        return errors;
    }
}
