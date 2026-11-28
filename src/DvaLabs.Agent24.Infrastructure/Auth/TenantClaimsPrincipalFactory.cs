using System.Security.Claims;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>Ajoute le tenant de l'utilisateur dans son cookie de connexion.</summary>
public sealed class TenantClaimsPrincipalFactory(
    UserManager<ApplicationUser> userManager,
    IOptions<IdentityOptions> options,
    AppDbContext db) : UserClaimsPrincipalFactory<ApplicationUser>(userManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(TenantClaimTypes.TenantId, user.TenantId.ToString()));

        var tenantName = await db.Tenants
            .Where(t => t.Id == user.TenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync();
        if (tenantName is not null)
            identity.AddClaim(new Claim(TenantClaimTypes.TenantName, tenantName));

        return identity;
    }
}
