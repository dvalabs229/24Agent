using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Application.Abstractions;

public sealed record ChannelSummary(Guid Id, string DisplayName, ChannelStatus Status, bool AgentEnabled);

/// <summary>Création et liste des canaux du tenant courant.</summary>
public interface IChannelManagementService
{
    Task<IReadOnlyList<ChannelSummary>> ListAsync(CancellationToken ct = default);

    /// <exception cref="ArgumentException">Nom vide ou trop long.</exception>
    /// <exception cref="NotSupportedException">Aucune fabrique n'existe pour ce couple type de canal / fournisseur.</exception>
    Task<ChannelSummary> CreateChannelAsync(ChannelKind kind, ChannelProvider provider, string displayName, CancellationToken ct = default);
}

/// <summary>État de la session côté fournisseur. <paramref name="QrCodeDataUri"/> n'est renseigné que pendant l'appairage.</summary>
public sealed record ChannelSessionState(ChannelStatus Status, string? QrCodeDataUri = null, string? Error = null);

/// <summary>Code de jumelage (8 caractères) à saisir sur le téléphone, ou l'erreur à afficher.</summary>
public sealed record PairingCodeResult(string? Code, string? Error = null);

/// <summary>Cycle de vie de la session d'un canal (appairage par QR code, statut, déconnexion).</summary>
public interface IChannelSessionService
{
    /// <summary>Prépare l'instance chez le fournisseur si besoin et lance la connexion (QR code si aucune session).</summary>
    Task<ChannelSessionState> StartAsync(Guid channelId, CancellationToken ct = default);

    /// <summary>Lit l'état réel chez le fournisseur et met à jour le statut du canal.</summary>
    Task<ChannelSessionState> GetStateAsync(Guid channelId, CancellationToken ct = default);

    /// <summary>
    /// Alternative au QR code : démarre la session si besoin puis demande un code de jumelage pour ce numéro
    /// (WhatsApp &gt; Appareils connectés &gt; Associer avec le numéro de téléphone). Ne lève pas d'exception : l'erreur est dans le résultat.
    /// </summary>
    Task<PairingCodeResult> RequestPairingCodeAsync(Guid channelId, string phoneNumber, CancellationToken ct = default);

    /// <summary>Coupe la connexion en gardant la session : une reconnexion ne demande pas de nouveau QR.</summary>
    Task<ChannelSessionState> DisconnectAsync(Guid channelId, CancellationToken ct = default);

    /// <summary>Délie le numéro : un nouveau QR sera nécessaire.</summary>
    Task<ChannelSessionState> LogoutAsync(Guid channelId, CancellationToken ct = default);
}
