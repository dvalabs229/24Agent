using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class UnactivatedAccountPurgerTests : IDisposable
{
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    private readonly AuthTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static UnactivatedAccountPurger NewPurger(AuthTestHost host) =>
        new(host.Provider.GetRequiredService<IServiceScopeFactory>(),
            host.Provider.GetRequiredService<IOptions<AuthOptions>>(),
            host.Clock,
            NullLogger<UnactivatedAccountPurger>.Instance);

    private async Task<(int Tenants, int Users, int Codes, int Roles)> CountsAsync(AuthTestHost? host = null)
    {
        await using var db = (host ?? _host).Db.CreateContext(null);
        return (await db.Tenants.CountAsync(), await db.Users.CountAsync(), await db.AuthCodes.CountAsync(), await db.UserRoles.CountAsync());
    }

    [Fact]
    public async Task An_unactivated_account_older_than_the_threshold_is_purged_with_its_tenant_code_and_role()
    {
        await _host.RegisterAsync();
        _host.Clock.Advance(Week + TimeSpan.FromSeconds(1));

        var purged = await NewPurger(_host).PurgeAsync(CancellationToken.None);

        Assert.Equal(1, purged);
        Assert.Equal((0, 0, 0, 0), await CountsAsync());
    }

    [Fact]
    public async Task The_threshold_is_exclusive_an_account_exactly_seven_days_old_is_kept()
    {
        await _host.RegisterAsync();
        _host.Clock.Advance(Week);

        Assert.Equal(0, await NewPurger(_host).PurgeAsync(CancellationToken.None));
        Assert.Equal((1, 1, 1, 1), await CountsAsync());

        _host.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await NewPurger(_host).PurgeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_younger_unactivated_account_is_kept()
    {
        await _host.RegisterAsync();
        _host.Clock.Advance(TimeSpan.FromDays(6));

        Assert.Equal(0, await NewPurger(_host).PurgeAsync(CancellationToken.None));
        Assert.Equal((1, 1, 1, 1), await CountsAsync());
    }

    [Fact]
    public async Task An_activated_account_is_never_purged_whatever_its_age()
    {
        await _host.ActivateAsync();
        _host.Clock.Advance(TimeSpan.FromDays(400));

        Assert.Equal(0, await NewPurger(_host).PurgeAsync(CancellationToken.None));
        Assert.Equal(1, (await CountsAsync()).Users);
        Assert.Equal(1, (await CountsAsync()).Tenants);
    }

    [Fact]
    public async Task The_threshold_follows_the_configuration()
    {
        using var host = new AuthTestHost(retentionDays: 1);
        await host.RegisterAsync();

        host.Clock.Advance(TimeSpan.FromHours(23));
        Assert.Equal(0, await NewPurger(host).PurgeAsync(CancellationToken.None));

        host.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(1, await NewPurger(host).PurgeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Purging_one_tenant_leaves_another_tenant_and_its_data_untouched()
    {
        await _host.RegisterAsync("a@example.com", "Boutique A");          // jamais activée
        await _host.ActivateAsync("b@example.com", "Boutique B");          // activée, avec des données
        var userB = await _host.UserAsync("b@example.com");
        await using (var dbB = _host.Db.CreateContext(userB.TenantId))
        {
            dbB.CatalogItems.Add(new CatalogItem(userB.TenantId, "Savon", CatalogItemKind.Product, 500m, "XOF", null, null, null));
            await dbB.SaveChangesAsync();
        }
        _host.Clock.Advance(Week + TimeSpan.FromDays(1));

        var purged = await NewPurger(_host).PurgeAsync(CancellationToken.None);

        Assert.Equal(1, purged);
        await using var db = _host.Db.CreateContext(userB.TenantId);
        Assert.Equal("Boutique B", (await db.Tenants.SingleAsync()).Name);
        Assert.Equal("b@example.com", (await db.Users.SingleAsync()).Email);
        Assert.Equal(1, await db.CatalogItems.CountAsync());
        Assert.Equal(1, await db.AuthCodes.CountAsync()); // le code consommé de B reste
    }

    [Fact]
    public async Task The_tenant_is_kept_when_another_user_still_belongs_to_it()
    {
        await _host.RegisterAsync("a@example.com", "Boutique A");
        var userA = await _host.UserAsync("a@example.com");
        await using (var db = _host.Db.CreateContext(null))
        {
            db.Users.Add(new ApplicationUser
            {
                Id = Guid.CreateVersion7(), UserName = "collegue@example.com", Email = "collegue@example.com",
                TenantId = userA.TenantId, EmailConfirmed = true, CreatedAt = AuthTestHost.T0,
            });
            await db.SaveChangesAsync();
        }
        _host.Clock.Advance(Week + TimeSpan.FromDays(1));

        var purged = await NewPurger(_host).PurgeAsync(CancellationToken.None);

        Assert.Equal(1, purged);
        await using var check = _host.Db.CreateContext(null);
        Assert.Equal(1, await check.Tenants.CountAsync());
        Assert.Equal("collegue@example.com", (await check.Users.SingleAsync()).Email);
    }

    [Fact]
    public async Task The_purge_frees_the_address_for_a_new_registration()
    {
        await _host.RegisterAsync();
        _host.Clock.Advance(Week + TimeSpan.FromDays(1));
        await NewPurger(_host).PurgeAsync(CancellationToken.None);

        var again = await _host.RegisterAsync();

        Assert.True(again.Succeeded, string.Join(" | ", again.Errors));
    }

    [Fact]
    public async Task A_purged_account_can_no_longer_be_activated()
    {
        var code = await _host.RegisterAndGetCodeAsync();
        _host.Clock.Advance(Week + TimeSpan.FromDays(1));
        await NewPurger(_host).PurgeAsync(CancellationToken.None);

        var result = await _host.VerifyAsync("awa@example.com", code);

        Assert.Equal(VerifyStatus.NoPendingAccount, result.Status);
    }

    [Fact]
    public async Task One_account_that_cannot_be_purged_does_not_stop_the_others_and_stays_whole()
    {
        await _host.RegisterAsync("bloque@example.com", "Bloquée");
        await _host.RegisterAsync("libre@example.com", "Libre");
        // Simule un refus de la base (clé étrangère en Restrict en production) sans dépendre de l'application des clés étrangères par SQLite.
        await using (var db = _host.Db.CreateContext(null))
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER bloque_tenant BEFORE DELETE ON \"Tenants\" WHEN OLD.\"Name\" = 'Bloquée' " +
                "BEGIN SELECT RAISE(ABORT, 'suppression refusée'); END;");
        }
        _host.Clock.Advance(Week + TimeSpan.FromDays(1));

        var purged = await NewPurger(_host).PurgeAsync(CancellationToken.None);

        Assert.Equal(1, purged);
        // Le compte bloqué est intact (transaction annulée) : utilisateur, code, rôle et entreprise.
        Assert.Equal((1, 1, 1, 1), await CountsAsync());
        await using var check = _host.Db.CreateContext(null);
        Assert.Equal("bloque@example.com", (await check.Users.SingleAsync()).Email);
        Assert.Equal("Bloquée", (await check.Tenants.SingleAsync()).Name);
    }

    [Fact]
    public async Task Nothing_to_purge_returns_zero()
    {
        Assert.Equal(0, await NewPurger(_host).PurgeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Emails_already_queued_are_left_alone()
    {
        await _host.RegisterAsync();
        _host.Clock.Advance(Week + TimeSpan.FromDays(1));

        await NewPurger(_host).PurgeAsync(CancellationToken.None);

        Assert.Equal(1, await _host.EmailCountAsync());
    }

    [Fact]
    public async Task The_service_starts_and_stops_cleanly_before_its_first_pass()
    {
        var purger = NewPurger(_host);

        await purger.StartAsync(CancellationToken.None);
        await purger.StopAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromHours(24), UnactivatedAccountPurger.Interval);
    }
}
