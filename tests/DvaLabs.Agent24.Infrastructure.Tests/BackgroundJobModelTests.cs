using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// BackgroundJob est volontairement non tenant-scopée (le worker la lit avant de fixer le tenant) : ces tests figurent ce choix
/// (à la place du test d'isolation d'une table de tenant) et les index exigés par ADR-020.
/// </summary>
public sealed class BackgroundJobModelTests : IDisposable
{
    private readonly JobHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void A_new_job_is_pending_with_no_attempt()
    {
        var job = new BackgroundJob("t", "{}", null, JobHarness.T0, null, null);

        Assert.Equal(BackgroundJobStatus.Pending, job.Status);
        Assert.Equal(0, job.Attempts);
        Assert.Null(job.LockedUntil);
    }

    [Fact]
    public void The_run_date_is_stored_in_utc()
    {
        var job = new BackgroundJob("t", "{}", null, new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.FromHours(2)), null, null);

        Assert.Equal(TimeSpan.Zero, job.RunAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero), job.RunAt);
    }

    [Fact]
    public void A_job_is_not_a_tenant_entity()
    {
        Assert.False(typeof(TenantEntity).IsAssignableFrom(typeof(BackgroundJob)));
    }

    [Fact]
    public async Task Jobs_of_every_tenant_are_visible_without_a_tenant_context()
    {
        var a = await _h.Database.SeedTenantAsync("A");
        var b = await _h.Database.SeedTenantAsync("B");
        await _h.EnqueueAsync("t", tenantId: a.Id);
        await _h.EnqueueAsync("t", tenantId: b.Id);
        await _h.EnqueueAsync("t");

        await using var noTenant = _h.Database.CreateContext(null);
        await using var asA = _h.Database.CreateContext(a.Id);

        // Pas de filtre de requête : c'est ce qui permet au worker de lire la tâche avant de fixer le tenant.
        Assert.Equal(3, await noTenant.BackgroundJobs.CountAsync());
        Assert.Equal(3, await asA.BackgroundJobs.CountAsync());
    }

    [Fact]
    public async Task A_job_can_be_written_without_a_current_tenant()
    {
        var a = await _h.Database.SeedTenantAsync("A");

        await using var db = _h.Database.CreateContext(null);
        db.BackgroundJobs.Add(new BackgroundJob("t", "{}", a.Id, JobHarness.T0, null, null));

        Assert.Equal(1, await db.SaveChangesAsync());
    }

    [Fact]
    public void The_model_has_the_status_run_date_index_and_the_unique_dedup_index()
    {
        using var db = _h.Database.CreateContext(null);
        var entity = db.Model.FindEntityType(typeof(BackgroundJob))!;
        var indexes = entity.GetIndexes().ToList();

        var dedup = Assert.Single(indexes, i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "DedupKey" }));
        Assert.True(dedup.IsUnique);
        var due = Assert.Single(indexes, i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "Status", "RunAt" }));
        Assert.False(due.IsUnique);
    }
}
