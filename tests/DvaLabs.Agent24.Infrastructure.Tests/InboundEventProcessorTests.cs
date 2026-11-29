using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Inbox;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class InboundEventProcessorTests : InboxTestBase
{
    [Fact]
    public async Task A_message_creates_contact_conversation_and_message()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var evt = await QueueEventAsync(tenant, channel, "MSG1", "Bonjour, quels sont vos prix ?");

        var outcome = await ProcessAsync(tenant, evt);

        Assert.Equal(ProcessOutcome.Processed, outcome);
        await using var read = Database.CreateContext(tenant.Id);
        var contact = await read.Contacts.SingleAsync();
        Assert.Equal("Awa", contact.DisplayName);
        Assert.Equal(Phone1, contact.ExternalId);
        var conversation = await read.Conversations.SingleAsync();
        Assert.Equal(1, conversation.UnreadCount);
        Assert.Equal("Bonjour, quels sont vos prix ?", conversation.LastMessagePreview);
        Assert.Equal(ConversationMode.Agent, conversation.Mode);
        var message = await read.Messages.SingleAsync();
        Assert.Equal(MessageDirection.Inbound, message.Direction);
        Assert.Equal(MessageSender.Customer, message.Sender);
        Assert.Equal("MSG1", message.ExternalMessageId);
        Assert.Equal(T0, message.CreatedAt);
        Assert.True((await read.InboundEvents.SingleAsync()).IsProcessed);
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
        Assert.Equal(1, await read.Contacts.CountAsync());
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
        Assert.Equal(InboundEventProcessor.MediaPlaceholder, (await read.Conversations.SingleAsync()).LastMessagePreview);
    }

    [Fact]
    public async Task A_new_push_name_updates_the_contact()
    {
        var tenant = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await ReceiveAsync(tenant, channel, "MSG1", "Bonjour", name: "Awa");
        await ReceiveAsync(tenant, channel, "MSG2", "Re", name: "Awa K.");

        await using var read = Database.CreateContext(tenant.Id);
        Assert.Equal("Awa K.", (await read.Contacts.SingleAsync()).DisplayName);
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
        var stored = await read.InboundEvents.SingleAsync();
        Assert.True(stored.IsProcessed);
        Assert.NotNull(stored.LastError);
        Assert.Equal(0, await read.Messages.CountAsync());
        Assert.Equal(0, await read.Contacts.CountAsync());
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
