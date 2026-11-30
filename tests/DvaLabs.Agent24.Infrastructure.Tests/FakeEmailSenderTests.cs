using DvaLabs.Agent24.Application.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class FakeEmailSenderTests
{
    private static readonly EmailMessage Message = new("a@example.com", "Sujet", "<p>Bonjour</p>", "Bonjour");

    [Fact]
    public async Task Sent_messages_are_recorded_in_order()
    {
        var sender = new FakeEmailSender();

        await sender.SendAsync(Message);
        await sender.SendAsync(Message with { Subject = "Second" });

        Assert.Equal(new[] { "Sujet", "Second" }, sender.Sent.Select(m => m.Subject).ToArray());
    }

    [Fact]
    public async Task A_simulated_failure_throws_a_typed_error_and_records_nothing()
    {
        var sender = new FakeEmailSender { FailWith = EmailFailureKind.Transient };

        var ex = await Assert.ThrowsAsync<EmailSendException>(() => sender.SendAsync(Message));

        Assert.True(ex.IsTransient);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public void Only_transient_failures_are_worth_retrying()
    {
        foreach (var kind in Enum.GetValues<EmailFailureKind>())
        {
            var ex = new EmailSendException(kind, "x");
            Assert.Equal(kind == EmailFailureKind.Transient, ex.IsTransient);
        }
    }

    [Fact]
    public void ToString_never_exposes_the_message_content()
    {
        var message = new EmailMessage("secret@example.com", "Objet secret", "<p>123456</p>", "Code 123456");

        var text = message.ToString();

        Assert.DoesNotContain("123456", text);
        Assert.DoesNotContain("secret@example.com", text);
        Assert.DoesNotContain("Objet secret", text);
    }
}
