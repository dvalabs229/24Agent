using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

public sealed class Message : TenantEntity
{
    public Guid ConversationId { get; private set; }
    public MessageDirection Direction { get; private set; }
    public MessageSender Sender { get; private set; }
    public string Text { get; private set; }
    /// <summary>Identifiant du message côté canal : sert à l'idempotence (doublons de webhook).</summary>
    public string? ExternalMessageId { get; private set; }
    public MessageStatus Status { get; private set; }

    public Message(Guid tenantId, Guid conversationId, MessageDirection direction, MessageSender sender,
        string text, string? externalMessageId = null) : base(tenantId)
    {
        ConversationId = conversationId;
        Direction = direction;
        Sender = sender;
        Text = text ?? string.Empty;
        ExternalMessageId = externalMessageId;
        Status = direction == MessageDirection.Inbound ? MessageStatus.Delivered : MessageStatus.Pending;
    }

    public void MarkSent(string? externalMessageId = null)
    {
        Status = MessageStatus.Sent;
        if (externalMessageId is not null) ExternalMessageId = externalMessageId;
    }

    public void MarkFailed() => Status = MessageStatus.Failed;

    /// <summary>Date réelle du message (ex. horodatage du canal) plutôt que l'instant du traitement.</summary>
    public void StampAt(DateTimeOffset at) => CreatedAt = at.ToUniversalTime();
}
