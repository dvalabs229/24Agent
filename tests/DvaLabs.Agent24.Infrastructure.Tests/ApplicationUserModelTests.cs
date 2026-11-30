using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Modèle utilisateur enrichi et rôle Owner (A3.1).</summary>
public sealed class ApplicationUserModelTests : IDisposable
{
    private readonly IdentityTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private static ApplicationUser NewUser(Guid tenantId, string email = "awa@example.com") => new()
    {
        Id = Guid.CreateVersion7(),
        UserName = email,
        Email = email,
        TenantId = tenantId
    };

    // --- Modèle ---

    [Fact]
    public void The_profile_columns_have_their_limits_and_are_optional_except_creation_date()
    {
        using var db = _host.Db.CreateContext(null);
        var entity = db.Model.FindEntityType(typeof(ApplicationUser))!;

        var fullName = entity.FindProperty(nameof(ApplicationUser.FullName))!;
        Assert.Equal(200, fullName.GetMaxLength());
        Assert.True(fullName.IsNullable);

        var termsVersion = entity.FindProperty(nameof(ApplicationUser.TermsVersion))!;
        Assert.Equal(32, termsVersion.GetMaxLength());
        Assert.True(termsVersion.IsNullable);

        Assert.True(entity.FindProperty(nameof(ApplicationUser.TermsAcceptedAt))!.IsNullable);
        Assert.False(entity.FindProperty(nameof(ApplicationUser.CreatedAt))!.IsNullable);
    }

    [Fact]
    public void A_new_user_is_stamped_with_its_creation_date()
    {
        var before = DateTimeOffset.UtcNow;

        var user = new ApplicationUser();

        Assert.InRange(user.CreatedAt, before, DateTimeOffset.UtcNow);
        Assert.Null(user.FullName);
        Assert.Null(user.TermsAcceptedAt);
        Assert.Null(user.TermsVersion);
    }

    [Fact]
    public async Task The_profile_survives_a_round_trip_to_the_database()
    {
        var tenant = await _host.Db.SeedTenantAsync("Boutique Awa");
        var acceptedAt = new DateTimeOffset(2026, 11, 30, 10, 15, 0, TimeSpan.Zero);
        Guid userId;

        using (var scope = _host.Provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = NewUser(tenant.Id);
            user.FullName = "Awa Dossou";
            user.TermsAcceptedAt = acceptedAt;
            user.TermsVersion = "2026-11";
            var result = await manager.CreateAsync(user, "Str0ng!Passw0rd");
            Assert.True(result.Succeeded, string.Join(" | ", result.Errors.Select(e => e.Description)));
            userId = user.Id;
        }

        using var readScope = _host.Provider.CreateScope();
        var db = readScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Users.SingleAsync(u => u.Id == userId);
        Assert.Equal("Awa Dossou", stored.FullName);
        Assert.Equal(acceptedAt, stored.TermsAcceptedAt);
        Assert.Equal("2026-11", stored.TermsVersion);
        Assert.InRange(stored.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task A_user_without_profile_is_valid()
    {
        // Comptes antérieurs à la refonte : ni nom complet ni consentement.
        var tenant = await _host.Db.SeedTenantAsync("Boutique Awa");

        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await manager.CreateAsync(NewUser(tenant.Id), "Str0ng!Passw0rd");

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task A_new_account_is_not_confirmed_until_it_is_activated()
    {
        var tenant = await _host.Db.SeedTenantAsync("Boutique Awa");

        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = NewUser(tenant.Id);
        await manager.CreateAsync(user, "Str0ng!Passw0rd");

        // Seule la migration marque les comptes existants ; les nouveaux le seront par l'activation par code (A3.2).
        Assert.False((await manager.FindByIdAsync(user.Id.ToString()))!.EmailConfirmed);
    }

    // --- Rôle Owner ---

    [Fact]
    public void The_owner_role_name_normalizes_to_the_value_inserted_by_the_migration()
    {
        Assert.Equal("Owner", AuthRoles.Owner);
        // La migration insère NormalizedName = 'OWNER' en SQL : il doit être ce que calcule Identity.
        Assert.Equal("OWNER", new UpperInvariantLookupNormalizer().NormalizeName(AuthRoles.Owner));
    }

    [Fact]
    public async Task A_user_can_be_given_the_owner_role()
    {
        var tenant = await _host.Db.SeedTenantAsync("Boutique Awa");

        using var scope = _host.Provider.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(AuthRoles.Owner))).Succeeded);
        var user = NewUser(tenant.Id);
        Assert.True((await manager.CreateAsync(user, "Str0ng!Passw0rd")).Succeeded);

        var added = await manager.AddToRoleAsync(user, AuthRoles.Owner);

        Assert.True(added.Succeeded, string.Join(" | ", added.Errors.Select(e => e.Description)));
        Assert.True(await manager.IsInRoleAsync(user, AuthRoles.Owner));
    }

    [Fact]
    public async Task Creating_the_owner_role_twice_is_refused_in_french()
    {
        using var scope = _host.Provider.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        await roles.CreateAsync(new IdentityRole<Guid>(AuthRoles.Owner));

        var second = await roles.CreateAsync(new IdentityRole<Guid>(AuthRoles.Owner));

        Assert.False(second.Succeeded);
        Assert.Equal("Le rôle « Owner » existe déjà.", Assert.Single(second.Errors).Description);
    }
}
