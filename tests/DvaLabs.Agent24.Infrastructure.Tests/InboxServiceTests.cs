using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Channels;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class InboxServiceTests : InboxTestBase
{
    private sealed class FakeConnector : IChannelConnector
    {
        public ChannelKind Kind => ChannelKind.WhatsApp;
        public ChannelProvider Provider => ChannelProvider.Wuzapi;
        public ChannelCapabilities Capabilities { get; } = new(false, false, false, false, false);
        public SendResult Result { get; set; } = new(true, "WA-OUT-1", null);
        public List<OutboundContent> Sent { get; } = [];

        public InboundNormalization? NormalizeInbound(ReadOnlyMemory<byte> payload, string channelExternalId, DateTimeOffset receivedAt) =>
            throw new NotSupportedException();

        public Task<SendResult> SendAsync(OutboundContent content, CancellationToken ct = default)
        {
            Sent.Add(content);
            return Task.FromResult(Result);
        }

        public Task SendTypingAsync(string channelExternalId, string recipientExternalId, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<Stream> DownloadMediaAsync(string channelExternalId, AttachmentRef attachment, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private readonly FakeConnector _connector = new();

    // Horloge fixe, postérieure aux messages de départ (T0) : sans elle, le test dépendait de l'heure réelle
    // (un envoi daté avant le dernier message connu ne met pas à jour l'aperçu de la conversation).
    private readonly ManualTimeProvider _clock = new(T0.AddMinutes(30));

    private (InboxService Service, AppDbContext Db) NewService(Guid tenantId)
    {
        var (db, tenant) = NewScope(tenantId);
        var service = new InboxService(db, tenant, new ChannelConnectorRegistry([_connector]), Notifier, _clock, NullLogger<InboxService>.Instance);
        return (service, db);
    }

    [Fact]
    public async Task Conversations_are_listed_most_recent_first_with_readable_names()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        await ReceiveAsync(tenant, channel, "M1", "Premier", Phone1, name: "Awa", at: T0);
        await ReceiveAsync(tenant, channel, "M2", "Second", Phone2, name: null, at: T0.AddMinutes(5));

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var list = await service.ListConversationsAsync();

            Assert.Equal(new[] { "+22961000001", "Awa" }, list.Select(c => c.ContactName).ToArray());
            Assert.Equal("Second", list[0].LastMessagePreview);
            Assert.Equal(1, list[0].UnreadCount);
            Assert.Equal("Canal", list[0].ChannelName);
        }
    }

    [Fact]
    public async Task A_tenant_never_sees_the_conversations_of_another()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var channelA = await SeedChannelAsync(a);
        await SeedChannelAsync(b);
        var conversationId = await ReceiveAsync(a, channelA, "M1", "Bonjour");

        var (service, db) = NewService(b.Id);
        await using (db)
        {
            Assert.Empty(await service.ListConversationsAsync());
            Assert.Null(await service.GetConversationAsync(conversationId));
            Assert.Empty(await service.GetMessagesAsync(conversationId));
        }
    }

    [Fact]
    public async Task Detail_exposes_the_phone_number_of_a_regular_whatsapp_contact()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour", Phone1, name: "Awa");

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var detail = await service.GetConversationAsync(conversationId);

            Assert.NotNull(detail);
            Assert.Equal("Awa", detail!.ContactName);
            Assert.Equal("+22961000000", detail.ContactPhone);
            Assert.Equal(ConversationMode.Agent, detail.Mode);
        }
    }

    private async Task EditCustomerAsync(Tenant tenant, Action<Customer> edit)
    {
        await using var db = Database.CreateContext(tenant.Id);
        var customer = await db.Customers.SingleAsync();
        edit(customer);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task The_customer_name_edited_by_the_owner_wins_over_the_channel_name()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour", Phone1, name: "Awa");
        await EditCustomerAsync(tenant, c => c.Rename("Awa Koné"));

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            Assert.Equal("Awa Koné", (await service.ListConversationsAsync()).Single().ContactName);
            Assert.Equal("Awa Koné", (await service.GetConversationAsync(conversationId))!.ContactName);
        }
    }

    [Fact]
    public async Task The_name_falls_back_to_the_identity_name_when_the_customer_has_none()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour", Phone1, name: "Awa");
        await EditCustomerAsync(tenant, c => c.Rename(null));

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            Assert.Equal("Awa", (await service.ListConversationsAsync()).Single().ContactName);
            Assert.Equal("Awa", (await service.GetConversationAsync(conversationId))!.ContactName);
        }
    }

    [Fact]
    public async Task The_detail_phone_comes_from_the_customer()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour", Phone1, name: "Awa");
        await EditCustomerAsync(tenant, c => c.UpdateContactInfo("+22962999999", null, null));

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            Assert.Equal("+22962999999", (await service.GetConversationAsync(conversationId))!.ContactPhone);
        }
    }

    [Fact]
    public async Task The_phone_falls_back_to_the_one_the_identity_provides_when_the_customer_has_none()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour", Phone1, name: null);
        await EditCustomerAsync(tenant, c => c.UpdateContactInfo(null, null, null));

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var detail = await service.GetConversationAsync(conversationId);
            Assert.Equal("+22961000000", detail!.ContactPhone);
            Assert.Equal("+22961000000", detail.ContactName);
        }
    }

    [Fact]
    public async Task A_sender_with_neither_name_nor_phone_is_shown_as_unknown_without_a_phone()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour", sender: "123456789@lid", name: null);

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            Assert.Equal("Contact inconnu", (await service.ListConversationsAsync()).Single().ContactName);
            var detail = await service.GetConversationAsync(conversationId);
            Assert.Equal("Contact inconnu", detail!.ContactName);
            Assert.Null(detail.ContactPhone);
        }
    }

    [Fact]
    public async Task Messages_come_back_in_chronological_order()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "un", at: T0);
        await ReceiveAsync(tenant, channel, "M2", "deux", at: T0.AddMinutes(1));
        await ReceiveAsync(tenant, channel, "M3", "trois", at: T0.AddMinutes(2));

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var all = await service.GetMessagesAsync(conversationId);
            var lastTwo = await service.GetMessagesAsync(conversationId, take: 2);

            Assert.Equal(new[] { "un", "deux", "trois" }, all.Select(m => m.Text).ToArray());
            Assert.Equal(new[] { "deux", "trois" }, lastTwo.Select(m => m.Text).ToArray());
        }
    }

    [Fact]
    public async Task MarkRead_resets_the_unread_counter()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour");

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            await service.MarkReadAsync(conversationId);

            Assert.Equal(0, (await service.GetConversationAsync(conversationId))!.UnreadCount);
        }
    }

    [Fact]
    public async Task Sending_stores_the_message_sends_it_and_hands_the_conversation_to_the_human()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour", Phone1);

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var result = await service.SendMessageAsync(conversationId, "  Bonjour Awa !  ");

            Assert.True(result.Success);
            Assert.Equal(MessageStatus.Sent, result.Message!.Status);
        }

        var sent = Assert.Single(_connector.Sent);
        Assert.Equal(channel.ExternalId, sent.ChannelExternalId);
        Assert.Equal(Phone1, sent.RecipientExternalId);
        Assert.Equal("Bonjour Awa !", sent.Text);

        await using var read = Database.CreateContext(tenant.Id);
        var stored = await read.Messages.SingleAsync(m => m.Direction == MessageDirection.Outbound);
        Assert.Equal(MessageSender.Human, stored.Sender);
        Assert.Equal(MessageStatus.Sent, stored.Status);
        Assert.Equal("WA-OUT-1", stored.ExternalMessageId);
        var conversation = await read.Conversations.SingleAsync();
        Assert.Equal(ConversationMode.Human, conversation.Mode);
        Assert.Equal("Bonjour Awa !", conversation.LastMessagePreview);
        Assert.Equal(1, conversation.UnreadCount); // l'envoi ne marque rien comme lu
    }

    [Fact]
    public async Task A_failed_send_keeps_the_message_marked_as_failed()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour");
        _connector.Result = new SendResult(false, null, "Plafond d'envois par minute atteint.");

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var result = await service.SendMessageAsync(conversationId, "Salut");

            Assert.False(result.Success);
            Assert.Equal("Plafond d'envois par minute atteint.", result.Error);
            Assert.Equal(MessageStatus.Failed, result.Message!.Status);
        }

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal(MessageStatus.Failed, (await read.Messages.SingleAsync(m => m.Direction == MessageDirection.Outbound)).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_message_is_rejected_without_calling_the_channel(string text)
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour");

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var result = await service.SendMessageAsync(conversationId, text);

            Assert.False(result.Success);
        }
        Assert.Empty(_connector.Sent);
    }

    [Fact]
    public async Task A_too_long_message_is_rejected()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour");

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var result = await service.SendMessageAsync(conversationId, new string('x', InboxService.MaxMessageLength + 1));

            Assert.False(result.Success);
        }
        Assert.Empty(_connector.Sent);
    }

    [Fact]
    public async Task Sending_into_another_tenants_conversation_is_impossible()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var channelA = await SeedChannelAsync(a);
        await SeedChannelAsync(b);
        var conversationId = await ReceiveAsync(a, channelA, "M1", "Bonjour");

        var (service, db) = NewService(b.Id);
        await using (db)
        {
            var result = await service.SendMessageAsync(conversationId, "Intrusion");

            Assert.False(result.Success);
            Assert.Equal("Conversation introuvable.", result.Error);
        }
        Assert.Empty(_connector.Sent);
    }

    [Fact]
    public async Task Sending_notifies_subscribers_of_the_tenant()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour");
        var events = new List<InboxEvent>();
        using var subscription = Notifier.Subscribe(tenant.Id, e => { events.Add(e); return Task.CompletedTask; });

        var (service, db) = NewService(tenant.Id);
        await using (db)
            await service.SendMessageAsync(conversationId, "Salut");

        Assert.Contains(events, e => e.ConversationId == conversationId && e.Kind == InboxEventKind.MessageSent);
    }

    [Fact]
    public async Task Sending_on_a_channel_without_registered_connector_fails_cleanly()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = new Channel(tenant.Id, ChannelKind.WhatsApp, ChannelProvider.WhatsAppCloud, "Officiel");
        channel.SetExternalId("waba-1");
        await using (var seed = Database.CreateContext(tenant.Id))
        {
            seed.Channels.Add(channel);
            await seed.SaveChangesAsync();
        }
        var conversationId = await ReceiveAsync(tenant, channel, "M1", "Bonjour");

        var (service, db) = NewService(tenant.Id);
        await using (db)
        {
            var result = await service.SendMessageAsync(conversationId, "Réponse");

            Assert.False(result.Success);
            Assert.Equal("Ce type de canal n'est pas pris en charge.", result.Error);
        }
        Assert.Empty(_connector.Sent);
    }
}
