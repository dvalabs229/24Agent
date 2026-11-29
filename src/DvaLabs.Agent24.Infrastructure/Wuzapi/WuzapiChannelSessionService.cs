using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>Appairage par QR code et statut d'un canal WhatsApp via Wuzapi. Statut réel = celui de Wuzapi (lu à la demande).</summary>
public sealed class WuzapiChannelSessionService(
    AppDbContext db,
    WuzapiClient client,
    WuzapiInstanceKeys keys,
    IOptions<WuzapiOptions> options,
    ILogger<WuzapiChannelSessionService> logger) : IChannelSessionService
{
    /// <summary>Événements demandés à Wuzapi : on ne s'abonne qu'à l'utile (pas de présence, de reçus, d'historique…).</summary>
    public static readonly IReadOnlyList<string> SubscribedEvents =
        ["Message", "Connected", "Disconnected", "LoggedOut", "PairSuccess"];

    public async Task<ChannelSessionState> StartAsync(Guid channelId, CancellationToken ct = default)
    {
        var channel = await LoadAsync(channelId, ct);
        if (channel is null) return NotFound();

        var name = channel.ExternalId ?? WuzapiInstanceKeys.InstanceName(channel.Id);
        if (channel.ExternalId is null)
        {
            channel.SetExternalId(name);
            await db.SaveChangesAsync(ct);
        }

        try
        {
            var token = keys.TokenFor(name);
            var hmacKey = keys.HmacKeyFor(name);
            var webhookUrl = BuildWebhookUrl(channel.Id);

            var existing = await client.GetSessionStatusAsync(token, ct);
            if (existing is null)
            {
                await client.CreateUserAsync(name, token, webhookUrl, string.Join(',', SubscribedEvents), hmacKey, ct);
            }
            else
            {
                // Instance déjà là : on resynchronise l'URL du webhook et la clé (changement d'adresse, de secret…).
                await client.SetWebhookAsync(token, webhookUrl, SubscribedEvents, ct);
                await client.SetHmacKeyAsync(token, hmacKey, ct);
            }

            await client.ConnectAsync(token, SubscribedEvents, ct);
        }
        catch (Exception ex) when (IsProviderFailure(ex, ct))
        {
            logger.LogWarning(ex, "Démarrage de la session impossible pour le canal {ChannelId}.", channelId);
            return new ChannelSessionState(channel.Status, null, FriendlyError(ex));
        }

        return await GetStateAsync(channelId, ct);
    }

    public async Task<ChannelSessionState> GetStateAsync(Guid channelId, CancellationToken ct = default)
    {
        var channel = await LoadAsync(channelId, ct);
        if (channel is null) return NotFound();

        var token = keys.TokenFor(channel.ExternalId ?? WuzapiInstanceKeys.InstanceName(channel.Id));
        try
        {
            var status = await client.GetSessionStatusAsync(token, ct);
            var newStatus = MapStatus(status);

            string? qr = null;
            if (newStatus == ChannelStatus.Pairing)
                qr = await client.GetQrCodeAsync(token, ct);

            if (channel.Status != newStatus)
            {
                channel.SetStatus(newStatus);
                await db.SaveChangesAsync(ct);
            }
            return new ChannelSessionState(newStatus, qr);
        }
        catch (Exception ex) when (IsProviderFailure(ex, ct))
        {
            logger.LogWarning(ex, "Lecture du statut impossible pour le canal {ChannelId}.", channelId);
            return new ChannelSessionState(channel.Status, null, FriendlyError(ex));
        }
    }

    private const int PairingAttempts = 3;

    public async Task<PairingCodeResult> RequestPairingCodeAsync(Guid channelId, string phoneNumber, CancellationToken ct = default)
    {
        if (!PairingPhoneNumber.TryNormalize(phoneNumber, out var phone))
            return new PairingCodeResult(null, "Numéro invalide : saisissez-le avec l'indicatif du pays, en chiffres (ex. 22961000000).");

        var channel = await LoadAsync(channelId, ct);
        if (channel is null) return new PairingCodeResult(null, "Canal introuvable.");

        // Le code n'existe qu'une fois la session démarrée (et pas encore appairée).
        var started = await StartAsync(channelId, ct);
        if (started.Error is not null) return new PairingCodeResult(null, started.Error);
        if (started.Status == ChannelStatus.Connected) return new PairingCodeResult(null, "Ce canal est déjà connecté.");

        var token = keys.TokenFor(channel.ExternalId ?? WuzapiInstanceKeys.InstanceName(channel.Id));
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return new PairingCodeResult(await client.PairPhoneAsync(token, phone, ct));
                }
                catch (WuzapiException) when (attempt < PairingAttempts)
                {
                    // Connexion pas encore prête : courte pause puis nouvel essai.
                    await Task.Delay(options.Value.PairingRetryDelayMs, ct);
                }
            }
        }
        catch (Exception ex) when (IsProviderFailure(ex, ct))
        {
            // Jamais le numéro dans les journaux.
            logger.LogWarning(ex, "Code de jumelage impossible pour le canal {ChannelId}.", channelId);
            return new PairingCodeResult(null, FriendlyError(ex));
        }
    }

    public Task<ChannelSessionState> DisconnectAsync(Guid channelId, CancellationToken ct = default) =>
        StopAsync(channelId, (token, c) => client.DisconnectAsync(token, c), ct);

    public Task<ChannelSessionState> LogoutAsync(Guid channelId, CancellationToken ct = default) =>
        StopAsync(channelId, (token, c) => client.LogoutAsync(token, c), ct);

    private async Task<ChannelSessionState> StopAsync(Guid channelId, Func<string, CancellationToken, Task> action, CancellationToken ct)
    {
        var channel = await LoadAsync(channelId, ct);
        if (channel is null) return NotFound();

        string? error = null;
        try
        {
            await action(keys.TokenFor(channel.ExternalId ?? WuzapiInstanceKeys.InstanceName(channel.Id)), ct);
        }
        catch (Exception ex) when (IsProviderFailure(ex, ct))
        {
            error = FriendlyError(ex);
        }

        // Quoi qu'il arrive, on affiche l'état réel ; l'erreur n'est montrée que si la session n'est pas arrêtée.
        var state = await GetStateAsync(channelId, ct);
        return state.Status == ChannelStatus.Disconnected ? state : state with { Error = state.Error ?? error };
    }

    internal static ChannelStatus MapStatus(WuzapiSessionStatus? status) => status switch
    {
        null => ChannelStatus.Disconnected,
        { LoggedIn: true } => ChannelStatus.Connected,
        { Connected: true } => ChannelStatus.Pairing,
        _ => ChannelStatus.Disconnected,
    };

    private string BuildWebhookUrl(Guid channelId)
    {
        var baseUrl = options.Value.WebhookBaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new InvalidOperationException("Wuzapi:WebhookBaseUrl est manquant (adresse de l'application vue depuis Wuzapi).");
        return $"{baseUrl.TrimEnd('/')}/webhooks/wuzapi/{channelId}";
    }

    /// <summary>Charge le canal en forçant la relecture : dans un circuit Blazor, le DbContext vit longtemps et son cache serait périmé.</summary>
    private async Task<Channel?> LoadAsync(Guid channelId, CancellationToken ct)
    {
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == channelId, ct);
        if (channel is not null) await db.Entry(channel).ReloadAsync(ct);
        return channel;
    }

    private static bool IsProviderFailure(Exception ex, CancellationToken ct) =>
        ex is WuzapiException or HttpRequestException or InvalidOperationException
        || (ex is TaskCanceledException && !ct.IsCancellationRequested); // délai HTTP dépassé

    private static string FriendlyError(Exception ex) => ex switch
    {
        HttpRequestException or TaskCanceledException => "Wuzapi est injoignable.",
        _ => ex.Message,
    };

    private static ChannelSessionState NotFound() => new(ChannelStatus.Disconnected, null, "Canal introuvable.");
}
