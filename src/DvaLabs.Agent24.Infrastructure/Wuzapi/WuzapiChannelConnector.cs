using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>Le seul code qui sait envoyer un message via Wuzapi. Garde-fous : plafond par minute, délai de « frappe ».</summary>
public sealed class WuzapiChannelConnector(
    WuzapiClient client,
    WuzapiInstanceKeys keys,
    SendRateLimiter limiter,
    IOptions<WuzapiOptions> options,
    ILogger<WuzapiChannelConnector> logger) : IChannelConnector
{
    public ChannelType Type => ChannelType.WhatsAppUnofficial;

    public async Task<SendResult> SendTextAsync(OutboundChannelMessage message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message.Text))
            return new SendResult(false, null, "Message vide.");
        if (string.IsNullOrWhiteSpace(message.ChannelExternalId) || string.IsNullOrWhiteSpace(message.RecipientExternalId))
            return new SendResult(false, null, "Canal ou destinataire manquant.");

        if (!limiter.TryAcquire(message.ChannelExternalId))
        {
            logger.LogWarning("Plafond d'envois par minute atteint pour {Channel}.", message.ChannelExternalId);
            return new SendResult(false, null, "Plafond d'envois par minute atteint.");
        }

        try
        {
            var token = keys.TokenFor(message.ChannelExternalId);

            var delayMs = TypingDelayMs(message.Text.Length);
            if (delayMs > 0)
            {
                await client.SetPresenceAsync(token, message.RecipientExternalId, "composing", ct);
                await Task.Delay(delayMs, ct);
            }

            var id = await client.SendTextAsync(token, message.RecipientExternalId, message.Text, ct);
            return new SendResult(true, id, null);
        }
        catch (Exception ex) when (ex is WuzapiException or HttpRequestException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // Jamais le contenu du message dans les journaux.
            logger.LogError(ex, "Échec d'envoi via Wuzapi pour {Channel}.", message.ChannelExternalId);
            return new SendResult(false, null, ex.Message);
        }
    }

    private int TypingDelayMs(int textLength)
    {
        var o = options.Value;
        if (o.TypingDelayMaxMs <= 0) return 0;
        var delay = o.TypingDelayBaseMs + (long)o.TypingDelayPerCharMs * textLength;
        return (int)Math.Clamp(delay, 0, o.TypingDelayMaxMs);
    }
}
