namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>Nature d'un échec d'envoi : elle décide si l'appelant (outbox) doit réessayer.</summary>
public enum EmailFailureKind
{
    /// <summary>Réglages e-mail absents ou invalides (corrigeables seulement par l'exploitant).</summary>
    Configuration,
    /// <summary>Message invalide (destinataire, objet ou corps) : inutile de réessayer.</summary>
    InvalidMessage,
    /// <summary>Identifiants SMTP refusés : inutile de réessayer sans changer les secrets.</summary>
    Authentication,
    /// <summary>Panne temporaire (réseau, délai dépassé, réponse SMTP 4xx) : réessayer plus tard.</summary>
    Transient,
    /// <summary>Refus définitif du serveur (réponse SMTP 5xx) : inutile de réessayer.</summary>
    Permanent,
}

/// <summary>
/// Échec d'envoi d'e-mail. Le message est générique et ne contient ni destinataire ni contenu :
/// il peut être journalisé tel quel.
/// </summary>
public sealed class EmailSendException : Exception
{
    public EmailSendException(EmailFailureKind kind, string message) : base(message)
    {
        Kind = kind;
    }

    public EmailFailureKind Kind { get; }

    /// <summary>Vrai si une nouvelle tentative a une chance d'aboutir.</summary>
    public bool IsTransient => Kind == EmailFailureKind.Transient;
}
