using DvaLabs.Agent24.Application.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class EmailOutboxTests : IDisposable
{
    private static readonly EmailMessage Message =
        new("client@example.com", "Votre code d'activation", "<p>Code : <b>123456</b></p>", "Code : 123456");

    private readonly OutboxHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Enqueue_stores_a_pending_email_due_immediately_without_any_tenant()
    {
        await _h.EnqueueAsync(Message);

        var row = await _h.ReadSingleAsync();
        Assert.Equal("client@example.com", row.Recipient);
        Assert.Equal("Votre code d'activation", row.Subject);
        Assert.Equal(Message.HtmlBody, row.HtmlBody);
        Assert.Equal(Message.TextBody, row.TextBody);
        Assert.True(row.IsPending);
        Assert.Equal(0, row.Attempts);
        Assert.Equal(OutboxHarness.T0, row.NextAttemptAt);
        Assert.Null(row.SentAt);
    }

    [Fact]
    public async Task Enqueue_does_not_send_anything_itself()
    {
        await _h.EnqueueAsync(Message);

        Assert.Empty(_h.Fake.Sent);
    }

    [Fact]
    public async Task Several_emails_are_all_stored()
    {
        await _h.EnqueueAsync(Message with { To = "a@example.com" });
        await _h.EnqueueAsync(Message with { To = "b@example.com" });

        var rows = await _h.ReadAllAsync();
        Assert.Equal(new[] { "a@example.com", "b@example.com" }, rows.Select(r => r.Recipient).OrderBy(r => r).ToArray());
    }

    [Theory]
    [InlineData("", "Sujet", "<p>x</p>", "x")]
    [InlineData("a@example.com", "", "<p>x</p>", "x")]
    [InlineData("a@example.com", "Sujet", "", "x")]
    [InlineData("a@example.com", "Sujet", "<p>x</p>", "")]
    public async Task An_incomplete_message_is_rejected_and_nothing_is_stored(string to, string subject, string html, string text)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _h.EnqueueAsync(new EmailMessage(to, subject, html, text)));

        Assert.Empty(await _h.ReadAllAsync());
    }
}
