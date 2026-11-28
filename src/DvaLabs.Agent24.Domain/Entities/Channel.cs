using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>Un canal de messagerie connecté par un tenant (ex. un numéro WhatsApp).</summary>
public sealed class Channel : TenantEntity
{
    public ChannelType Type { get; private set; }
    public string DisplayName { get; private set; }
    public ChannelStatus Status { get; private set; } = ChannelStatus.Disconnected;
    /// <summary>Identifiant côté fournisseur (ex. utilisateur Wuzapi). Jamais de secret ici.</summary>
    public string? ExternalId { get; private set; }
    public bool AgentEnabled { get; private set; }

    public Channel(Guid tenantId, ChannelType type, string displayName) : base(tenantId)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Le nom est obligatoire.", nameof(displayName));
        Type = type;
        DisplayName = displayName.Trim();
    }

    public void SetExternalId(string externalId) => ExternalId = externalId;
    public void SetStatus(ChannelStatus status) => Status = status;
    public void EnableAgent() => AgentEnabled = true;
    public void DisableAgent() => AgentEnabled = false;
}
