using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Channels;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class ChannelManagementServiceTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    /// <summary>Fabrique d'un autre fournisseur : prouve qu'un nouveau canal s'ajoute sans modifier le service.</summary>
    private sealed class TelegramFactory : IChannelFactory
    {
        public ChannelKind Kind => ChannelKind.Telegram;
        public ChannelProvider Provider => ChannelProvider.TelegramBot;
        public Channel Create(Guid tenantId, string displayName) => new(tenantId, Kind, Provider, displayName);
    }

    private (ChannelManagementService Service, AppDbContext Db) NewService(Guid? tenantId, params IChannelFactory[] factories)
    {
        var tenant = new TenantContext();
        if (tenantId is { } id) tenant.Set(id);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_db.Connection).Options;
        var db = new AppDbContext(options, tenant);
        IChannelFactory[] all = factories.Length == 0 ? new IChannelFactory[] { new WuzapiChannelFactory() } : factories;
        return (new ChannelManagementService(db, tenant, all), db);
    }

    [Fact]
    public async Task A_whatsapp_wuzapi_channel_is_created_for_the_current_tenant()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var (service, db) = NewService(tenant.Id);

        ChannelSummary summary;
        await using (db)
            summary = await service.CreateChannelAsync(ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "  Boutique  ");

        Assert.Equal("Boutique", summary.DisplayName);
        Assert.Equal(ChannelStatus.Disconnected, summary.Status);
        Assert.False(summary.AgentEnabled);

        await using var read = _db.CreateContext(tenant.Id);
        var stored = await read.Channels.SingleAsync();
        Assert.Equal(summary.Id, stored.Id);
        Assert.Equal(tenant.Id, stored.TenantId);
        Assert.Equal(ChannelKind.WhatsApp, stored.Kind);
        Assert.Equal(ChannelProvider.Wuzapi, stored.Provider);
        Assert.Equal(WuzapiInstanceKeys.InstanceName(stored.Id), stored.ExternalId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_name_is_refused_and_nothing_is_saved(string name)
    {
        var tenant = await _db.SeedTenantAsync("A");
        var (service, db) = NewService(tenant.Id);

        await using (db)
            await Assert.ThrowsAsync<ArgumentException>(() => service.CreateChannelAsync(ChannelKind.WhatsApp, ChannelProvider.Wuzapi, name));

        await using var read = _db.CreateContext(tenant.Id);
        Assert.Empty(await read.Channels.ToListAsync());
    }

    [Fact]
    public async Task A_too_long_name_is_refused()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var (service, db) = NewService(tenant.Id);

        await using (db)
            await Assert.ThrowsAsync<ArgumentException>(
                () => service.CreateChannelAsync(ChannelKind.WhatsApp, ChannelProvider.Wuzapi, new string('x', 201)));
    }

    [Theory]
    [InlineData(ChannelKind.Telegram, ChannelProvider.TelegramBot)]
    [InlineData(ChannelKind.WhatsApp, ChannelProvider.WhatsAppCloud)]
    [InlineData(ChannelKind.Email, ChannelProvider.Smtp)]
    public async Task A_pair_without_factory_is_refused_and_nothing_is_saved(ChannelKind kind, ChannelProvider provider)
    {
        var tenant = await _db.SeedTenantAsync("A");
        var (service, db) = NewService(tenant.Id);

        await using (db)
            await Assert.ThrowsAsync<NotSupportedException>(() => service.CreateChannelAsync(kind, provider, "Canal"));

        await using var read = _db.CreateContext(tenant.Id);
        Assert.Empty(await read.Channels.ToListAsync());
    }

    [Fact]
    public async Task Without_a_current_tenant_nothing_is_created()
    {
        var (service, db) = NewService(null);

        await using (db)
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CreateChannelAsync(ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal"));
    }

    [Fact]
    public async Task A_new_provider_is_added_by_registering_its_factory()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var (service, db) = NewService(tenant.Id, new WuzapiChannelFactory(), new TelegramFactory());

        await using (db)
            await service.CreateChannelAsync(ChannelKind.Telegram, ChannelProvider.TelegramBot, "Bot SAV");

        await using var read = _db.CreateContext(tenant.Id);
        var stored = await read.Channels.SingleAsync();
        Assert.Equal(ChannelKind.Telegram, stored.Kind);
        Assert.Equal(ChannelProvider.TelegramBot, stored.Provider);
    }

    [Fact]
    public async Task The_list_only_contains_the_channels_of_the_current_tenant()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        var (serviceA, dbA) = NewService(a.Id);
        var (serviceB, dbB) = NewService(b.Id);

        await using (dbA)
        await using (dbB)
        {
            await serviceA.CreateChannelAsync(ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal A");
            await serviceB.CreateChannelAsync(ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal B");

            var listA = await serviceA.ListAsync();

            Assert.Equal("Canal A", Assert.Single(listA).DisplayName);
        }
    }
}
