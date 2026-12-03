using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>Fabrique des canaux WhatsApp portés par Wuzapi : un canal = une instance, dont le nom dérive de l'identifiant du canal.</summary>
public sealed class WuzapiChannelFactory : IChannelFactory
{
    public ChannelKind Kind => ChannelKind.WhatsApp;

    public ChannelProvider Provider => ChannelProvider.Wuzapi;

    public Channel Create(Guid tenantId, string displayName)
    {
        var channel = new Channel(tenantId, Kind, Provider, displayName); // lève si le nom est vide
        channel.SetExternalId(WuzapiInstanceKeys.InstanceName(channel.Id));
        return channel;
    }
}
