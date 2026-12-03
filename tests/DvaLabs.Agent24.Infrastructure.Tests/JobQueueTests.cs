using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Mise en file des tâches et déduplication (ADR-020).</summary>
public sealed class JobQueueTests : IDisposable
{
    private readonly JobHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Enqueue_stores_a_pending_job_with_all_its_fields()
    {
        var tenant = Guid.NewGuid();

        var added = await _h.EnqueueAsync("agent.reply", "{\"x\":1}", tenant, serializationKey: "conv-1", dedupKey: "msg-1");

        Assert.True(added);
        var job = await _h.ReadSingleAsync();
        Assert.Equal("agent.reply", job.Type);
        Assert.Equal("{\"x\":1}", job.Payload);
        Assert.Equal(tenant, job.TenantId);
        Assert.Equal(BackgroundJobStatus.Pending, job.Status);
        Assert.Equal(JobHarness.T0, job.RunAt); // sans échéance : tout de suite, d'après l'horloge injectée
        Assert.Equal(0, job.Attempts);
        Assert.Null(job.LockedUntil);
        Assert.Equal("conv-1", job.SerializationKey);
        Assert.Equal("msg-1", job.DedupKey);
        Assert.Null(job.LastError);
        Assert.Null(job.FinishedAt);
    }

    [Fact]
    public async Task Enqueue_without_tenant_or_payload_uses_defaults()
    {
        await _h.EnqueueAsync("maintenance.cleanup", "");

        var job = await _h.ReadSingleAsync();
        Assert.Null(job.TenantId);
        Assert.Equal("{}", job.Payload);
        Assert.Null(job.SerializationKey);
        Assert.Null(job.DedupKey);
    }

    [Fact]
    public async Task Enqueue_honours_the_requested_run_date()
    {
        var later = JobHarness.T0.AddHours(2);

        await _h.EnqueueAsync("notify", runAt: later);

        Assert.Equal(later, (await _h.ReadSingleAsync()).RunAt);
    }

    [Fact]
    public async Task A_duplicate_dedup_key_adds_nothing()
    {
        var first = await _h.EnqueueAsync("agent.reply", "{\"n\":1}", dedupKey: "msg-1");
        var second = await _h.EnqueueAsync("agent.reply", "{\"n\":2}", dedupKey: "msg-1");

        Assert.True(first);
        Assert.False(second);
        var job = await _h.ReadSingleAsync();
        Assert.Equal("{\"n\":1}", job.Payload); // la première mise en file est conservée
    }

    [Fact]
    public async Task Different_dedup_keys_and_missing_keys_never_collide()
    {
        Assert.True(await _h.EnqueueAsync("t", dedupKey: "a"));
        Assert.True(await _h.EnqueueAsync("t", dedupKey: "b"));
        Assert.True(await _h.EnqueueAsync("t"));
        Assert.True(await _h.EnqueueAsync("t"));

        Assert.Equal(4, (await _h.ReadAllAsync()).Count);
    }

    [Fact]
    public async Task The_database_itself_refuses_two_jobs_with_the_same_dedup_key()
    {
        // Filet contre la course « test puis insertion » : l'index unique doit rejeter le doublon.
        await using var db = _h.Database.CreateContext(null);
        db.BackgroundJobs.Add(new BackgroundJob("t", "{}", null, JobHarness.T0, null, "same"));
        db.BackgroundJobs.Add(new BackgroundJob("t", "{}", null, JobHarness.T0, null, "same"));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Enqueue_rejects_a_missing_type(string type)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _h.EnqueueAsync(type));
        Assert.Empty(await _h.ReadAllAsync());
    }

    [Fact]
    public async Task Enqueue_rejects_an_empty_tenant_id_and_oversized_values()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _h.EnqueueAsync("t", tenantId: Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => _h.EnqueueAsync(new string('x', BackgroundJob.TypeMaxLength + 1)));
        await Assert.ThrowsAsync<ArgumentException>(() => _h.EnqueueAsync("t", serializationKey: new string('x', BackgroundJob.KeyMaxLength + 1)));
        await Assert.ThrowsAsync<ArgumentException>(() => _h.EnqueueAsync("t", dedupKey: " "));
        Assert.Empty(await _h.ReadAllAsync());
    }
}
