using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Isolation par tenant des événements externes (ADR-006, ADR-009) et unicité (Source, SourceId, ExternalEventId).</summary>
public sealed class ExternalEventIsolationTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<ExternalEvent> AddAsync(Tenant tenant, string externalId,
        ExternalEventSource source = ExternalEventSource.Channel, Guid? sourceId = null)
    {
        // SourceId n'a pas de clé étrangère : il peut désigner un compte de paiement, pas seulement un canal.
        var evt = new ExternalEvent(tenant.Id, source, sourceId ?? Guid.NewGuid(), "Message", externalId, "{}", DateTimeOffset.UtcNow);
        await using var db = _db.CreateContext(tenant.Id);
        db.ExternalEvents.Add(evt);
        await db.SaveChangesAsync();
        return evt;
    }

    [Fact]
    public async Task A_tenant_only_sees_its_own_events()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        await AddAsync(a, "EVT-A");
        await AddAsync(b, "EVT-B");

        await using var readA = _db.CreateContext(a.Id);
        await using var readB = _db.CreateContext(b.Id);

        Assert.Equal(["EVT-A"], await readA.ExternalEvents.Select(e => e.ExternalEventId).ToListAsync());
        Assert.Equal(["EVT-B"], await readB.ExternalEvents.Select(e => e.ExternalEventId).ToListAsync());
    }

    [Fact]
    public async Task Without_a_tenant_no_event_is_visible()
    {
        var a = await _db.SeedTenantAsync("A");
        await AddAsync(a, "EVT-A");

        await using var noTenant = _db.CreateContext(null);

        Assert.Empty(await noTenant.ExternalEvents.ToListAsync());
    }

    [Fact]
    public async Task A_tenant_cannot_load_another_tenants_event_by_id()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        var evt = await AddAsync(a, "EVT-A");

        await using var readB = _db.CreateContext(b.Id);

        Assert.Null(await readB.ExternalEvents.FirstOrDefaultAsync(e => e.Id == evt.Id));
    }

    [Fact]
    public async Task Writing_an_event_for_another_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");

        await using var db = _db.CreateContext(a.Id);
        db.ExternalEvents.Add(new ExternalEvent(b.Id, ExternalEventSource.Channel, Guid.NewGuid(), "Message", "X", "{}", DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Writing_an_event_without_a_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");

        await using var db = _db.CreateContext(null);
        db.ExternalEvents.Add(new ExternalEvent(a.Id, ExternalEventSource.Channel, Guid.NewGuid(), "Message", "X", "{}", DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task An_event_is_unique_per_source_source_id_and_external_id()
    {
        var a = await _db.SeedTenantAsync("A");
        var sourceId = Guid.NewGuid();
        await AddAsync(a, "EVT-1", sourceId: sourceId);

        await using var db = _db.CreateContext(a.Id);
        db.ExternalEvents.Add(new ExternalEvent(a.Id, ExternalEventSource.Channel, sourceId, "Message", "EVT-1", "{}", DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_same_external_id_is_allowed_for_another_source_or_source_id()
    {
        var a = await _db.SeedTenantAsync("A");
        var sourceId = Guid.NewGuid();
        await AddAsync(a, "EVT-1", ExternalEventSource.Channel, sourceId);

        await AddAsync(a, "EVT-1", ExternalEventSource.Payment, sourceId);
        await AddAsync(a, "EVT-1", ExternalEventSource.Channel, Guid.NewGuid());

        await using var read = _db.CreateContext(a.Id);
        Assert.Equal(3, await read.ExternalEvents.CountAsync());
    }
}
