using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Inbox;

public sealed class InboxService(
    AppDbContext db,
    ITenantContext tenant,
    IChannelConnectorRegistry connectors,
    IInboxNotifier notifier,
    TimeProvider clock,
    ILogger<InboxService> logger) : IInboxService
{
    public const int MaxMessageLength = 4000;

    public async Task<IReadOnlyList<ConversationListItem>> ListConversationsAsync(int take = 50, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 200);

        var rows = await (
            from conversation in db.Conversations.AsNoTracking()
            join customer in db.Customers on conversation.CustomerId equals customer.Id
            join identity in db.ChannelIdentities on conversation.IdentityId equals identity.Id
            join channel in db.Channels on conversation.ChannelId equals channel.Id
            orderby conversation.LastMessageAt descending
            select new
            {
                conversation.Id,
                CustomerName = customer.DisplayName,
                CustomerPhone = customer.Phone,
                IdentityName = identity.DisplayName,
                identity.ExternalId,
                ChannelKind = channel.Kind,
                conversation.LastMessagePreview,
                conversation.LastMessageAt,
                conversation.UnreadCount,
                conversation.Mode,
                NeedsAttention = conversation.AttentionKind != null,
                ChannelName = channel.DisplayName
            }).Take(take).ToListAsync(ct);

        return rows.Select(r => new ConversationListItem(
            r.Id,
            ContactNaming.DisplayName(PickName(r.CustomerName, r.IdentityName), ResolvePhone(r.CustomerPhone, r.ChannelKind, r.ExternalId)),
            r.LastMessagePreview,
            r.LastMessageAt,
            r.UnreadCount,
            r.Mode,
            r.NeedsAttention,
            r.ChannelName)).ToList();
    }

    public async Task<ConversationDetail?> GetConversationAsync(Guid conversationId, CancellationToken ct = default)
    {
        var row = await (
            from conversation in db.Conversations.AsNoTracking()
            join customer in db.Customers on conversation.CustomerId equals customer.Id
            join identity in db.ChannelIdentities on conversation.IdentityId equals identity.Id
            join channel in db.Channels on conversation.ChannelId equals channel.Id
            where conversation.Id == conversationId
            select new
            {
                conversation.Id,
                CustomerName = customer.DisplayName,
                CustomerPhone = customer.Phone,
                IdentityName = identity.DisplayName,
                identity.ExternalId,
                ChannelKind = channel.Kind,
                ChannelName = channel.DisplayName,
                conversation.Mode,
                NeedsAttention = conversation.AttentionKind != null,
                conversation.AttentionReason,
                conversation.UnreadCount
            }).FirstOrDefaultAsync(ct);

        return row is null
            ? null
            : new ConversationDetail(
                row.Id,
                ContactNaming.DisplayName(PickName(row.CustomerName, row.IdentityName), ResolvePhone(row.CustomerPhone, row.ChannelKind, row.ExternalId)),
                ResolvePhone(row.CustomerPhone, row.ChannelKind, row.ExternalId),
                row.ChannelName,
                row.Mode,
                row.NeedsAttention,
                row.AttentionReason,
                row.UnreadCount);
    }

    public async Task<IReadOnlyList<MessageView>> GetMessagesAsync(Guid conversationId, int take = 100, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 500);

        var rows = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(take)
            .ToListAsync(ct);

        rows.Reverse();

        // Une seule requête pour les pièces jointes de la page (pas une par message) ; le filtre de tenant s'applique.
        var ids = rows.Select(m => m.Id).ToList();
        var attachments = ids.Count == 0
            ? new Dictionary<Guid, List<MessageAttachmentView>>()
            : (await db.MessageAttachments.AsNoTracking()
                    .Where(a => ids.Contains(a.MessageId))
                    .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
                    .Select(a => new { a.MessageId, a.Id, a.Kind, a.DurationSeconds })
                    .ToListAsync(ct))
                .GroupBy(a => a.MessageId)
                .ToDictionary(g => g.Key, g => g.Select(a => new MessageAttachmentView(a.Id, a.Kind, a.DurationSeconds)).ToList());

        return rows.Select(m => ToView(m, attachments.TryGetValue(m.Id, out var list) ? list : [])).ToList();
    }

    public async Task MarkReadAsync(Guid conversationId, CancellationToken ct = default)
    {
        var conversation = await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct);
        if (conversation is null || conversation.UnreadCount == 0) return;

        conversation.MarkRead();
        await db.SaveChangesAsync(ct);

        if (tenant.TenantId is { } tenantId)
            await notifier.PublishAsync(tenantId, new InboxEvent(conversationId, InboxEventKind.ConversationRead));
    }

    public async Task<SendMessageResult> SendMessageAsync(Guid conversationId, string text, CancellationToken ct = default)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("Aucun tenant courant.");

        var body = (text ?? string.Empty).Trim();
        if (body.Length == 0) return Fail("Le message est vide.");
        if (body.Length > MaxMessageLength) return Fail($"Le message ne doit pas dépasser {MaxMessageLength} caractères.");

        var conversation = await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct);
        if (conversation is null) return Fail("Conversation introuvable.");

        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == conversation.ChannelId, ct);
        var identity = await db.ChannelIdentities.FirstOrDefaultAsync(i => i.Id == conversation.IdentityId, ct);
        if (channel?.ExternalId is null || identity is null) return Fail("Canal ou contact introuvable.");

        if (!connectors.TryResolve(channel.Kind, channel.Provider, out var connector))
            return Fail("Ce type de canal n'est pas pris en charge.");

        var now = clock.GetUtcNow();
        // Auteur non renseigné : la console ne transmet pas encore le responsable connecté à ce service.
        var message = Message.SentByHuman(tenantId, conversation.Id, authorUserId: null, MessageKind.Text, body);
        message.StampAt(now);
        db.Messages.Add(message);

        // Le responsable répond : l'agent se tait sur cette conversation.
        conversation.TakeOver();
        conversation.RegisterOutbound(body, now);
        await db.SaveChangesAsync(ct); // enregistré (en attente) avant l'envoi : visible même si l'envoi échoue

        // L'envoi et son enregistrement ne sont pas annulés si l'utilisateur quitte la page : sinon le message
        // resterait « en attente » alors qu'il est peut-être parti.
        var result = await connector.SendAsync(
            new OutboundContent(channel.ExternalId, identity.ExternalId, body), CancellationToken.None);

        if (result.Success) message.MarkSent(result.ExternalMessageId);
        else message.MarkFailed();
        await db.SaveChangesAsync(CancellationToken.None);

        if (!result.Success)
            logger.LogWarning("Envoi manuel échoué pour la conversation {ConversationId}.", conversation.Id);

        await notifier.PublishAsync(tenantId, new InboxEvent(conversation.Id, InboxEventKind.MessageSent));

        return result.Success
            ? new SendMessageResult(true, null, ToView(message, []))
            : new SendMessageResult(false, string.IsNullOrWhiteSpace(result.Error) ? "L'envoi a échoué." : result.Error, ToView(message, []));
    }

    private static SendMessageResult Fail(string error) => new(false, error, null);

    /// <summary>Le nom du client (éventuellement corrigé par le responsable) prime sur le nom affiché par le canal.</summary>
    private static string? PickName(string? customerName, string? identityName) =>
        !string.IsNullOrWhiteSpace(customerName) ? customerName : identityName;

    /// <summary>Le téléphone du client (éventuellement corrigé par le responsable) prime ; sinon celui que l'identité permet de déduire.</summary>
    private static string? ResolvePhone(string? customerPhone, ChannelKind kind, string externalId) =>
        !string.IsNullOrWhiteSpace(customerPhone) ? customerPhone : IdentityPhone.FromExternalId(kind, externalId);

    private static MessageView ToView(Message m, IReadOnlyList<MessageAttachmentView> attachments) =>
        new(m.Id, m.Direction, m.Sender, m.Text, m.CreatedAt, m.Status, m.Kind, attachments);
}
