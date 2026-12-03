using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Inbox;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class ExternalEventProcessorTests : InboxTestBase
{
    [Fact]
    public async Task A_message_creates_customer_identity_conversation_and_message()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var evt = await QueueEventAsync(tenant, channel, "MSG1", "Bonjour, quels sont vos prix ?");

        var outcome = await ProcessAsync(tenant, evt);

        Assert.Equal(ProcessOutcome.Processed, outcome);
        await using var read = Database.CreateContext(tenant.Id);
        var identity = await read.ChannelIdentities.SingleAsync();
        Assert.Equal("Awa", identity.DisplayName);
        Assert.Equal(Phone1, identity.ExternalId);
        var customer = await read.Customers.SingleAsync();
        Assert.Equal("Awa", customer.DisplayName);
        Assert.Equal("+22961000000", customer.Phone);
        Assert.Equal(T0, customer.FirstSeenAt);
        Assert.Equal(customer.Id, identity.CustomerId);
        var conversation = await read.Conversations.SingleAsync();
        Assert.Equal(identity.Id, conversation.IdentityId);
        Assert.Equal(customer.Id, conversation.CustomerId);
        Assert.Equal(1, conversation.UnreadCount);
        Assert.Equal("Bonjour, quels sont vos prix ?", conversation.LastMessagePreview);
        Assert.Equal(ConversationMode.Agent, conversation.Mode);
        var message = await read.Messages.SingleAsync();
        Assert.Equal(MessageDirection.Inbound, message.Direction);
        Assert.Equal(MessageSender.Customer, message.Sender);
        Assert.Equal("MSG1", message.ExternalMessageId);
        Assert.Equal(T0, message.CreatedAt);
        Assert.True((await read.ExternalEvents.SingleAsync()).IsProcessed);
    }

    [Fact]
    public async Task A_second_message_from_the_same_sender_joins_the_same_conversation()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        var first = await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", at: T0);
        var second = await ReceiveAsync(tenant, channel, "MSG2", "Vous êtes là ?", at: T0.AddMinutes(1));

        Assert.Equal(first, second);
        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal(1, await read.Customers.CountAsync());
        Assert.Equal(1, await read.ChannelIdentities.CountAsync());
        Assert.Equal(2, await read.Messages.CountAsync());
        var conversation = await read.Conversations.SingleAsync();
        Assert.Equal(2, conversation.UnreadCount);
        Assert.Equal("Vous êtes là ?", conversation.LastMessagePreview);
    }

    [Fact]
    public async Task Different_senders_get_different_conversations()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        var a = await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", Phone1);
        var b = await ReceiveAsync(tenant, channel, "MSG2", "Salut", Phone2, name: null);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task A_media_without_caption_is_kept_as_an_empty_message_with_a_placeholder_preview()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveAsync(tenant, channel, "MSG1", "");

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal("", (await read.Messages.SingleAsync()).Text);
        Assert.Equal(ExternalEventProcessor.MediaPlaceholder, (await read.Conversations.SingleAsync()).LastMessagePreview);
    }

    [Fact]
    public async Task A_new_push_name_updates_the_identity_and_the_customer()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", name: "Awa");
        await ReceiveAsync(tenant, channel, "MSG2", "Re", name: "Awa K.");

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal("Awa K.", (await read.ChannelIdentities.SingleAsync()).DisplayName);
        Assert.Equal("Awa K.", (await read.Customers.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task A_new_push_name_does_not_overwrite_a_name_edited_by_the_owner()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", name: "Awa");
        await using (var edit = Database.CreateContext(tenant.Id))
        {
            (await edit.Customers.SingleAsync()).Rename("Awa Koné (cliente fidèle)");
            await edit.SaveChangesAsync();
        }

        await ReceiveAsync(tenant, channel, "MSG2", "Re", name: "Awa K.");

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal("Awa K.", (await read.ChannelIdentities.SingleAsync()).DisplayName);
        Assert.Equal("Awa Koné (cliente fidèle)", (await read.Customers.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task A_sender_id_that_is_not_a_usable_phone_number_leaves_the_phone_empty()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        // 3 chiffres : trop court pour un numéro, mais le message doit être traité quand même.
        await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", sender: "123@s.whatsapp.net", name: null);

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Null((await read.Customers.SingleAsync()).Phone);
    }

    [Fact]
    public async Task The_same_sender_on_the_same_channel_is_always_the_same_customer()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", name: "Awa");
        await ReceiveAsync(tenant, channel, "MSG2", "Re", name: "Awa");
        await ReceiveAsync(tenant, channel, "MSG3", "Re re", name: null);

        await using var read = Database.CreateContext(tenant.Id);
        var customer = await read.Customers.SingleAsync();
        var identity = await read.ChannelIdentities.SingleAsync();
        var conversation = await read.Conversations.SingleAsync();
        Assert.Equal(customer.Id, identity.CustomerId);
        Assert.Equal(customer.Id, conversation.CustomerId);
        Assert.Equal(identity.Id, conversation.IdentityId);
        Assert.Equal(3, await read.Messages.CountAsync());
    }

    [Fact]
    public async Task The_same_number_on_two_channels_gives_two_identities_and_one_customer_each()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel1 = await SeedChannelAsync(tenant);
        var channel2 = await SeedChannelAsync(tenant);
        var evt1 = await QueueEventAsync(tenant, channel1, "MSG1", "Bonjour");
        var evt2 = await QueueEventAsync(tenant, channel2, "MSG1", "Bonjour");

        Assert.Equal(ProcessOutcome.Processed, await ProcessAsync(tenant, evt1));
        Assert.Equal(ProcessOutcome.Processed, await ProcessAsync(tenant, evt2));

        // Pas de rapprochement automatique par numéro : la fusion de clients sera une action explicite, plus tard.
        await using var read = Database.CreateContext(tenant.Id);
        var identities = await read.ChannelIdentities.ToListAsync();
        var customers = await read.Customers.ToListAsync();
        var conversations = await read.Conversations.ToListAsync();
        Assert.Equal(2, identities.Count);
        Assert.Equal(2, customers.Count);
        Assert.Equal(2, conversations.Count);
        Assert.Equal(2, identities.Select(i => i.CustomerId).Distinct().Count());
        Assert.Equal(2, conversations.Select(c => c.IdentityId).Distinct().Count());
        Assert.All(customers, c => Assert.Equal("+22961000000", c.Phone));
    }

    [Fact]
    public async Task A_sender_without_a_phone_number_still_gets_a_named_customer()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", sender: "123456789@lid", name: "Awa");

        await using var read = Database.CreateContext(tenant.Id);
        var customer = await read.Customers.SingleAsync();
        Assert.Null(customer.Phone);
        Assert.Equal("Awa", customer.DisplayName);
    }

    [Fact]
    public async Task A_sender_id_longer_than_the_column_is_abandoned_and_creates_nothing()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var sender = new string('1', ChannelIdentity.ExternalIdMaxLength + 1) + "@s.whatsapp.net";
        var evt = await QueueEventAsync(tenant, channel, "MSG1", "Bonjour", sender);

        var outcome = await ProcessAsync(tenant, evt);

        Assert.Equal(ProcessOutcome.Abandoned, outcome);
        await using var read = Database.CreateContext(tenant.Id);
        Assert.True((await read.ExternalEvents.SingleAsync()).IsProcessed);
        Assert.Equal(0, await read.Customers.CountAsync());
        Assert.Equal(0, await read.ChannelIdentities.CountAsync());
        Assert.Equal(0, await read.Conversations.CountAsync());
    }

    [Fact]
    public async Task An_already_processed_event_is_skipped_and_creates_nothing_twice()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var evt = await QueueEventAsync(tenant, channel, "MSG1", "Bonjour");

        Assert.Equal(ProcessOutcome.Processed, await ProcessAsync(tenant, evt));
        Assert.Equal(ProcessOutcome.Skipped, await ProcessAsync(tenant, evt));

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal(1, await read.Messages.CountAsync());
        Assert.Equal(1, (await read.Conversations.SingleAsync()).UnreadCount);
    }

    [Fact]
    public async Task An_unreadable_payload_is_abandoned_with_its_cause_and_creates_nothing()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var evt = await QueueRawEventAsync(tenant, channel, "MSG1", "ceci n'est pas du JSON");

        var outcome = await ProcessAsync(tenant, evt);

        Assert.Equal(ProcessOutcome.Abandoned, outcome);
        await using var read = Database.CreateContext(tenant.Id);
        var stored = await read.ExternalEvents.SingleAsync();
        Assert.True(stored.IsProcessed);
        Assert.NotNull(stored.LastError);
        Assert.Equal(0, await read.Messages.CountAsync());
        Assert.Equal(0, await read.Customers.CountAsync());
        Assert.Equal(0, await read.ChannelIdentities.CountAsync());
    }

    [Fact]
    public async Task Data_is_created_for_the_tenant_of_the_event_only()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var channelA = await SeedChannelAsync(a);
        await SeedChannelAsync(b);

        await ReceiveAsync(a, channelA, "MSG1", "Bonjour");

        await using var readB = Database.CreateContext(b.Id);
        Assert.Empty(await readB.Conversations.ToListAsync());
        Assert.Empty(await readB.Messages.ToListAsync());
    }

    [Fact]
    public async Task Subscribers_of_the_tenant_are_notified()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var channel = await SeedChannelAsync(a);
        var receivedByA = new List<InboxEvent>();
        var receivedByB = new List<InboxEvent>();
        using var subA = Notifier.Subscribe(a.Id, e => { receivedByA.Add(e); return Task.CompletedTask; });
        using var subB = Notifier.Subscribe(b.Id, e => { receivedByB.Add(e); return Task.CompletedTask; });

        var conversationId = await ReceiveAsync(a, channel, "MSG1", "Bonjour");

        var evt = Assert.Single(receivedByA);
        Assert.Equal(conversationId, evt.ConversationId);
        Assert.Equal(InboxEventKind.MessageReceived, evt.Kind);
        Assert.Empty(receivedByB);
    }
}
