using System.Diagnostics.CodeAnalysis;
using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>Retrouve le connecteur d'un canal à partir de son type et de son fournisseur (ADR-017).</summary>
public interface IChannelConnectorRegistry
{
    /// <summary>Faux si aucun connecteur n'est enregistré pour ce couple.</summary>
    bool TryResolve(ChannelKind kind, ChannelProvider provider, [NotNullWhen(true)] out IChannelConnector? connector);

    /// <exception cref="NotSupportedException">Aucun connecteur n'est enregistré pour ce couple.</exception>
    IChannelConnector Resolve(ChannelKind kind, ChannelProvider provider);

    IReadOnlyCollection<IChannelConnector> All { get; }
}
