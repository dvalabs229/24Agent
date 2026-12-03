using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Channels;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Messages riches côté boîte de réception : type conservé à la réception, pièces jointes exposées dans MessageView.</summary>
public sealed class RichMessageInboxTests : InboxTestBase
{
    private (InboxService Service, AppDbContext Db) NewService(Guid tenantId)
    {
        var (db, tenant) = NewScope(tenantId);
        var service = new InboxService(db, tenant, new ChannelConnectorRegistry([]), Notifier,
            new ManualTimeProvider(T0.AddMinutes(30)), NullLogger<InboxService>.Instance);
        return (service, db);
    }

    private async Task<Guid> ReceiveMediaAsync(Tenant tenant, Channel channel, string externalId, MessageKind kind, string text,
        string sender = Phone1)
    {
        var message = new InboundChannelEvent(channel.ExternalId!, sender, "Awa", externalId, text, T0) { Kind = kind };
        var evt = await QueueRawEventAsync(tenant, channel, externalId, JsonSerializer.Serialize(message));
        Assert.Equal(ProcessOutcome.Processed, await ProcessAsync(tenant, evt));

        await using var read = Database.CreateContext(tenant.Id);
        var identity = await read.ChannelIdentities.SingleAsync(i => i.ExternalId == sender);
        return (await read.Conversations.SingleAsync(c => c.IdentityId == identity.Id)).Id;
    }

    [Theory]
    [InlineData(MessageKind.Image)]
    [InlineData(MessageKind.Audio)]
    [InlineData(MessageKind.Document)]
    [InlineData(MessageKind.Sticker)]
    public async Task An_inbound_media_keeps_its_kind(MessageKind kind)
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveMediaAsync(tenant, channel, "MSG1", kind, "");

        await using var read = Database.CreateContext(tenant.Id);
        var stored = await read.Messages.SingleAsync();
        Assert.Equal(kind, stored.Kind);
        Assert.Equal("", stored.Text);
        Assert.Equal(ExternalEventProcessor.MediaPlaceholder, (await read.Conversations.SingleAsync()).LastMessagePreview);
    }

    [Fact]
    public async Task A_media_caption_is_kept_and_shown_in_the_preview()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveMediaAsync(tenant, channel, "MSG1", MessageKind.Image, "Voici le modèle");

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal(MessageKind.Image, (await read.Messages.SingleAsync()).Kind);
        Assert.Equal("Voici le modèle", (await read.Conversations.SingleAsync()).LastMessagePreview);
    }

    [Fact]
    public async Task A_text_message_stays_a_text()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveAsync(tenant, channel, "MSG1", "Bonjour");

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal(MessageKind.Text, (await read.Messages.SingleAsync()).Kind);
    }

    [Fact]
    public async Task An_unexpected_kind_in_a_payload_is_stored_as_text_instead_of_failing()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveMediaAsync(tenant, channel, "MSG1", MessageKind.System, "forgé");
        await ReceiveMediaAsync(tenant, channel, "MSG2", (MessageKind)99, "inconnu", Phone2);

        await using var read = Database.CreateContext(tenant.Id);
        Assert.All(await read.Messages.ToListAsync(), m => Assert.Equal(MessageKind.Text, m.Kind));
    }

    [Fact]
    public async Task Message_views_expose_the_kind_and_the_attachments_in_order()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveMediaAsync(tenant, channel, "MSG1", MessageKind.Audio, "");
        await ReceiveMediaAsync(tenant, channel, "MSG2", MessageKind.Image, "Photo du sac");

        await using (var db = Database.CreateContext(tenant.Id))
        {
            var audio = await db.Messages.SingleAsync(m => m.ExternalMessageId == "MSG1");
            var image = await db.Messages.SingleAsync(m => m.ExternalMessageId == "MSG2");
            db.MessageAttachments.Add(new MessageAttachment(tenant.Id, audio.Id, MessageKind.Audio, "audio/ogg; codecs=opus",
                durationSeconds: 12, providerReference: "{\"secret\":\"mediaKey\"}"));
            db.MessageAttachments.Add(new MessageAttachment(tenant.Id, image.Id, MessageKind.Image, "image/jpeg", 500));
            await db.SaveChangesAsync();
        }

        var (service, db2) = NewService(tenant.Id);
        await using var _ = db2;
        var views = await service.GetMessagesAsync(conversationId);

        Assert.Equal(2, views.Count);
        var voice = views.Single(v => v.Kind == MessageKind.Audio);
        Assert.Equal("", voice.Text);
        var attachment = Assert.Single(voice.Attachments);
        Assert.Equal(MessageKind.Audio, attachment.Kind);
        Assert.Equal(12, attachment.DurationSeconds);

        var photo = views.Single(v => v.Kind == MessageKind.Image);
        Assert.Equal("Photo du sac", photo.Text);
        Assert.Null(Assert.Single(photo.Attachments).DurationSeconds);
    }

    [Fact]
    public async Task A_text_message_view_has_no_attachments()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "MSG1", "Bonjour");

        var (service, db) = NewService(tenant.Id);
        await using var _ = db;
        var view = Assert.Single(await service.GetMessagesAsync(conversationId));

        Assert.Equal(MessageKind.Text, view.Kind);
        Assert.Empty(view.Attachments);
    }

    [Fact]
    public async Task Another_tenants_attachments_never_appear_in_the_views()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var channelA = await SeedChannelAsync(a);
        var channelB = await SeedChannelAsync(b);
        var conversationA = await ReceiveMediaAsync(a, channelA, "MSG1", MessageKind.Image, "");
        await ReceiveMediaAsync(b, channelB, "MSG1", MessageKind.Image, "");

        await using (var db = Database.CreateContext(b.Id))
        {
            var messageB = await db.Messages.SingleAsync();
            db.MessageAttachments.Add(new MessageAttachment(b.Id, messageB.Id, MessageKind.Image, "image/jpeg"));
            await db.SaveChangesAsync();
        }

        var (service, dbA) = NewService(a.Id);
        await using var _ = dbA;
        var view = Assert.Single(await service.GetMessagesAsync(conversationA));

        Assert.Empty(view.Attachments);
    }

    [Fact]
    public async Task A_manual_reply_is_a_human_text_with_an_empty_attachment_list()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "MSG1", "Bonjour");
        var connector = new FakeSendConnector();
        var (db, tenantContext) = NewScope(tenant.Id);
        await using var _ = db;
        var service = new InboxService(db, tenantContext, new ChannelConnectorRegistry([connector]), Notifier,
            new ManualTimeProvider(T0.AddMinutes(30)), NullLogger<InboxService>.Instance);

        var result = await service.SendMessageAsync(conversationId, "Bonjour Awa");

        Assert.True(result.Success);
        Assert.Equal(MessageKind.Text, result.Message!.Kind);
        Assert.Empty(result.Message.Attachments);
        await using var read = Database.CreateContext(tenant.Id);
        var stored = await read.Messages.SingleAsync(m => m.Direction == MessageDirection.Outbound);
        Assert.Equal(MessageSender.Human, stored.Sender);
        Assert.Equal(MessageKind.Text, stored.Kind);
        Assert.Null(stored.AuthorUserId);
    }

    private sealed class FakeSendConnector : IChannelConnector
    {
        public ChannelKind Kind => ChannelKind.WhatsApp;
        public ChannelProvider Provider => ChannelProvider.Wuzapi;
        public ChannelCapabilities Capabilities { get; } = new(false, false, false, false, false);

        public InboundNormalization? NormalizeInbound(ReadOnlyMemory<byte> payload, string channelExternalId, DateTimeOffset receivedAt) =>
            throw new NotSupportedException();

        public Task<SendResult> SendAsync(OutboundContent content, CancellationToken ct = default) =>
            Task.FromResult(new SendResult(true, "WA-OUT-1", null));

        public Task SendTypingAsync(string channelExternalId, string recipientExternalId, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<Stream> DownloadMediaAsync(string channelExternalId, AttachmentRef attachment, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
