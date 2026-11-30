using System.Security.Claims;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Ajoute dans le cookie de connexion le tenant de l'utilisateur et son nom complet. Les rôles (Owner) y figurent aussi :
/// la fabrique de base les ajoute dès qu'elle connaît le type de rôle.
/// </summary>
public sealed class TenantClaimsPrincipalFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<IdentityOptions> options,
    AppDbContext db) : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole<Guid>>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(TenantClaimTypes.TenantId, user.TenantId.ToString()));

        // Pas de claim vide : les comptes antérieurs à la refonte n'ont pas de nom complet.
        if (!string.IsNullOrWhiteSpace(user.FullName))
            identity.AddClaim(new Claim(AuthClaimTypes.FullName, user.FullName));

        var tenantName = await db.Tenants
            .Where(t => t.Id == user.TenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync();
        if (tenantName is not null)
            identity.AddClaim(new Claim(TenantClaimTypes.TenantName, tenantName));

        return identity;
    }
}
