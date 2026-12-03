using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class ConversationInboxTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static Conversation New() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void Inbound_message_sets_preview_date_and_unread()
    {
        var c = New();

        c.RegisterInbound("Bonjour", T0);

        Assert.Equal("Bonjour", c.LastMessagePreview);
        Assert.Equal(T0, c.LastMessageAt);
        Assert.Equal(1, c.UnreadCount);
    }

    [Fact]
    public void Outbound_message_updates_preview_but_not_unread()
    {
        var c = New();
        c.RegisterInbound("Bonjour", T0);

        c.RegisterOutbound("Bonjour, que puis-je faire ?", T0.AddMinutes(1));

        Assert.Equal("Bonjour, que puis-je faire ?", c.LastMessagePreview);
        Assert.Equal(1, c.UnreadCount);
    }

    [Fact]
    public void MarkRead_resets_unread()
    {
        var c = New();
        c.RegisterInbound("a", T0);
        c.RegisterInbound("b", T0.AddSeconds(5));

        c.MarkRead();

        Assert.Equal(0, c.UnreadCount);
    }

    [Fact]
    public void A_late_older_message_counts_as_unread_but_keeps_the_latest_preview()
    {
        var c = New();
        c.RegisterInbound("récent", T0.AddMinutes(5));

        c.RegisterInbound("ancien", T0);

        Assert.Equal("récent", c.LastMessagePreview);
        Assert.Equal(T0.AddMinutes(5), c.LastMessageAt);
        Assert.Equal(2, c.UnreadCount);
    }

    [Fact]
    public void Long_multiline_text_gives_a_short_single_line_preview()
    {
        var c = New();

        c.RegisterInbound("ligne un\n\nligne deux " + new string('x', 500), T0);

        Assert.NotNull(c.LastMessagePreview);
        Assert.True(c.LastMessagePreview!.Length <= Conversation.PreviewMaxLength);
        Assert.DoesNotContain('\n', c.LastMessagePreview);
        Assert.EndsWith("…", c.LastMessagePreview);
        Assert.StartsWith("ligne un ligne deux", c.LastMessagePreview);
    }
}
