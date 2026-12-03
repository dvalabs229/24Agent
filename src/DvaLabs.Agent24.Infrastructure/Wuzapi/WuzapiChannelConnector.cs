using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>Le seul code qui sait parler à Wuzapi côté messages. Garde-fous : plafond par minute, délai de « frappe ».</summary>
public sealed class WuzapiChannelConnector(
    WuzapiClient client,
    WuzapiInstanceKeys keys,
    SendRateLimiter limiter,
    IOptions<WuzapiOptions> options,
    ILogger<WuzapiChannelConnector> logger) : IChannelConnector
{
    public ChannelKind Kind => ChannelKind.WhatsApp;

    public ChannelProvider Provider => ChannelProvider.Wuzapi;

    // Valeurs honnêtes (ce qui est réellement implémenté) : médias entrants reconnus et référencés, « écrit… » via /chat/presence.
    // Pas d'envoi de média (hors périmètre LA-1), pas d'accusé de lecture, pas de modèles (API non officielle).
    public ChannelCapabilities Capabilities { get; } = new(
        InboundMedia: true,
        OutboundMedia: false,
        TypingIndicator: true,
        ReadReceipts: false,
        RequiresTemplateOutsideWindow: false);

    public InboundNormalization? NormalizeInbound(ReadOnlyMemory<byte> payload, string channelExternalId, DateTimeOffset receivedAt)
    {
        var parsed = WuzapiWebhookParser.Parse(payload.Span, channelExternalId, receivedAt);
        if (parsed is null) return null;

        var signal = parsed.Kind switch
        {
            WuzapiEventKind.Message => InboundSignal.Message,
            WuzapiEventKind.Connected or WuzapiEventKind.PairSuccess => InboundSignal.Connected,
            WuzapiEventKind.Disconnected => InboundSignal.Disconnected,
            WuzapiEventKind.LoggedOut => InboundSignal.LoggedOut,
            _ => InboundSignal.Other,
        };
        return new InboundNormalization(signal, parsed.Message, parsed.IgnoredReason);
    }

    public async Task<SendResult> SendAsync(OutboundContent content, CancellationToken ct = default)
    {
        // Avant toute autre vérification : un média n'est jamais « presque » envoyé (envoi de médias : hors périmètre).
        if (content.Media is not null)
            throw new NotSupportedException("Wuzapi : l'envoi de médias n'est pas pris en charge.");

        var text = content.Text;
        if (string.IsNullOrWhiteSpace(text))
            return new SendResult(false, null, "Message vide.");
        if (string.IsNullOrWhiteSpace(content.ChannelExternalId) || string.IsNullOrWhiteSpace(content.RecipientExternalId))
            return new SendResult(false, null, "Canal ou destinataire manquant.");

        if (!limiter.TryAcquire(content.ChannelExternalId))
        {
            logger.LogWarning("Plafond d'envois par minute atteint pour {Channel}.", content.ChannelExternalId);
            return new SendResult(false, null, "Plafond d'envois par minute atteint.");
        }

        try
        {
            var token = keys.TokenFor(content.ChannelExternalId);

            var delayMs = TypingDelayMs(text.Length);
            if (delayMs > 0)
            {
                await client.SetPresenceAsync(token, content.RecipientExternalId, "composing", ct);
                await Task.Delay(delayMs, ct);
            }

            var id = await client.SendTextAsync(token, content.RecipientExternalId, text, ct);
            return new SendResult(true, id, null);
        }
        catch (Exception ex) when (ex is WuzapiException or HttpRequestException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // Jamais le contenu du message dans les journaux.
            logger.LogError(ex, "Échec d'envoi via Wuzapi pour {Channel}.", content.ChannelExternalId);
            return new SendResult(false, null, ex.Message);
        }
    }

    public async Task SendTypingAsync(string channelExternalId, string recipientExternalId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(channelExternalId) || string.IsNullOrWhiteSpace(recipientExternalId)) return;

        try
        {
            await client.SetPresenceAsync(keys.TokenFor(channelExternalId), recipientExternalId, "composing", ct);
        }
        catch (Exception ex) when (ex is WuzapiException or HttpRequestException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // Au mieux : l'indicateur est un confort, son échec ne doit jamais empêcher la réponse.
            logger.LogWarning(ex, "Indicateur « écrit… » non envoyé via Wuzapi pour {Channel}.", channelExternalId);
        }
    }

    // Le téléchargement des médias arrive avec le pipeline des pièces jointes (LA-6) : jusque-là, la référence suffit.
    public Task<Stream> DownloadMediaAsync(string channelExternalId, AttachmentRef attachment, CancellationToken ct = default) =>
        Task.FromException<Stream>(new NotSupportedException("Wuzapi : le téléchargement des médias n'est pas encore pris en charge."));

    private int TypingDelayMs(int textLength)
    {
        var o = options.Value;
        if (o.TypingDelayMaxMs <= 0) return 0;
        var delay = o.TypingDelayBaseMs + (long)o.TypingDelayPerCharMs * textLength;
        return (int)Math.Clamp(delay, 0, o.TypingDelayMaxMs);
    }
}
