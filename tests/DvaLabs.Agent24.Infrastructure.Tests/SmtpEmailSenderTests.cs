using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class SmtpEmailSenderTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly EmailMessage Message =
        new("client@example.com", "Votre code d'activation", "<p>Code : <b>123456</b></p>", "Code : 123456");

    /// <summary>Réglages type Mailpit : aucun TLS, aucune authentification.</summary>
    private static EmailOptions LocalOptions(int port = 1025, Action<EmailOptions>? configure = null)
    {
        var options = new EmailOptions
        {
            Host = "127.0.0.1",
            Port = port,
            FromAddress = "no-reply@example.com",
            FromName = "24Agent",
            UseStartTls = false,
            TimeoutSeconds = 5,
        };
        configure?.Invoke(options);
        return options;
    }

    private static SmtpEmailSender Sender(EmailOptions options) =>
        new(MsOptions.Create(options), NullLogger<SmtpEmailSender>.Instance, TimeProvider.System);

    // --- Construction du message ---

    [Fact]
    public void The_message_has_sender_recipient_subject_and_both_bodies()
    {
        var mime = SmtpEmailSender.BuildMessage(LocalOptions(), Message, Now);

        var from = Assert.Single(mime.From.Mailboxes);
        Assert.Equal("no-reply@example.com", from.Address);
        Assert.Equal("24Agent", from.Name);
        Assert.Equal("client@example.com", Assert.Single(mime.To.Mailboxes).Address);
        Assert.Equal("Votre code d'activation", mime.Subject);
        Assert.Equal(Now, mime.Date);
        Assert.False(string.IsNullOrEmpty(mime.MessageId));
        Assert.Contains("123456", mime.HtmlBody);
        Assert.Contains("123456", mime.TextBody);
    }

    [Fact]
    public void The_recipient_address_is_trimmed()
    {
        var mime = SmtpEmailSender.BuildMessage(LocalOptions(), Message with { To = "  client@example.com " }, Now);

        Assert.Equal("client@example.com", Assert.Single(mime.To.Mailboxes).Address);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pas-une-adresse")]
    [InlineData("a@example.com, b@example.com")]
    [InlineData("Nom <a@example.com>")]
    [InlineData("a@example.com\r\nBcc: x@example.com")]
    public void An_invalid_recipient_is_rejected(string to)
    {
        var ex = Assert.Throws<EmailSendException>(() =>
            SmtpEmailSender.BuildMessage(LocalOptions(), Message with { To = to }, Now));

        Assert.Equal(EmailFailureKind.InvalidMessage, ex.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Sujet\r\nBcc: x@example.com")]
    public void An_invalid_subject_is_rejected(string subject)
    {
        var ex = Assert.Throws<EmailSendException>(() =>
            SmtpEmailSender.BuildMessage(LocalOptions(), Message with { Subject = subject }, Now));

        Assert.Equal(EmailFailureKind.InvalidMessage, ex.Kind);
    }

    [Fact]
    public void An_over_long_subject_is_rejected()
    {
        var ex = Assert.Throws<EmailSendException>(() =>
            SmtpEmailSender.BuildMessage(LocalOptions(), Message with { Subject = new string('a', 256) }, Now));

        Assert.Equal(EmailFailureKind.InvalidMessage, ex.Kind);
    }

    [Theory]
    [InlineData("", "texte")]
    [InlineData("<p>html</p>", "")]
    [InlineData("  ", "texte")]
    public void Both_bodies_are_required(string html, string text)
    {
        var ex = Assert.Throws<EmailSendException>(() =>
            SmtpEmailSender.BuildMessage(LocalOptions(), Message with { HtmlBody = html, TextBody = text }, Now));

        Assert.Equal(EmailFailureKind.InvalidMessage, ex.Kind);
    }

    [Fact]
    public void An_exception_message_never_contains_the_recipient_or_the_content()
    {
        var ex = Assert.Throws<EmailSendException>(() =>
            SmtpEmailSender.BuildMessage(LocalOptions(), Message with { Subject = "" }, Now));

        Assert.DoesNotContain("client@example.com", ex.Message);
        Assert.DoesNotContain("123456", ex.Message);
    }

    // --- Envoi ---

    [Fact]
    public async Task Invalid_options_fail_with_a_configuration_error_before_any_network_call()
    {
        var sender = Sender(LocalOptions(configure: o => o.Host = ""));

        var ex = await Assert.ThrowsAsync<EmailSendException>(() => sender.SendAsync(Message));

        Assert.Equal(EmailFailureKind.Configuration, ex.Kind);
        Assert.False(ex.IsTransient);
    }

    [Fact]
    public async Task A_message_is_delivered_to_the_smtp_server()
    {
        using var server = new FakeSmtpServer();
        var sender = Sender(LocalOptions(server.Port));

        await sender.SendAsync(Message);

        Assert.Contains("client@example.com", Assert.Single(server.Recipients));
        var data = Assert.Single(server.Data);
        Assert.Contains("Subject: Votre code d'activation", data);
        Assert.Contains("client@example.com", data);
    }

    [Fact]
    public async Task A_permanent_refusal_is_reported_as_permanent()
    {
        using var server = new FakeSmtpServer { RcptReply = "550 5.1.1 Utilisateur inconnu" };
        var sender = Sender(LocalOptions(server.Port));

        var ex = await Assert.ThrowsAsync<EmailSendException>(() => sender.SendAsync(Message));

        Assert.Equal(EmailFailureKind.Permanent, ex.Kind);
        Assert.False(ex.IsTransient);
        Assert.Empty(server.Data);
    }

    [Fact]
    public async Task A_temporary_refusal_is_reported_as_transient()
    {
        using var server = new FakeSmtpServer { RcptReply = "451 4.3.0 Réessayez plus tard" };
        var sender = Sender(LocalOptions(server.Port));

        var ex = await Assert.ThrowsAsync<EmailSendException>(() => sender.SendAsync(Message));

        Assert.Equal(EmailFailureKind.Transient, ex.Kind);
        Assert.True(ex.IsTransient);
    }

    [Fact]
    public async Task A_refusal_error_does_not_leak_the_server_reply_or_the_recipient()
    {
        using var server = new FakeSmtpServer { RcptReply = "550 5.1.1 client@example.com inconnu" };
        var sender = Sender(LocalOptions(server.Port));

        var ex = await Assert.ThrowsAsync<EmailSendException>(() => sender.SendAsync(Message));

        Assert.DoesNotContain("client@example.com", ex.ToString());
        Assert.Null(ex.InnerException);
    }

    [Fact]
    public async Task A_server_that_does_not_answer_times_out_as_a_transient_error()
    {
        using var server = new FakeSmtpServer { Silent = true };
        var sender = Sender(LocalOptions(server.Port, o => o.TimeoutSeconds = 1));

        var ex = await Assert.ThrowsAsync<EmailSendException>(() => sender.SendAsync(Message));

        Assert.Equal(EmailFailureKind.Transient, ex.Kind);
    }

    [Fact]
    public async Task An_unreachable_server_is_reported_as_transient()
    {
        // Un écouteur ouvert puis fermé donne un port libre où personne n'écoute.
        int closedPort;
        using (var server = new FakeSmtpServer())
            closedPort = server.Port;
        var sender = Sender(LocalOptions(closedPort));

        var ex = await Assert.ThrowsAsync<EmailSendException>(() => sender.SendAsync(Message));

        Assert.Equal(EmailFailureKind.Transient, ex.Kind);
    }

    [Fact]
    public async Task Cancellation_requested_by_the_caller_is_not_turned_into_an_email_error()
    {
        using var server = new FakeSmtpServer();
        var sender = Sender(LocalOptions(server.Port));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.SendAsync(Message, cts.Token));
    }
}
