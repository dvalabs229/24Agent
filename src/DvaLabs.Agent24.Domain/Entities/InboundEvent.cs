using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Événement reçu d'un canal (webhook), enregistré avant tout traitement (table d'outbox).
/// Unique par (canal, ExternalMessageId) : un webhook rejoué ne crée jamais de doublon.
/// </summary>
public sealed class InboundEvent : TenantEntity
{
    public Guid ChannelId { get; private set; }
    public string EventType { get; private set; }
    public string ExternalMessageId { get; private set; }
    /// <summary>Message normalisé (JSON). On ne garde pas le corps brut du fournisseur : il peut contenir des médias volumineux.</summary>
    public string Payload { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }

    public InboundEvent(Guid tenantId, Guid channelId, string eventType, string externalMessageId,
        string payload, DateTimeOffset receivedAt) : base(tenantId)
    {
        if (string.IsNullOrWhiteSpace(eventType))
            throw new ArgumentException("Le type d'événement est obligatoire.", nameof(eventType));
        if (string.IsNullOrWhiteSpace(externalMessageId))
            throw new ArgumentException("L'identifiant externe est obligatoire.", nameof(externalMessageId));

        ChannelId = channelId;
        EventType = eventType;
        ExternalMessageId = externalMessageId;
        Payload = payload ?? string.Empty;
        // Npgsql n'accepte que des DateTimeOffset en UTC pour timestamptz.
        ReceivedAt = receivedAt.ToUniversalTime();
    }

    public bool IsProcessed => ProcessedAt is not null;

    public void MarkProcessed(DateTimeOffset at) => ProcessedAt = at.ToUniversalTime();
}
