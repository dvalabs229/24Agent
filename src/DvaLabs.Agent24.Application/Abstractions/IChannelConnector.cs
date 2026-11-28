using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>Message entrant normalisé, indépendant du fournisseur (Wuzapi, API Cloud officielle…).</summary>
public sealed record InboundChannelMessage(
    string ChannelExternalId,
    string SenderExternalId,
    string? SenderDisplayName,
    string ExternalMessageId,
    string Text,
    DateTimeOffset ReceivedAt);

public sealed record OutboundChannelMessage(
    string ChannelExternalId,
    string RecipientExternalId,
    string Text);

public sealed record SendResult(bool Success, string? ExternalMessageId, string? Error);

/// <summary>Un connecteur par fournisseur de canal. Le reste du système ne connaît que cette interface.</summary>
public interface IChannelConnector
{
    ChannelType Type { get; }

    Task<SendResult> SendTextAsync(OutboundChannelMessage message, CancellationToken ct = default);
}
