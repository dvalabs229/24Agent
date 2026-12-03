using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class TenantIsolationTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task AddChannelAsync(Guid tenantId, string name)
    {
        await using var db = _db.CreateContext(tenantId);
        db.Channels.Add(new Channel(tenantId, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, name));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_tenant_only_sees_its_own_data()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        await AddChannelAsync(a.Id, "Canal A");
        await AddChannelAsync(b.Id, "Canal B");

        await using var readA = _db.CreateContext(a.Id);
        await using var readB = _db.CreateContext(b.Id);

        Assert.Equal(["Canal A"], await readA.Channels.Select(c => c.DisplayName).ToListAsync());
        Assert.Equal(["Canal B"], await readB.Channels.Select(c => c.DisplayName).ToListAsync());
    }

    [Fact]
    public async Task Without_a_tenant_nothing_is_visible()
    {
        var a = await _db.SeedTenantAsync("A");
        await AddChannelAsync(a.Id, "Canal A");

        await using var noTenant = _db.CreateContext(null);

        Assert.Empty(await noTenant.Channels.ToListAsync());
    }

    [Fact]
    public async Task Writing_data_for_another_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");

        await using var db = _db.CreateContext(a.Id);
        db.Channels.Add(new Channel(b.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Intrus"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Writing_tenant_data_without_a_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");

        await using var db = _db.CreateContext(null);
        db.Channels.Add(new Channel(a.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Orphelin"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
