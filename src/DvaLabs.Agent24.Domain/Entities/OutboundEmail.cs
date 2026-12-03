using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// E-mail en attente d'envoi (table d'outbox, même principe qu'<see cref="ExternalEvent"/>).
/// Volontairement NON tenant : il sert avant toute connexion (activation, mot de passe oublié),
/// donc ni filtre ni clé de tenant.
/// Les corps peuvent contenir un code ou un lien : ils sont vidés dès l'envoi (ou l'abandon).
/// La ligne n'est gardée que quelques jours pour le diagnostic, puis purgée par le worker.
/// </summary>
public sealed class OutboundEmail : Entity
{
    public const int RecipientMaxLength = 320;
    public const int SubjectMaxLength = 255;
    public const int LastErrorMaxLength = 500;

    public string Recipient { get; private set; }
    public string Subject { get; private set; }
    /// <summary>Corps HTML ; nul une fois l'e-mail envoyé ou abandonné (il peut contenir un code ou un lien).</summary>
    public string? HtmlBody { get; private set; }
    /// <summary>Corps texte ; nul une fois l'e-mail envoyé ou abandonné.</summary>
    public string? TextBody { get; private set; }
    /// <summary>Nombre de tentatives d'envoi échouées.</summary>
    public int Attempts { get; private set; }
    /// <summary>Dernière cause d'échec (type d'erreur uniquement : jamais d'adresse ni de contenu).</summary>
    public string? LastError { get; private set; }
    /// <summary>Échéance de la prochaine tentative (attente croissante après chaque échec).</summary>
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public DateTimeOffset? AbandonedAt { get; private set; }

    // Réservé à EF Core : le constructeur public ne peut pas relire une ligne dont les corps ont été vidés.
    private OutboundEmail()
    {
        Recipient = string.Empty;
        Subject = string.Empty;
    }

    public OutboundEmail(string recipient, string subject, string htmlBody, string textBody, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(recipient) || recipient.Trim().Length > RecipientMaxLength)
            throw new ArgumentException("Le destinataire est obligatoire (320 caractères maximum).", nameof(recipient));
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > SubjectMaxLength)
            throw new ArgumentException("L'objet est obligatoire (255 caractères maximum).", nameof(subject));
        if (string.IsNullOrWhiteSpace(htmlBody))
            throw new ArgumentException("Le corps HTML est obligatoire.", nameof(htmlBody));
        if (string.IsNullOrWhiteSpace(textBody))
            throw new ArgumentException("Le corps texte est obligatoire.", nameof(textBody));

        Recipient = recipient.Trim();
        Subject = subject;
        HtmlBody = htmlBody;
        TextBody = textBody;
        // Npgsql n'accepte que des DateTimeOffset en UTC pour timestamptz.
        NextAttemptAt = now.ToUniversalTime();
    }

    /// <summary>Ni envoyé ni abandonné : le worker doit encore s'en occuper.</summary>
    public bool IsPending => SentAt is null && AbandonedAt is null;
    public bool IsSent => SentAt is not null;
    public bool IsAbandoned => AbandonedAt is not null;

    /// <summary>Marque l'e-mail envoyé et vide les corps (ils peuvent contenir un code).</summary>
    public void MarkSent(DateTimeOffset at)
    {
        EnsurePending();
        SentAt = at.ToUniversalTime();
        ClearBodies();
    }

    /// <summary>
    /// Enregistre un échec temporaire. Une nouvelle tentative est planifiée après <paramref name="retryDelay"/>,
    /// sauf si <paramref name="maxAttempts"/> est atteint : l'e-mail est alors abandonné (cause conservée).
    /// </summary>
    public void RecordFailure(string error, DateTimeOffset at, int maxAttempts, TimeSpan retryDelay)
    {
        EnsurePending();
        var cause = Shorten(error); // valider avant de modifier : un échec ne doit rien laisser à moitié changé
        Attempts++;
        LastError = cause;
        if (Attempts >= maxAttempts)
            GiveUp(at);
        else
            NextAttemptAt = at.ToUniversalTime() + retryDelay;
    }

    /// <summary>Abandon immédiat (échec inutile à rejouer : message invalide, refus définitif, réglages).</summary>
    public void Abandon(string error, DateTimeOffset at)
    {
        EnsurePending();
        var cause = Shorten(error);
        Attempts++;
        LastError = cause;
        GiveUp(at);
    }

    private void GiveUp(DateTimeOffset at)
    {
        AbandonedAt = at.ToUniversalTime();
        // Plus aucune raison de garder un code ou un lien : il serait de toute façon périmé.
        ClearBodies();
    }

    private void ClearBodies()
    {
        HtmlBody = null;
        TextBody = null;
    }

    private void EnsurePending()
    {
        if (!IsPending)
            throw new InvalidOperationException("L'e-mail n'est plus en attente d'envoi.");
    }

    private static string Shorten(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
            throw new ArgumentException("La cause de l'échec est obligatoire.", nameof(error));
        return error.Length <= LastErrorMaxLength ? error : error[..LastErrorMaxLength];
    }
}
