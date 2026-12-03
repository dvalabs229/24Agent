using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Isolation par tenant des pièces jointes (ADR-006, ADR-009) et persistance des messages riches.</summary>
public sealed class MessageAttachmentIsolationTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    /// <summary>Un canal, un client, une identité, une conversation et un message image avec sa pièce jointe.</summary>
    private async Task<(Message Message, MessageAttachment Attachment)> AddAsync(Tenant tenant, string tag)
    {
        var channel = new Channel(tenant.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal " + tag);
        var customer = new Customer(tenant.Id, tag);
        var identity = new ChannelIdentity(tenant.Id, channel.Id, customer.Id, tag + "@s.whatsapp.net", tag);
        var conversation = new Conversation(tenant.Id, channel.Id, identity.Id, customer.Id);
        var message = Message.InboundMedia(tenant.Id, conversation.Id, MessageKind.Image, null, "EXT-" + tag);
        var attachment = new MessageAttachment(tenant.Id, message.Id, MessageKind.Image, "image/jpeg", 100, tag + ".jpg");

        await using var db = _db.CreateContext(tenant.Id);
        db.Channels.Add(channel);
        db.Customers.Add(customer);
        db.ChannelIdentities.Add(identity);
        db.Conversations.Add(conversation);
        db.Messages.Add(message);
        db.MessageAttachments.Add(attachment);
        await db.SaveChangesAsync();
        return (message, attachment);
    }

    [Fact]
    public async Task A_tenant_only_sees_its_own_attachments()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        await AddAsync(a, "awa");
        await AddAsync(b, "brice");

        await using var readA = _db.CreateContext(a.Id);
        await using var readB = _db.CreateContext(b.Id);

        Assert.Equal(["awa.jpg"], await readA.MessageAttachments.Select(x => x.FileName!).ToListAsync());
        Assert.Equal(["brice.jpg"], await readB.MessageAttachments.Select(x => x.FileName!).ToListAsync());
    }

    [Fact]
    public async Task Without_a_tenant_no_attachment_is_visible()
    {
        var a = await _db.SeedTenantAsync("A");
        await AddAsync(a, "awa");

        await using var noTenant = _db.CreateContext(null);

        Assert.Empty(await noTenant.MessageAttachments.ToListAsync());
    }

    [Fact]
    public async Task A_tenant_cannot_load_another_tenants_attachment_by_id()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        var (_, attachment) = await AddAsync(a, "awa");

        await using var readB = _db.CreateContext(b.Id);

        Assert.Null(await readB.MessageAttachments.FirstOrDefaultAsync(x => x.Id == attachment.Id));
    }

    [Fact]
    public async Task Writing_an_attachment_for_another_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");

        await using var db = _db.CreateContext(a.Id);
        db.MessageAttachments.Add(new MessageAttachment(b.Id, Guid.NewGuid(), MessageKind.Image, "image/png"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Writing_an_attachment_without_a_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");

        await using var db = _db.CreateContext(null);
        db.MessageAttachments.Add(new MessageAttachment(a.Id, Guid.NewGuid(), MessageKind.Image, "image/png"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task An_attachment_must_point_to_an_existing_message()
    {
        var a = await _db.SeedTenantAsync("A");

        await using var db = _db.CreateContext(a.Id);
        db.MessageAttachments.Add(new MessageAttachment(a.Id, Guid.NewGuid(), MessageKind.Image, "image/png"));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_rich_message_and_its_attachment_survive_a_round_trip()
    {
        var a = await _db.SeedTenantAsync("A");
        var (message, attachment) = await AddAsync(a, "awa");

        await using (var db = _db.CreateContext(a.Id))
        {
            var stored = await db.MessageAttachments.SingleAsync();
            stored.StoreFile("a/2026/12/x.jpg", 2048);
            stored.SetDescription("Un sac en cuir.");
            stored.MarkReady(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
            await db.SaveChangesAsync();
        }

        await using var read = _db.CreateContext(a.Id);
        var m = await read.Messages.SingleAsync();
        Assert.Equal(message.Id, m.Id);
        Assert.Equal(MessageKind.Image, m.Kind);
        Assert.Equal("", m.Text);
        Assert.Equal(MessageDirection.Inbound, m.Direction);
        Assert.Equal(MessageStatus.Delivered, m.Status);

        var x = await read.MessageAttachments.SingleAsync();
        Assert.Equal(attachment.Id, x.Id);
        Assert.Equal(message.Id, x.MessageId);
        Assert.Equal("image/jpeg", x.MimeType);
        Assert.Equal("a/2026/12/x.jpg", x.StorageKey);
        Assert.Equal(2048, x.SizeBytes);
        Assert.Equal("Un sac en cuir.", x.Description);
        Assert.Equal(AttachmentProcessingStatus.Ready, x.ProcessingStatus);
        Assert.NotNull(x.ProcessedAt);
    }

    [Fact]
    public async Task Author_reply_and_metadata_are_persisted()
    {
        var a = await _db.SeedTenantAsync("A");
        var (original, _) = await AddAsync(a, "awa");
        var author = Guid.NewGuid();

        await using (var db = _db.CreateContext(a.Id))
        {
            var reply = Message.SentByHuman(a.Id, original.ConversationId, author, MessageKind.Text, "Bien reçu",
                replyToMessageId: original.Id);
            reply.SetMetadata("{\"quoted\":true}");
            db.Messages.Add(reply);
            await db.SaveChangesAsync();
        }

        await using var read = _db.CreateContext(a.Id);
        var stored = await read.Messages.SingleAsync(m => m.Sender == MessageSender.Human);
        Assert.Equal(author, stored.AuthorUserId);
        Assert.Equal(original.Id, stored.ReplyToMessageId);
        Assert.Equal("{\"quoted\":true}", stored.MetadataJson);
    }

    [Fact]
    public async Task A_reply_must_cite_an_existing_message()
    {
        var a = await _db.SeedTenantAsync("A");
        var (original, _) = await AddAsync(a, "awa");

        await using var db = _db.CreateContext(a.Id);
        db.Messages.Add(Message.SentByAgent(a.Id, original.ConversationId, MessageKind.Text, "Oui", replyToMessageId: Guid.NewGuid()));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_channel_message_id_stays_unique_per_conversation()
    {
        var a = await _db.SeedTenantAsync("A");
        var (original, _) = await AddAsync(a, "awa");

        await using var db = _db.CreateContext(a.Id);
        db.Messages.Add(Message.InboundText(a.Id, original.ConversationId, "doublon", original.ExternalMessageId));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
