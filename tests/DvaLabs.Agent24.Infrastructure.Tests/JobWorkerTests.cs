using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Exécution, reprises, abandon, sérialisation, tenant et verrous du JobWorker (SQLite ; la concurrence réelle est testée sur PostgreSQL).</summary>
public sealed class JobWorkerTests : IDisposable
{
    private const string Type = "test.work";
    private static readonly TimeSpan Plenty = TimeSpan.FromHours(1);

    private readonly List<JobHarness> _harnesses = [];

    public void Dispose()
    {
        foreach (var h in _harnesses) h.Dispose();
    }

    private JobHarness Harness(params IJobHandler[] handlers)
    {
        var h = new JobHarness(handlers);
        _harnesses.Add(h);
        return h;
    }

    private static InvalidOperationException Secret() => new("secret-value 0612345678");

    // ---- Exécution ----

    [Fact]
    public async Task A_due_job_is_run_and_marked_succeeded()
    {
        var tenant = Guid.NewGuid();
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type, "{\"a\":1}", tenant, serializationKey: "conv-1");

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(1, 0, 0, 0), result);
        var call = Assert.Single(handler.Calls);
        Assert.Equal("{\"a\":1}", call.Payload);
        Assert.Equal(Type, call.Type);
        Assert.Equal(tenant, call.TenantId);
        Assert.Equal(1, call.Attempt);
        Assert.Equal("conv-1", call.SerializationKey);

        var job = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Succeeded, job.Status);
        Assert.Equal(1, job.Attempts);
        Assert.Equal(JobHarness.T0, job.FinishedAt);
        Assert.Null(job.LockedUntil);
        Assert.Null(job.LastError);
        Assert.Equal("{}", job.Payload); // la charge utile peut contenir des messages : vidée après succès
    }

    [Fact]
    public async Task A_succeeded_job_is_never_run_twice()
    {
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type);
        var worker = h.NewWorker();

        await worker.RunOnceAsync(CancellationToken.None);
        h.Clock.Advance(Plenty);
        var second = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, second.Total);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task A_future_job_waits_for_its_date()
    {
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type, runAt: JobHarness.T0.AddMinutes(1));
        var worker = h.NewWorker();

        Assert.Equal(0, (await worker.RunOnceAsync(CancellationToken.None)).Total);
        Assert.Empty(handler.Calls);

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, (await worker.RunOnceAsync(CancellationToken.None)).Succeeded);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task A_job_without_a_matching_handler_fails_with_a_clear_error_type()
    {
        var h = Harness(new ScriptedJobHandler(Type));
        await h.EnqueueAsync("test.unknown");

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(0, 1, 0, 0), result);
        var job = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Failed, job.Status);
        Assert.Equal("HandlerNotFound", job.LastError);
    }

    [Fact]
    public async Task Two_handlers_for_the_same_type_are_refused_rather_than_guessed()
    {
        var a = new ScriptedJobHandler(Type);
        var b = new ScriptedJobHandler(Type);
        var h = Harness(a, b);
        await h.EnqueueAsync(Type);

        await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Empty(a.Calls);
        Assert.Empty(b.Calls);
        Assert.Equal("HandlerAmbiguous", (await h.ReadSingleAsync()).LastError);
    }

    // ---- Nouvel essai et abandon ----

    [Fact]
    public async Task A_failing_job_is_retried_later_and_keeps_only_the_exception_type()
    {
        var calls = 0;
        var handler = new ScriptedJobHandler(Type, (_, _) => ++calls == 1 ? throw Secret() : Task.CompletedTask);
        var h = Harness(handler);
        await h.EnqueueAsync(Type, "{\"text\":\"bonjour\"}");
        var worker = h.NewWorker();

        var first = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(0, 1, 0, 0), first);
        var failed = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Failed, failed.Status);
        Assert.Equal(1, failed.Attempts);
        Assert.Equal(JobHarness.T0 + JobWorker.RetryDelay(1), failed.RunAt);
        Assert.Null(failed.LockedUntil);
        Assert.Equal("InvalidOperationException", failed.LastError);
        Assert.DoesNotContain("secret", failed.LastError, StringComparison.OrdinalIgnoreCase);

        // Pas de nouvel essai avant l'échéance.
        Assert.Equal(0, (await worker.RunOnceAsync(CancellationToken.None)).Total);
        Assert.Equal(1, calls);

        h.Clock.Advance(JobWorker.RetryDelay(1));
        var second = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(1, 0, 0, 0), second);
        var done = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Succeeded, done.Status);
        Assert.Equal(2, done.Attempts);
        Assert.Equal(2, handler.Calls[1].Attempt);
    }

    [Fact]
    public void The_wait_between_attempts_grows_and_stays_bounded()
    {
        var delays = Enumerable.Range(1, JobWorker.MaxAttempts - 1).Select(JobWorker.RetryDelay).ToList();

        Assert.Equal(delays.OrderBy(d => d), delays);
        Assert.Equal(delays.Count, delays.Distinct().Count());
        Assert.Equal(delays[^1], JobWorker.RetryDelay(JobWorker.MaxAttempts + 3));
        Assert.Equal(delays[0], JobWorker.RetryDelay(0));
    }

    [Fact]
    public async Task A_job_is_abandoned_after_five_attempts()
    {
        var handler = new ScriptedJobHandler(Type, (_, _) => throw Secret());
        var h = Harness(handler);
        await h.EnqueueAsync(Type, "{\"text\":\"bonjour\"}");
        var worker = h.NewWorker();

        JobBatchResult last = new(0, 0, 0, 0);
        for (var attempt = 1; attempt <= JobWorker.MaxAttempts; attempt++)
        {
            last = await worker.RunOnceAsync(CancellationToken.None);
            if (attempt < JobWorker.MaxAttempts)
            {
                Assert.Equal(new JobBatchResult(0, 1, 0, 0), last);
                h.Clock.Advance(Plenty);
            }
        }

        Assert.Equal(new JobBatchResult(0, 0, 1, 0), last);
        var job = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Abandoned, job.Status);
        Assert.Equal(JobWorker.MaxAttempts, job.Attempts);
        Assert.Equal(h.Clock.GetUtcNow(), job.FinishedAt);
        Assert.Equal("InvalidOperationException", job.LastError);
        Assert.Equal(JobWorker.MaxAttempts, handler.Calls.Count);

        // Abandonnée : plus jamais reprise.
        h.Clock.Advance(Plenty);
        Assert.Equal(0, (await worker.RunOnceAsync(CancellationToken.None)).Total);
        Assert.Equal(JobWorker.MaxAttempts, handler.Calls.Count);
    }

    // ---- Sérialisation ----

    [Fact]
    public async Task Jobs_sharing_a_serialization_key_are_never_taken_in_the_same_batch()
    {
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type, "{\"n\":\"a1\"}", runAt: JobHarness.T0, serializationKey: "conv-1");
        await h.EnqueueAsync(Type, "{\"n\":\"a2\"}", runAt: JobHarness.T0.AddSeconds(1), serializationKey: "conv-1");
        await h.EnqueueAsync(Type, "{\"n\":\"b1\"}", runAt: JobHarness.T0.AddSeconds(2), serializationKey: "conv-2");
        await h.EnqueueAsync(Type, "{\"n\":\"c\"}", runAt: JobHarness.T0.AddSeconds(3));
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var worker = h.NewWorker();

        var first = await worker.RunOnceAsync(CancellationToken.None);

        // Une seule tâche par clé et par lot (la plus ancienne), les autres clés ne sont pas gênées.
        Assert.Equal(3, first.Succeeded);
        Assert.Equal(["a1", "b1", "c"], handler.Calls.Select(c => c.Payload).Select(Name).ToArray());

        var second = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, second.Succeeded);
        Assert.Equal("a2", Name(handler.Calls[^1].Payload));
    }

    private static string Name(string payload) => payload.Split('"')[3];

    [Fact]
    public async Task A_live_running_job_blocks_the_other_jobs_of_its_key()
    {
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type, "{\"n\":\"running\"}", runAt: JobHarness.T0.AddSeconds(-10), serializationKey: "conv-1");
        await h.EnqueueAsync(Type, "{\"n\":\"waiting\"}", serializationKey: "conv-1");
        await h.EnqueueAsync(Type, "{\"n\":\"other\"}", serializationKey: "conv-2");
        var running = (await h.ReadAllAsync()).Single(j => j.Payload.Contains("running"));
        await h.SetStateAsync(running.Id, BackgroundJobStatus.Running, lockedUntil: JobHarness.T0.AddMinutes(5), attempts: 1);

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal("other", Name(Assert.Single(handler.Calls).Payload));
    }

    [Fact]
    public async Task Two_workers_never_run_two_jobs_of_the_same_key_at_the_same_time()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var handler = new ScriptedJobHandler(Type, async (_, _) =>
        {
            if (Interlocked.Increment(ref count) != 1) return;
            started.SetResult();
            await release.Task;
        });
        var h = Harness(handler);
        await h.EnqueueAsync(Type, runAt: JobHarness.T0, serializationKey: "conv-1");
        await h.EnqueueAsync(Type, runAt: JobHarness.T0.AddSeconds(1), serializationKey: "conv-1");
        h.Clock.Advance(TimeSpan.FromMinutes(1));

        var firstRun = h.NewWorker().RunOnceAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Premier traitement en cours : un second worker ne doit pas prendre la tâche suivante de la même clé.
        var concurrent = await h.NewWorker().RunOnceAsync(CancellationToken.None);
        Assert.Equal(0, concurrent.Total);

        release.SetResult();
        Assert.Equal(1, (await firstRun.WaitAsync(TimeSpan.FromSeconds(10))).Succeeded);
        Assert.Equal(1, (await h.NewWorker().RunOnceAsync(CancellationToken.None)).Succeeded);
        Assert.Equal(2, handler.Calls.Count);
    }

    // ---- Tenant ----

    [Fact]
    public async Task The_tenant_is_fixed_in_the_scope_of_each_job()
    {
        var log = new ProbeLog();
        var h = new JobHarness(configure: services =>
        {
            services.AddSingleton(log);
            services.AddScoped<IJobHandler, TenantProbeHandler>();
        });
        _harnesses.Add(h);
        var a = await h.Database.SeedTenantAsync("A");
        var b = await h.Database.SeedTenantAsync("B");
        await using (var db = h.Database.CreateContext(a.Id))
        {
            db.Customers.Add(new Customer(a.Id, "Awa"));
            await db.SaveChangesAsync();
        }
        await h.EnqueueAsync(TenantProbeHandler.JobType, tenantId: a.Id, runAt: JobHarness.T0.AddSeconds(1));
        await h.EnqueueAsync(TenantProbeHandler.JobType, tenantId: b.Id, runAt: JobHarness.T0.AddSeconds(2));
        await h.EnqueueAsync(TenantProbeHandler.JobType, runAt: JobHarness.T0.AddSeconds(3));
        h.Clock.Advance(TimeSpan.FromMinutes(1));

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(3, result.Succeeded);
        // Tenant A voit son client ; B n'en voit aucun ; sans tenant, le filtre ne laisse rien passer (et rien ne fuit d'une tâche à l'autre).
        Assert.Equal(
            [new TenantProbe(a.Id, a.Id, 1), new TenantProbe(b.Id, b.Id, 0), new TenantProbe(null, null, 0)],
            log.Items.ToArray());
    }

    // ---- Verrou à durée limitée ----

    [Fact]
    public async Task A_running_job_with_a_live_lock_is_left_alone()
    {
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type);
        var job = await h.ReadSingleAsync();
        await h.SetStateAsync(job.Id, BackgroundJobStatus.Running, lockedUntil: JobHarness.T0 + JobWorker.LockDuration, attempts: 1);

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, result.Total);
        Assert.Empty(handler.Calls);
    }

    [Fact]
    public async Task A_job_whose_lock_expired_after_a_crash_is_taken_over()
    {
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type);
        var job = await h.ReadSingleAsync();
        await h.SetStateAsync(job.Id, BackgroundJobStatus.Running, lockedUntil: JobHarness.T0.AddMinutes(5), attempts: 1);
        var worker = h.NewWorker();

        Assert.Equal(0, (await worker.RunOnceAsync(CancellationToken.None)).Total); // verrou encore valide

        h.Clock.Advance(TimeSpan.FromMinutes(6));
        var result = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(2, Assert.Single(handler.Calls).Attempt); // l'essai interrompu compte
        var done = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Succeeded, done.Status);
        Assert.Equal(2, done.Attempts);
    }

    [Fact]
    public async Task A_crashing_job_with_no_attempt_left_is_abandoned_without_running()
    {
        var handler = new ScriptedJobHandler(Type);
        var h = Harness(handler);
        await h.EnqueueAsync(Type);
        var job = await h.ReadSingleAsync();
        await h.SetStateAsync(job.Id, BackgroundJobStatus.Running, lockedUntil: JobHarness.T0.AddMinutes(-1), attempts: JobWorker.MaxAttempts);

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(0, 0, 1, 0), result);
        Assert.Empty(handler.Calls);
        var abandoned = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Abandoned, abandoned.Status);
        Assert.Equal("LockExpired", abandoned.LastError);
    }

    [Fact]
    public async Task A_shutdown_during_a_job_puts_it_back_without_counting_an_attempt()
    {
        using var stopping = new CancellationTokenSource();
        var handler = new ScriptedJobHandler(Type, (_, ct) =>
        {
            stopping.Cancel(); // l'application s'arrête pendant le traitement
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        var h = Harness(handler);
        await h.EnqueueAsync(Type);

        var result = await h.NewWorker().RunOnceAsync(stopping.Token);

        Assert.Equal(new JobBatchResult(0, 0, 0, 1), result);
        var job = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Pending, job.Status);
        Assert.Equal(0, job.Attempts);
        Assert.Null(job.LockedUntil);
        Assert.Null(job.LastError);
    }

    // ---- Purge ----

    [Fact]
    public async Task Purge_removes_only_old_finished_jobs()
    {
        var h = Harness();
        string[] names = ["oldDone", "recentDone", "oldAbandoned", "oldPending", "oldFailed"];
        for (var i = 0; i < names.Length; i++)
            await h.EnqueueAsync(Type, $"{{\"n\":\"{names[i]}\"}}", runAt: JobHarness.T0.AddSeconds(i));
        var all = await h.ReadAllAsync();
        Guid Id(string n) => all.Single(j => j.Payload.Contains(n)).Id;
        var old = JobHarness.T0 - JobWorker.RetentionPeriod - TimeSpan.FromDays(1);
        await h.SetStateAsync(Id("oldDone"), BackgroundJobStatus.Succeeded, finishedAt: old);
        await h.SetStateAsync(Id("recentDone"), BackgroundJobStatus.Succeeded, finishedAt: JobHarness.T0.AddDays(-1));
        await h.SetStateAsync(Id("oldAbandoned"), BackgroundJobStatus.Abandoned, finishedAt: old);
        await h.SetStateAsync(Id("oldFailed"), BackgroundJobStatus.Failed, attempts: 2);

        var purged = await h.NewWorker().PurgeAsync(CancellationToken.None);

        Assert.Equal(2, purged);
        var left = (await h.ReadAllAsync()).Select(j => Name(j.Payload)).OrderBy(n => n).ToArray();
        Assert.Equal(["oldFailed", "oldPending", "recentDone"], left);
    }
}
