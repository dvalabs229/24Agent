using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Webhook brut reçu d'un canal ou d'un fournisseur de paiement, enregistré AVANT tout traitement (ADR-020).
/// Unique par (Source, SourceId, ExternalEventId) : un webhook rejoué ne crée jamais de doublon.
/// Le traitement est porté par la file de tâches ; l'événement garde seulement l'état de ce traitement.
/// </summary>
public sealed class ExternalEvent : TenantEntity
{
    public ExternalEventSource Source { get; private set; }
    /// <summary>Identifiant du canal ou du compte de paiement selon <see cref="Source"/> (pas de clé étrangère : référence polymorphe).</summary>
    public Guid SourceId { get; private set; }
    public string EventType { get; private set; }
    /// <summary>Identifiant de l'événement chez le fournisseur (ex. identifiant du message WhatsApp).</summary>
    public string ExternalEventId { get; private set; }
    /// <summary>Corps brut du webhook : le connecteur du canal le normalise au traitement. Contient du contenu client : jamais journalisé.</summary>
    public string Payload { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    /// <summary>Nombre de tentatives de traitement échouées.</summary>
    public int Attempts { get; private set; }
    /// <summary>Dernière cause d'échec (type d'erreur uniquement : jamais de contenu de message).</summary>
    public string? LastError { get; private set; }

    public ExternalEvent(Guid tenantId, ExternalEventSource source, Guid sourceId, string eventType,
        string externalEventId, string payload, DateTimeOffset receivedAt) : base(tenantId)
    {
        if (!Enum.IsDefined(source))
            throw new ArgumentException("L'origine de l'événement est inconnue.", nameof(source));
        if (sourceId == Guid.Empty)
            throw new ArgumentException("L'identifiant de la source est obligatoire.", nameof(sourceId));
        if (string.IsNullOrWhiteSpace(eventType))
            throw new ArgumentException("Le type d'événement est obligatoire.", nameof(eventType));
        if (string.IsNullOrWhiteSpace(externalEventId))
            throw new ArgumentException("L'identifiant externe est obligatoire.", nameof(externalEventId));

        Source = source;
        SourceId = sourceId;
        EventType = eventType;
        ExternalEventId = externalEventId;
        Payload = payload ?? string.Empty;
        // Npgsql n'accepte que des DateTimeOffset en UTC pour timestamptz.
        ReceivedAt = receivedAt.ToUniversalTime();
    }

    public bool IsProcessed => ProcessedAt is not null;

    public void MarkProcessed(DateTimeOffset at) => ProcessedAt = at.ToUniversalTime();

    /// <summary>
    /// Enregistre un échec. Une fois <paramref name="maxAttempts"/> atteint, l'événement est abandonné
    /// (marqué traité, cause conservée) pour ne pas être rejoué indéfiniment.
    /// </summary>
    public void RecordFailure(string error, DateTimeOffset at, int maxAttempts)
    {
        Attempts++;
        LastError = error.Length <= 500 ? error : error[..500];
        if (Attempts >= maxAttempts) MarkProcessed(at);
    }
}
