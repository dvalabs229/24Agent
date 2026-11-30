using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Mailing;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class OutboundEmailWorkerTests : IDisposable
{
    private static readonly EmailMessage Message =
        new("client@example.com", "Votre code d'activation", "<p>Code : <b>123456</b></p>", "Code : 123456");

    private readonly OutboxHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task A_pending_email_is_sent_and_marked_sent()
    {
        await _h.EnqueueAsync(Message);

        var result = await _h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(1, 0, 0), result);
        var sent = Assert.Single(_h.Fake.Sent);
        Assert.Equal(Message, sent);
        var row = await _h.ReadSingleAsync();
        Assert.True(row.IsSent);
        Assert.Equal(OutboxHarness.T0, row.SentAt);
        Assert.Equal(0, row.Attempts);
    }

    [Fact]
    public async Task The_bodies_are_cleared_once_the_email_is_sent()
    {
        await _h.EnqueueAsync(Message);

        await _h.NewWorker().RunOnceAsync(CancellationToken.None);

        var row = await _h.ReadSingleAsync();
        Assert.Null(row.HtmlBody);
        Assert.Null(row.TextBody);
        // Le code ne subsiste nulle part dans la ligne.
        Assert.DoesNotContain("123456", row.Subject);
        Assert.DoesNotContain("123456", row.LastError ?? string.Empty);
    }

    [Fact]
    public async Task A_sent_email_is_never_sent_twice()
    {
        await _h.EnqueueAsync(Message);
        var worker = _h.NewWorker();

        await worker.RunOnceAsync(CancellationToken.None);
        _h.Clock.Advance(TimeSpan.FromHours(1));
        var second = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(0, 0, 0), second);
        Assert.Single(_h.Fake.Sent);
    }

    [Fact]
    public async Task An_email_not_yet_due_is_left_alone()
    {
        await _h.SeedAsync(new OutboundEmail("a@example.com", "Sujet", "<p>x</p>", "x", OutboxHarness.T0.AddMinutes(10)));

        var result = await _h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(0, 0, 0), result);
        Assert.Empty(_h.Fake.Sent);
    }

    [Fact]
    public async Task A_temporary_failure_schedules_a_retry_and_keeps_the_bodies()
    {
        _h.Fake.FailWith = EmailFailureKind.Transient;
        await _h.EnqueueAsync(Message);
        var worker = _h.NewWorker();

        var result = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(0, 1, 0), result);
        var row = await _h.ReadSingleAsync();
        Assert.True(row.IsPending);
        Assert.Equal(1, row.Attempts);
        Assert.Equal("Transient", row.LastError);
        Assert.Equal(OutboxHarness.T0 + OutboundEmailWorker.RetryDelay(1), row.NextAttemptAt);
        Assert.Equal(Message.HtmlBody, row.HtmlBody);
        Assert.Equal(Message.TextBody, row.TextBody);

        // Pas de rejeu immédiat : l'attente est respectée.
        _h.Fake.FailWith = null;
        var tooEarly = await worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal(new OutboundBatchResult(0, 0, 0), tooEarly);
        Assert.Empty(_h.Fake.Sent);
    }

    [Fact]
    public async Task After_a_failure_the_email_is_sent_once_the_delay_has_passed()
    {
        _h.Fake.FailWith = EmailFailureKind.Transient;
        await _h.EnqueueAsync(Message);
        var worker = _h.NewWorker();
        await worker.RunOnceAsync(CancellationToken.None);

        _h.Fake.FailWith = null; // le relais est revenu
        _h.Clock.Advance(OutboundEmailWorker.RetryDelay(1));
        var result = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(1, 0, 0), result);
        Assert.Equal(Message, Assert.Single(_h.Fake.Sent));
        var row = await _h.ReadSingleAsync();
        Assert.True(row.IsSent);
        Assert.Equal(1, row.Attempts); // une tentative échouée avant le succès
        Assert.Null(row.HtmlBody);
        Assert.Null(row.TextBody);
    }

    [Fact]
    public async Task The_email_is_abandoned_with_its_cause_after_five_failed_attempts()
    {
        _h.Fake.FailWith = EmailFailureKind.Transient;
        await _h.EnqueueAsync(Message);
        var worker = _h.NewWorker();

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var retry = await worker.RunOnceAsync(CancellationToken.None);
            Assert.Equal(new OutboundBatchResult(0, 1, 0), retry);
            Assert.True((await _h.ReadSingleAsync()).IsPending);
            _h.Clock.Advance(TimeSpan.FromHours(1)); // largement au-delà de la plus longue attente
        }

        var last = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(0, 0, 1), last);
        var row = await _h.ReadSingleAsync();
        Assert.True(row.IsAbandoned);
        Assert.False(row.IsSent);
        Assert.Equal(OutboundEmailWorker.MaxAttempts, row.Attempts);
        Assert.Equal("Transient", row.LastError);
        Assert.Null(row.HtmlBody);
        Assert.Null(row.TextBody);

        // Un e-mail abandonné n'est plus jamais rejoué, même si le relais revient.
        _h.Fake.FailWith = null;
        _h.Clock.Advance(TimeSpan.FromHours(1));
        var after = await worker.RunOnceAsync(CancellationToken.None);
        Assert.Equal(new OutboundBatchResult(0, 0, 0), after);
        Assert.Empty(_h.Fake.Sent);
    }

    [Fact]
    public void The_wait_between_attempts_grows()
    {
        for (var failed = 2; failed <= 4; failed++)
            Assert.True(OutboundEmailWorker.RetryDelay(failed) > OutboundEmailWorker.RetryDelay(failed - 1));

        Assert.True(OutboundEmailWorker.RetryDelay(1) > TimeSpan.Zero);
        // Au-delà du nombre prévu d'échecs, on garde la dernière attente.
        Assert.Equal(OutboundEmailWorker.RetryDelay(4), OutboundEmailWorker.RetryDelay(9));
    }

    [Theory]
    [InlineData(EmailFailureKind.Permanent)]
    [InlineData(EmailFailureKind.InvalidMessage)]
    [InlineData(EmailFailureKind.Authentication)]
    [InlineData(EmailFailureKind.Configuration)]
    public async Task A_failure_that_cannot_succeed_on_retry_is_abandoned_at_once(EmailFailureKind kind)
    {
        _h.Fake.FailWith = kind;
        await _h.EnqueueAsync(Message);

        var result = await _h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(0, 0, 1), result);
        var row = await _h.ReadSingleAsync();
        Assert.True(row.IsAbandoned);
        Assert.Equal(1, row.Attempts);
        Assert.Equal(kind.ToString(), row.LastError);
        Assert.Null(row.HtmlBody);
        Assert.Null(row.TextBody);
    }

    [Fact]
    public async Task An_unexpected_error_is_retried_and_only_its_type_is_kept()
    {
        using var h = new OutboxHarness(new ScriptedEmailSender((_, _) =>
            new InvalidOperationException("boom pour client@example.com, code 123456")));
        await h.EnqueueAsync(Message);

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(0, 1, 0), result);
        var row = await h.ReadSingleAsync();
        Assert.True(row.IsPending);
        Assert.Equal("InvalidOperationException", row.LastError);
        Assert.DoesNotContain("123456", row.LastError);
        Assert.DoesNotContain("client@example.com", row.LastError);
    }

    [Fact]
    public async Task One_failing_email_does_not_block_the_others()
    {
        var sender = new ScriptedEmailSender((m, _) =>
            m.To == "a@example.com" ? new EmailSendException(EmailFailureKind.Transient, "Échec simulé.") : null);
        using var h = new OutboxHarness(sender);
        await h.EnqueueAsync(Message with { To = "a@example.com" });
        await h.EnqueueAsync(Message with { To = "b@example.com" });

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new OutboundBatchResult(1, 1, 0), result);
        Assert.Equal("b@example.com", Assert.Single(sender.Sent).To);
        var rows = await h.ReadAllAsync();
        Assert.True(rows.Single(r => r.Recipient == "a@example.com").IsPending);
        Assert.True(rows.Single(r => r.Recipient == "b@example.com").IsSent);
    }

    [Fact]
    public async Task Stopping_the_application_is_not_counted_as_a_failure()
    {
        using var cts = new CancellationTokenSource();
        using var h = new OutboxHarness(new ScriptedEmailSender((_, ct) =>
        {
            cts.Cancel();
            return new OperationCanceledException(ct);
        }));
        await h.EnqueueAsync(Message);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.NewWorker().RunOnceAsync(cts.Token));

        var row = await h.ReadSingleAsync();
        Assert.True(row.IsPending);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.LastError);
        Assert.NotNull(row.HtmlBody);
    }

    [Fact]
    public async Task Purge_removes_old_sent_and_abandoned_rows_only()
    {
        var now = OutboxHarness.T0;
        var oldSent = New("old-sent@example.com");
        oldSent.MarkSent(now - OutboundEmailWorker.RetentionPeriod - TimeSpan.FromHours(1));
        var recentSent = New("recent-sent@example.com");
        recentSent.MarkSent(now - TimeSpan.FromDays(1));
        var oldAbandoned = New("old-abandoned@example.com");
        oldAbandoned.Abandon("Permanent", now - OutboundEmailWorker.RetentionPeriod - TimeSpan.FromHours(1));
        var recentAbandoned = New("recent-abandoned@example.com");
        recentAbandoned.Abandon("Permanent", now - TimeSpan.FromDays(1));
        var oldPending = New("old-pending@example.com"); // jamais purgé tant qu'il n'est ni envoyé ni abandonné
        await _h.SeedAsync(oldSent, recentSent, oldAbandoned, recentAbandoned, oldPending);

        var purged = await _h.NewWorker().PurgeAsync(CancellationToken.None);

        Assert.Equal(2, purged);
        var remaining = (await _h.ReadAllAsync()).Select(r => r.Recipient).OrderBy(r => r).ToArray();
        Assert.Equal(new[] { "old-pending@example.com", "recent-abandoned@example.com", "recent-sent@example.com" }, remaining);
    }

    [Fact]
    public async Task Purge_keeps_everything_when_nothing_is_old_enough()
    {
        await _h.EnqueueAsync(Message);
        await _h.NewWorker().RunOnceAsync(CancellationToken.None);

        var purged = await _h.NewWorker().PurgeAsync(CancellationToken.None);

        Assert.Equal(0, purged);
        Assert.Single(await _h.ReadAllAsync());
    }

    private static OutboundEmail New(string recipient) =>
        new(recipient, "Sujet", "<p>Code 123456</p>", "Code 123456", OutboxHarness.T0);
}
