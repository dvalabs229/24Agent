using System.Security.Claims;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Claims du cookie de connexion (A3.1) : tenant, nom complet et rôle.</summary>
public sealed class TenantClaimsPrincipalFactoryTests : IDisposable
{
    private readonly IdentityTestHost _host = new();

    public void Dispose() => _host.Dispose();

    private async Task<ClaimsPrincipal> CreatePrincipalAsync(string? fullName, bool owner)
    {
        var tenant = await _host.Db.SeedTenantAsync("Boutique Awa");

        using var scope = _host.Provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = "awa@example.com",
            Email = "awa@example.com",
            TenantId = tenant.Id,
            FullName = fullName
        };
        Assert.True((await manager.CreateAsync(user)).Succeeded);

        if (owner)
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(AuthRoles.Owner))).Succeeded);
            Assert.True((await manager.AddToRoleAsync(user, AuthRoles.Owner)).Succeeded);
        }

        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();
        Assert.IsType<TenantClaimsPrincipalFactory>(factory);
        var principal = await factory.CreateAsync(user);
        Assert.Equal(tenant.Id.ToString(), principal.FindFirst(TenantClaimTypes.TenantId)?.Value);
        return principal;
    }

    [Fact]
    public async Task The_full_name_is_added_as_a_claim()
    {
        var principal = await CreatePrincipalAsync("Awa Dossou", owner: false);

        Assert.Equal("Awa Dossou", principal.FindFirst(AuthClaimTypes.FullName)?.Value);
        Assert.Equal("Boutique Awa", principal.FindFirst(TenantClaimTypes.TenantName)?.Value);
        // L'adresse e-mail reste le nom de l'identité : le nom complet vient s'ajouter, pas la remplacer.
        Assert.Equal("awa@example.com", principal.Identity!.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task No_full_name_claim_is_added_when_the_user_has_none(string? fullName)
    {
        var principal = await CreatePrincipalAsync(fullName, owner: false);

        Assert.Null(principal.FindFirst(AuthClaimTypes.FullName));
    }

    [Fact]
    public async Task The_owner_role_is_carried_in_the_claims()
    {
        var principal = await CreatePrincipalAsync("Awa Dossou", owner: true);

        Assert.True(principal.IsInRole(AuthRoles.Owner));
    }

    [Fact]
    public async Task A_user_without_role_is_not_an_owner()
    {
        var principal = await CreatePrincipalAsync("Awa Dossou", owner: false);

        Assert.False(principal.IsInRole(AuthRoles.Owner));
    }
}
