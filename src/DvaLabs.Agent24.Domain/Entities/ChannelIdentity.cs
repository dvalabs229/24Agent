using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// L'identité d'un client vue d'un canal (ADR-018) : par exemple son numéro WhatsApp. Unique par (canal, identifiant externe) ;
/// un <see cref="Customer"/> peut en avoir plusieurs (une par canal).
/// </summary>
public sealed class ChannelIdentity : TenantEntity
{
    public const int ExternalIdMaxLength = 200;
    public const int DisplayNameMaxLength = 200;

    public Guid ChannelId { get; private set; }
    public Guid CustomerId { get; private set; }
    /// <summary>Identifiant du client côté canal, conservé tel que reçu (c'est la clé de rapprochement des messages entrants).</summary>
    public string ExternalId { get; private set; }
    /// <summary>Nom affiché par le canal (ex. nom de profil WhatsApp). Peut changer d'un message à l'autre.</summary>
    public string? DisplayName { get; private set; }

    public ChannelIdentity(Guid tenantId, Guid channelId, Guid customerId, string externalId, string? displayName = null) : base(tenantId)
    {
        if (channelId == Guid.Empty)
            throw new ArgumentException("Le canal est obligatoire.", nameof(channelId));
        if (customerId == Guid.Empty)
            throw new ArgumentException("Le client est obligatoire.", nameof(customerId));
        if (string.IsNullOrWhiteSpace(externalId))
            throw new ArgumentException("L'identifiant externe est obligatoire.", nameof(externalId));
        if (externalId.Length > ExternalIdMaxLength)
            throw new ArgumentException($"L'identifiant externe : {ExternalIdMaxLength} caractères au maximum.", nameof(externalId));

        ChannelId = channelId;
        CustomerId = customerId;
        ExternalId = externalId;
        DisplayName = TextRules.CleanOptional(displayName, DisplayNameMaxLength, "Le nom affiché");
    }

    public void Rename(string? displayName) =>
        DisplayName = TextRules.CleanOptional(displayName, DisplayNameMaxLength, "Le nom affiché");
}
