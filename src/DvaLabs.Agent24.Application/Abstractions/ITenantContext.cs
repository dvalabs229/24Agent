namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>Tenant courant du traitement en cours (requête web, job du worker…). Null = aucun tenant.</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}

public static class TenantClaimTypes
{
    public const string TenantId = "tenant_id";
    public const string TenantName = "tenant_name";
}
