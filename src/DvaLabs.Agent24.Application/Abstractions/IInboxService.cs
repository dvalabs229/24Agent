using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Application.Abstractions;

public sealed record ConversationListItem(
    Guid Id,
    string ContactName,
    string? LastMessagePreview,
    DateTimeOffset LastMessageAt,
    int UnreadCount,
    ConversationMode Mode,
    bool NeedsAttention,
    string ChannelName);

public sealed record ConversationDetail(
    Guid Id,
    string ContactName,
    string? ContactPhone,
    string ChannelName,
    ConversationMode Mode,
    bool NeedsAttention,
    string? AttentionReason,
    int UnreadCount);

/// <summary>Pièce jointe vue par l'interface : ni clé de stockage ni référence du fournisseur (elles ne sortent jamais du serveur).</summary>
public sealed record MessageAttachmentView(Guid Id, MessageKind Kind, int? DurationSeconds);

/// <summary><paramref name="Text"/> est le texte ou la légende, vide pour un média sans légende.</summary>
public sealed record MessageView(
    Guid Id,
    MessageDirection Direction,
    MessageSender Sender,
    string Text,
    DateTimeOffset CreatedAt,
    MessageStatus Status,
    MessageKind Kind,
    IReadOnlyList<MessageAttachmentView> Attachments);

public sealed record SendMessageResult(bool Success, string? Error, MessageView? Message);

/// <summary>Lecture de la boîte de réception et envoi manuel, pour le tenant courant.</summary>
public interface IInboxService
{
    /// <summary>Conversations du tenant, la plus récente d'abord.</summary>
    Task<IReadOnlyList<ConversationListItem>> ListConversationsAsync(int take = 50, CancellationToken ct = default);

    /// <summary>Null si la conversation n'existe pas (ou appartient à un autre tenant).</summary>
    Task<ConversationDetail?> GetConversationAsync(Guid conversationId, CancellationToken ct = default);

    /// <summary>Les <paramref name="take"/> derniers messages, du plus ancien au plus récent.</summary>
    Task<IReadOnlyList<MessageView>> GetMessagesAsync(Guid conversationId, int take = 100, CancellationToken ct = default);

    Task MarkReadAsync(Guid conversationId, CancellationToken ct = default);

    /// <summary>
    /// Envoie un message écrit par le responsable. Le message est enregistré avant l'envoi (visible même en cas d'échec),
    /// et la conversation passe en mode Humain : l'agent se tait. Ne lève pas pour un échec d'envoi : voir le résultat.
    /// </summary>
    Task<SendMessageResult> SendMessageAsync(Guid conversationId, string text, CancellationToken ct = default);
}

public enum InboxEventKind { MessageReceived, MessageSent, ConversationRead }

public sealed record InboxEvent(Guid ConversationId, InboxEventKind Kind);

/// <summary>
/// Diffusion en mémoire des changements de la boîte de réception, par tenant (un seul serveur).
/// Les abonnés doivent revenir vite : ils lancent leur rafraîchissement sans l'attendre.
/// Passage à plusieurs serveurs : remplacer par LISTEN/NOTIFY PostgreSQL ou Redis.
/// </summary>
public interface IInboxNotifier
{
    IDisposable Subscribe(Guid tenantId, Func<InboxEvent, Task> handler);

    Task PublishAsync(Guid tenantId, InboxEvent inboxEvent);
}
