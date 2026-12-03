using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class MessageTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Conversation = Guid.NewGuid();

    [Fact]
    public void Inbound_text_is_a_delivered_customer_text()
    {
        var m = Message.InboundText(Tenant, Conversation, "Bonjour", "WA-1");

        Assert.Equal(MessageKind.Text, m.Kind);
        Assert.Equal(MessageDirection.Inbound, m.Direction);
        Assert.Equal(MessageSender.Customer, m.Sender);
        Assert.Equal(MessageStatus.Delivered, m.Status);
        Assert.Equal("Bonjour", m.Text);
        Assert.Equal("WA-1", m.ExternalMessageId);
        Assert.Null(m.AuthorUserId);
        Assert.Null(m.ReplyToMessageId);
        Assert.Null(m.MetadataJson);
    }

    [Fact]
    public void Inbound_text_tolerates_an_empty_text_so_unrecognised_content_is_not_lost()
    {
        Assert.Equal("", Message.InboundText(Tenant, Conversation, null).Text);
        Assert.Equal("", Message.InboundText(Tenant, Conversation, "").Text);
    }

    [Fact]
    public void Inbound_text_rejects_a_text_over_the_limit()
    {
        var tooLong = new string('a', Message.TextMaxLength + 1);

        Assert.Throws<ArgumentException>(() => Message.InboundText(Tenant, Conversation, tooLong));
        Assert.Equal(Message.TextMaxLength, Message.InboundText(Tenant, Conversation, tooLong[..^1]).Text.Length);
    }

    [Theory]
    [InlineData(MessageKind.Image)]
    [InlineData(MessageKind.Audio)]
    [InlineData(MessageKind.Document)]
    [InlineData(MessageKind.Sticker)]
    public void Inbound_media_keeps_its_kind_and_may_have_no_caption(MessageKind kind)
    {
        var m = Message.InboundMedia(Tenant, Conversation, kind, null, "WA-2");

        Assert.Equal(kind, m.Kind);
        Assert.Equal("", m.Text);
        Assert.Equal(MessageDirection.Inbound, m.Direction);
        Assert.Equal(MessageSender.Customer, m.Sender);
        Assert.Equal(MessageStatus.Delivered, m.Status);
    }

    [Theory]
    [InlineData(MessageKind.Text)]
    [InlineData(MessageKind.System)]
    [InlineData((MessageKind)99)]
    public void Inbound_media_rejects_a_kind_that_is_not_a_media(MessageKind kind)
    {
        Assert.Throws<ArgumentException>(() => Message.InboundMedia(Tenant, Conversation, kind, "légende"));
    }

    [Fact]
    public void Agent_message_is_pending_and_sent_by_the_agent()
    {
        var m = Message.SentByAgent(Tenant, Conversation, MessageKind.Text, "Voici nos tarifs.");

        Assert.Equal(MessageDirection.Outbound, m.Direction);
        Assert.Equal(MessageSender.Agent, m.Sender);
        Assert.Equal(MessageStatus.Pending, m.Status);
        Assert.Null(m.AuthorUserId);
        Assert.Null(m.ExternalMessageId);
    }

    [Fact]
    public void Agent_can_send_a_photo_without_caption()
    {
        var m = Message.SentByAgent(Tenant, Conversation, MessageKind.Image, null);

        Assert.Equal(MessageKind.Image, m.Kind);
        Assert.Equal("", m.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Agent_text_message_requires_a_text(string? text)
    {
        Assert.Throws<ArgumentException>(() => Message.SentByAgent(Tenant, Conversation, MessageKind.Text, text));
    }

    [Fact]
    public void Agent_cannot_send_a_system_message_or_an_unknown_kind()
    {
        Assert.Throws<ArgumentException>(() => Message.SentByAgent(Tenant, Conversation, MessageKind.System, "note"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Message.SentByAgent(Tenant, Conversation, (MessageKind)99, "x"));
    }

    [Fact]
    public void Human_message_records_its_author()
    {
        var author = Guid.NewGuid();

        var m = Message.SentByHuman(Tenant, Conversation, author, MessageKind.Text, "Je prends la main.");

        Assert.Equal(MessageSender.Human, m.Sender);
        Assert.Equal(MessageDirection.Outbound, m.Direction);
        Assert.Equal(MessageStatus.Pending, m.Status);
        Assert.Equal(author, m.AuthorUserId);
    }

    [Fact]
    public void Human_message_from_the_owners_phone_has_no_author()
    {
        Assert.Null(Message.SentByHuman(Tenant, Conversation, null, MessageKind.Text, "Bonjour").AuthorUserId);
    }

    [Fact]
    public void Human_message_rejects_an_empty_author_an_empty_text_and_the_system_kind()
    {
        Assert.Throws<ArgumentException>(() => Message.SentByHuman(Tenant, Conversation, Guid.Empty, MessageKind.Text, "x"));
        Assert.Throws<ArgumentException>(() => Message.SentByHuman(Tenant, Conversation, null, MessageKind.Text, " "));
        Assert.Throws<ArgumentException>(() => Message.SentByHuman(Tenant, Conversation, null, MessageKind.System, "x"));
    }

    [Fact]
    public void System_note_is_never_pending_so_it_is_never_sent()
    {
        var m = Message.SystemNote(Tenant, Conversation, "Un responsable a pris la main.");

        Assert.Equal(MessageKind.System, m.Kind);
        Assert.Equal(MessageSender.System, m.Sender);
        Assert.Equal(MessageStatus.Delivered, m.Status);
    }

    [Fact]
    public void System_note_requires_a_text()
    {
        Assert.Throws<ArgumentException>(() => Message.SystemNote(Tenant, Conversation, ""));
    }

    [Fact]
    public void A_reply_keeps_the_cited_message_and_rejects_an_empty_id()
    {
        var cited = Guid.NewGuid();

        Assert.Equal(cited, Message.InboundText(Tenant, Conversation, "ok", replyToMessageId: cited).ReplyToMessageId);
        Assert.Equal(cited, Message.SentByAgent(Tenant, Conversation, MessageKind.Text, "ok", cited).ReplyToMessageId);
        Assert.Throws<ArgumentException>(() => Message.InboundText(Tenant, Conversation, "ok", replyToMessageId: Guid.Empty));
    }

    [Fact]
    public void Tenant_and_conversation_are_required()
    {
        Assert.Throws<ArgumentException>(() => Message.InboundText(Guid.Empty, Conversation, "x"));
        Assert.Throws<ArgumentException>(() => Message.InboundText(Tenant, Guid.Empty, "x"));
    }

    [Fact]
    public void Metadata_accepts_valid_json_and_empty_clears_it()
    {
        var m = Message.InboundText(Tenant, Conversation, "x");

        m.SetMetadata("{\"forwarded\":true}");
        Assert.Equal("{\"forwarded\":true}", m.MetadataJson);

        m.SetMetadata("  ");
        Assert.Null(m.MetadataJson);
    }

    [Fact]
    public void Metadata_rejects_invalid_or_oversized_json_without_echoing_it()
    {
        var m = Message.InboundText(Tenant, Conversation, "x");

        var invalid = Assert.Throws<ArgumentException>(() => m.SetMetadata("pas du json secret"));
        Assert.DoesNotContain("secret", invalid.Message);
        Assert.Throws<ArgumentException>(() => m.SetMetadata("\"" + new string('a', Message.MetadataMaxLength) + "\""));
    }

    [Fact]
    public void Status_rules_are_unchanged()
    {
        var m = Message.SentByHuman(Tenant, Conversation, null, MessageKind.Text, "x");

        m.MarkSent("WA-OUT");
        Assert.Equal(MessageStatus.Sent, m.Status);
        Assert.Equal("WA-OUT", m.ExternalMessageId);

        m.MarkFailed();
        Assert.Equal(MessageStatus.Failed, m.Status);
    }

    [Fact]
    public void MarkSent_without_an_identifier_keeps_the_existing_one()
    {
        var m = Message.InboundText(Tenant, Conversation, "x", "WA-1");

        m.MarkSent();

        Assert.Equal("WA-1", m.ExternalMessageId);
    }

    [Fact]
    public void StampAt_stores_the_date_in_utc()
    {
        var m = Message.InboundText(Tenant, Conversation, "x");
        var local = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(1));

        m.StampAt(local);

        Assert.Equal(TimeSpan.Zero, m.CreatedAt.Offset);
        Assert.Equal(local, m.CreatedAt);
    }
}
