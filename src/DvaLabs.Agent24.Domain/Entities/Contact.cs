using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>Client final de l'entreprise, identifié par son identifiant sur le canal.</summary>
public sealed class Contact : TenantEntity
{
    public Guid ChannelId { get; private set; }
    public string ExternalId { get; private set; }
    public string? DisplayName { get; private set; }

    public Contact(Guid tenantId, Guid channelId, string externalId, string? displayName = null) : base(tenantId)
    {
        if (string.IsNullOrWhiteSpace(externalId))
            throw new ArgumentException("L'identifiant externe est obligatoire.", nameof(externalId));
        ChannelId = channelId;
        ExternalId = externalId;
        DisplayName = displayName;
    }

    public void Rename(string? displayName) => DisplayName = displayName;
}
