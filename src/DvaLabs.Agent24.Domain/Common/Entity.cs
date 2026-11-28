namespace DvaLabs.Agent24.Domain.Common;

public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();
    public DateTimeOffset CreatedAt { get; protected set; } = DateTimeOffset.UtcNow;
}

/// <summary>Toute entité appartenant à un tenant (entreprise cliente). Isolation obligatoire.</summary>
public abstract class TenantEntity : Entity
{
    public Guid TenantId { get; protected set; }

    protected TenantEntity(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId est obligatoire.", nameof(tenantId));
        TenantId = tenantId;
    }
}
