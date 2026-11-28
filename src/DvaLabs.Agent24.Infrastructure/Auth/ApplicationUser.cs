using Microsoft.AspNetCore.Identity;

namespace DvaLabs.Agent24.Infrastructure.Auth;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public Guid TenantId { get; set; }
}
