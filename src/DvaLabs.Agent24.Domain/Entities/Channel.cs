using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>Un canal de messagerie connecté par un tenant (ex. un numéro WhatsApp).</summary>
public sealed class Channel : TenantEntity
{
    /// <summary>Le canal côté client (WhatsApp, Telegram…).</summary>
    public ChannelKind Kind { get; private set; }
    /// <summary>Le fournisseur technique (Wuzapi, API Cloud officielle…). Un même Kind peut avoir plusieurs fournisseurs.</summary>
    public ChannelProvider Provider { get; private set; }
    public string DisplayName { get; private set; }
    public ChannelStatus Status { get; private set; } = ChannelStatus.Disconnected;
    /// <summary>Identifiant côté fournisseur (ex. utilisateur Wuzapi). Jamais de secret ici.</summary>
    public string? ExternalId { get; private set; }
    public bool AgentEnabled { get; private set; }

    public Channel(Guid tenantId, ChannelKind kind, ChannelProvider provider, string displayName) : base(tenantId)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Le nom est obligatoire.", nameof(displayName));
        // Valeurs persistées en base : une valeur hors énumération (cast, 0) corromprait le routage des connecteurs.
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Type de canal inconnu.");
        if (!Enum.IsDefined(provider))
            throw new ArgumentOutOfRangeException(nameof(provider), provider, "Fournisseur de canal inconnu.");
        Kind = kind;
        Provider = provider;
        DisplayName = displayName.Trim();
    }

    public void SetExternalId(string externalId) => ExternalId = externalId;
    public void SetStatus(ChannelStatus status) => Status = status;
    public void EnableAgent() => AgentEnabled = true;
    public void DisableAgent() => AgentEnabled = false;
}
