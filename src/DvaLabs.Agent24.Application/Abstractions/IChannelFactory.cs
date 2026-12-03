using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// Fabrique de canaux d'un fournisseur : construit l'entité avec ce qui est propre au fournisseur
/// (ex. l'identifiant d'instance Wuzapi). Ne persiste rien.
/// </summary>
public interface IChannelFactory
{
    ChannelKind Kind { get; }

    ChannelProvider Provider { get; }

    /// <exception cref="ArgumentException">Nom vide.</exception>
    Channel Create(Guid tenantId, string displayName);
}
