using DvaLabs.Agent24.Application.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tenancy;

/// <summary>
/// Tenant courant, une instance par scope (requête HTTP, job du worker).
/// Le middleware web le renseigne depuis le claim de l'utilisateur ; le worker doit l'appeler explicitement.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }

    public void Set(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId est obligatoire.", nameof(tenantId));
        TenantId = tenantId;
    }

    public void Clear() => TenantId = null;
}
