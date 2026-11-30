using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class OutboundEmailTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private static OutboundEmail New(string recipient = "client@example.com", string subject = "Sujet",
        string html = "<p>Code 123456</p>", string text = "Code 123456", DateTimeOffset? at = null) =>
        new(recipient, subject, html, text, at ?? T0);

    [Fact]
    public void A_new_email_is_pending_and_due_immediately()
    {
        var e = New();

        Assert.True(e.IsPending);
        Assert.False(e.IsSent);
        Assert.False(e.IsAbandoned);
        Assert.Equal(0, e.Attempts);
        Assert.Null(e.LastError);
        Assert.Equal(T0, e.NextAttemptAt);
        Assert.Equal("<p>Code 123456</p>", e.HtmlBody);
        Assert.Equal("Code 123456", e.TextBody);
    }

    [Fact]
    public void The_recipient_is_trimmed()
    {
        Assert.Equal("client@example.com", New(recipient: "  client@example.com ").Recipient);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_recipient_is_rejected(string recipient)
    {
        Assert.Throws<ArgumentException>(() => New(recipient: recipient));
    }

    [Fact]
    public void A_too_long_recipient_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => New(recipient: new string('a', 321)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_subject_is_rejected(string subject)
    {
        Assert.Throws<ArgumentException>(() => New(subject: subject));
    }

    [Fact]
    public void A_too_long_subject_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => New(subject: new string('a', 256)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_html_body_is_rejected(string html)
    {
        Assert.Throws<ArgumentException>(() => New(html: html));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_text_body_is_rejected(string text)
    {
        Assert.Throws<ArgumentException>(() => New(text: text));
    }

    [Fact]
    public void Dates_are_normalised_to_utc()
    {
        var local = new DateTimeOffset(2026, 11, 30, 11, 0, 0, TimeSpan.FromHours(1));

        var e = New(at: local);

        Assert.Equal(TimeSpan.Zero, e.NextAttemptAt.Offset);
        Assert.Equal(local.UtcDateTime, e.NextAttemptAt.UtcDateTime);
    }

    [Fact]
    public void MarkSent_records_the_date_and_clears_both_bodies()
    {
        var e = New();

        e.MarkSent(T0.AddSeconds(3));

        Assert.True(e.IsSent);
        Assert.False(e.IsPending);
        Assert.Equal(T0.AddSeconds(3), e.SentAt);
        Assert.Null(e.HtmlBody);
        Assert.Null(e.TextBody);
        Assert.Equal("client@example.com", e.Recipient); // utile au diagnostic jusqu'à la purge
        Assert.Equal("Sujet", e.Subject);
    }

    [Fact]
    public void MarkSent_twice_is_rejected()
    {
        var e = New();
        e.MarkSent(T0);

        Assert.Throws<InvalidOperationException>(() => e.MarkSent(T0));
    }

    [Fact]
    public void RecordFailure_below_the_limit_keeps_the_email_pending_and_schedules_a_retry()
    {
        var e = New();

        e.RecordFailure("Transient", T0, maxAttempts: 5, retryDelay: TimeSpan.FromMinutes(1));

        Assert.Equal(1, e.Attempts);
        Assert.Equal("Transient", e.LastError);
        Assert.True(e.IsPending);
        Assert.Equal(T0.AddMinutes(1), e.NextAttemptAt);
        Assert.NotNull(e.HtmlBody); // encore nécessaire pour la prochaine tentative
        Assert.NotNull(e.TextBody);
    }

    [Fact]
    public void RecordFailure_at_the_limit_abandons_the_email_and_clears_the_bodies()
    {
        var e = New();

        for (var i = 0; i < 5; i++)
            e.RecordFailure("Transient", T0.AddMinutes(i), maxAttempts: 5, retryDelay: TimeSpan.FromMinutes(1));

        Assert.True(e.IsAbandoned);
        Assert.False(e.IsPending);
        Assert.False(e.IsSent);
        Assert.Equal(5, e.Attempts);
        Assert.Equal("Transient", e.LastError);
        Assert.Equal(T0.AddMinutes(4), e.AbandonedAt);
        Assert.Null(e.HtmlBody);
        Assert.Null(e.TextBody);
    }

    [Fact]
    public void Abandon_gives_up_immediately_with_the_cause()
    {
        var e = New();

        e.Abandon("Permanent", T0);

        Assert.True(e.IsAbandoned);
        Assert.Equal(1, e.Attempts);
        Assert.Equal("Permanent", e.LastError);
        Assert.Null(e.HtmlBody);
        Assert.Null(e.TextBody);
    }

    [Fact]
    public void A_sent_email_cannot_fail_or_be_abandoned_afterwards()
    {
        var e = New();
        e.MarkSent(T0);

        Assert.Throws<InvalidOperationException>(() => e.RecordFailure("Transient", T0, 5, TimeSpan.FromMinutes(1)));
        Assert.Throws<InvalidOperationException>(() => e.Abandon("Permanent", T0));
    }

    [Fact]
    public void An_abandoned_email_cannot_be_sent_afterwards()
    {
        var e = New();
        e.Abandon("Permanent", T0);

        Assert.Throws<InvalidOperationException>(() => e.MarkSent(T0));
        Assert.Null(e.SentAt);
    }

    [Fact]
    public void A_failure_without_cause_is_rejected()
    {
        var e = New();

        Assert.Throws<ArgumentException>(() => e.RecordFailure(" ", T0, 5, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(() => e.Abandon("", T0));
        Assert.Equal(0, e.Attempts);
    }

    [Fact]
    public void A_long_cause_is_truncated()
    {
        var e = New();

        e.Abandon(new string('x', 800), T0);

        Assert.Equal(OutboundEmail.LastErrorMaxLength, e.LastError!.Length);
    }
}
