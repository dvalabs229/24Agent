using System.Diagnostics.CodeAnalysis;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Infrastructure.Channels;

/// <summary>
/// Résolution des connecteurs par (type de canal, fournisseur). Ajouter un fournisseur = enregistrer un connecteur dans
/// l'injection de dépendances, sans toucher au cœur (ADR-017).
/// </summary>
public sealed class ChannelConnectorRegistry : IChannelConnectorRegistry
{
    private readonly Dictionary<(ChannelKind, ChannelProvider), IChannelConnector> _connectors = new();

    public ChannelConnectorRegistry(IEnumerable<IChannelConnector> connectors)
    {
        foreach (var connector in connectors)
        {
            // Deux connecteurs pour le même couple rendraient le routage ambigu : on échoue au démarrage plutôt qu'à l'envoi.
            if (!_connectors.TryAdd((connector.Kind, connector.Provider), connector))
                throw new InvalidOperationException(
                    $"Deux connecteurs sont enregistrés pour {connector.Kind}/{connector.Provider}.");
        }
    }

    public IReadOnlyCollection<IChannelConnector> All => _connectors.Values;

    public bool TryResolve(ChannelKind kind, ChannelProvider provider, [NotNullWhen(true)] out IChannelConnector? connector)
    {
        return _connectors.TryGetValue((kind, provider), out connector);
    }

    public IChannelConnector Resolve(ChannelKind kind, ChannelProvider provider) =>
        _connectors.TryGetValue((kind, provider), out var connector)
            ? connector
            : throw new NotSupportedException($"Aucun connecteur pour {kind}/{provider}.");
}
