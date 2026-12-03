using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Un message du fil (ADR-019). Se crée uniquement par les fabriques ci-dessous : chacune fixe la direction,
/// l'émetteur et le statut initial, et vérifie la cohérence entre le type, le texte et l'auteur.
/// Les médias sont portés par <see cref="MessageAttachment"/> ; <see cref="Text"/> en est alors la légende (éventuellement vide).
/// </summary>
public sealed class Message : TenantEntity
{
    public const int TextMaxLength = 8000;
    public const int MetadataMaxLength = 16000;

    public Guid ConversationId { get; private set; }
    public MessageDirection Direction { get; private set; }
    public MessageSender Sender { get; private set; }
    public MessageKind Kind { get; private set; }
    /// <summary>Le responsable qui a écrit le message depuis la console ; null pour le client, l'agent, le système, ou le propriétaire depuis son téléphone.</summary>
    public Guid? AuthorUserId { get; private set; }
    /// <summary>Texte du message, ou légende d'un média. Peut être vide pour un média.</summary>
    public string Text { get; private set; }
    /// <summary>Identifiant du message côté canal : sert à l'idempotence (doublons de webhook).</summary>
    public string? ExternalMessageId { get; private set; }
    /// <summary>Message cité (réponse). Doit appartenir à la même conversation : vérifié par le service qui l'enregistre.</summary>
    public Guid? ReplyToMessageId { get; private set; }
    /// <summary>Données complémentaires propres au canal (JSON valide). Jamais de secret : lues par l'interface et l'agent.</summary>
    public string? MetadataJson { get; private set; }
    public MessageStatus Status { get; private set; }

    // Constructeur utilisé aussi par EF Core (liaison par nom de paramètre) : les autres champs sont posés par les fabriques.
    private Message(Guid tenantId, Guid conversationId, MessageDirection direction, MessageSender sender,
        MessageKind kind, string text, string? externalMessageId) : base(tenantId)
    {
        if (conversationId == Guid.Empty)
            throw new ArgumentException("La conversation est obligatoire.", nameof(conversationId));
        ConversationId = conversationId;
        Direction = direction;
        Sender = sender;
        Kind = kind;
        Text = text;
        ExternalMessageId = externalMessageId;
        Status = direction == MessageDirection.Inbound ? MessageStatus.Delivered : MessageStatus.Pending;
    }

    /// <summary>
    /// Texte reçu du client. Un texte vide est toléré : un contenu entrant non reconnu (ou une charge utile d'avant les
    /// messages riches) est conservé plutôt que perdu ; l'interface l'indique comme une pièce jointe.
    /// </summary>
    public static Message InboundText(Guid tenantId, Guid conversationId, string? text,
        string? externalMessageId = null, Guid? replyToMessageId = null)
    {
        var message = new Message(tenantId, conversationId, MessageDirection.Inbound, MessageSender.Customer,
            MessageKind.Text, NormalizeText(text), externalMessageId);
        message.SetReplyTo(replyToMessageId);
        return message;
    }

    /// <summary>Média reçu du client ; <paramref name="caption"/> peut être vide. Les pièces jointes s'ajoutent à part.</summary>
    public static Message InboundMedia(Guid tenantId, Guid conversationId, MessageKind kind, string? caption,
        string? externalMessageId = null, Guid? replyToMessageId = null)
    {
        RequireMediaKind(kind);
        var message = new Message(tenantId, conversationId, MessageDirection.Inbound, MessageSender.Customer,
            kind, NormalizeText(caption), externalMessageId);
        message.SetReplyTo(replyToMessageId);
        return message;
    }

    /// <summary>Message envoyé par l'agent. Un texte est obligatoire pour le type Text ; pour un média, c'est la légende.</summary>
    public static Message SentByAgent(Guid tenantId, Guid conversationId, MessageKind kind, string? text,
        Guid? replyToMessageId = null)
    {
        RequireNotSystem(kind);
        var message = new Message(tenantId, conversationId, MessageDirection.Outbound, MessageSender.Agent,
            kind, NormalizeOutboundText(kind, text), externalMessageId: null);
        message.SetReplyTo(replyToMessageId);
        return message;
    }

    /// <summary>
    /// Message envoyé par un humain. <paramref name="authorUserId"/> est le responsable connecté, ou null quand le message
    /// vient du téléphone du propriétaire (aucun compte associé).
    /// </summary>
    public static Message SentByHuman(Guid tenantId, Guid conversationId, Guid? authorUserId, MessageKind kind, string? text,
        Guid? replyToMessageId = null)
    {
        RequireNotSystem(kind);
        if (authorUserId == Guid.Empty)
            throw new ArgumentException("L'auteur est invalide.", nameof(authorUserId));
        var message = new Message(tenantId, conversationId, MessageDirection.Outbound, MessageSender.Human,
            kind, NormalizeOutboundText(kind, text), externalMessageId: null);
        message.AuthorUserId = authorUserId;
        message.SetReplyTo(replyToMessageId);
        return message;
    }

    /// <summary>
    /// Note interne du fil (ex. « un responsable a pris la main »). Jamais envoyée au client : elle naît Delivered,
    /// sinon un message « en attente » d'envoi resterait indéfiniment dans cet état.
    /// </summary>
    public static Message SystemNote(Guid tenantId, Guid conversationId, string text)
    {
        var message = new Message(tenantId, conversationId, MessageDirection.Outbound, MessageSender.System,
            MessageKind.System, NormalizeOutboundText(MessageKind.System, text), externalMessageId: null);
        message.Status = MessageStatus.Delivered;
        return message;
    }

    /// <summary>Remplace les métadonnées. Vide = aucune. Doit être du JSON valide, borné.</summary>
    public void SetMetadata(string? json) =>
        MetadataJson = JsonRules.NormalizeOptionalJson(json, MetadataMaxLength, nameof(json));

    public void MarkSent(string? externalMessageId = null)
    {
        Status = MessageStatus.Sent;
        if (externalMessageId is not null) ExternalMessageId = externalMessageId;
    }

    public void MarkFailed() => Status = MessageStatus.Failed;

    /// <summary>Date réelle du message (ex. horodatage du canal) plutôt que l'instant du traitement.</summary>
    public void StampAt(DateTimeOffset at) => CreatedAt = at.ToUniversalTime();

    private void SetReplyTo(Guid? replyToMessageId)
    {
        if (replyToMessageId == Guid.Empty)
            throw new ArgumentException("Le message cité est invalide.", nameof(replyToMessageId));
        ReplyToMessageId = replyToMessageId;
    }

    private static string NormalizeText(string? text)
    {
        var value = text ?? string.Empty;
        if (value.Length > TextMaxLength)
            throw new ArgumentException($"Le texte ne doit pas dépasser {TextMaxLength} caractères.", nameof(text));
        return value;
    }

    /// <summary>Texte d'un message sortant : obligatoire (non blanc) hors médias, où il sert de légende facultative.</summary>
    private static string NormalizeOutboundText(MessageKind kind, string? text)
    {
        var value = NormalizeText(text);
        var isMedia = kind is MessageKind.Image or MessageKind.Audio or MessageKind.Document or MessageKind.Sticker;
        if (!isMedia && kind is not (MessageKind.Text or MessageKind.System))
            throw new ArgumentOutOfRangeException(nameof(kind), "Type de message inconnu.");
        if (!isMedia && string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Le texte est obligatoire.", nameof(text));
        return value;
    }

    private static void RequireNotSystem(MessageKind kind)
    {
        if (kind == MessageKind.System)
            throw new ArgumentException("Le type Système est réservé aux notes internes.", nameof(kind));
    }

    private static void RequireMediaKind(MessageKind kind)
    {
        if (kind is not (MessageKind.Image or MessageKind.Audio or MessageKind.Document or MessageKind.Sticker))
            throw new ArgumentException("Un média est une image, un audio, un document ou un sticker.", nameof(kind));
    }
}
