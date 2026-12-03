using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

public enum WebhookOutcome { Accepted, Duplicate, Ignored, Unauthorized, NotFound, BadRequest }

/// <summary>
/// Traite un webhook Wuzapi : authentifie (HMAC), résout canal et tenant, enregistre l'événement de façon idempotente.
/// L'enregistrement en base est rapide ; l'agent traitera l'événement plus tard (outbox), pas dans cette requête.
/// </summary>
public sealed class WuzapiWebhookHandler(
    AppDbContext db,
    TenantContext tenantContext,
    WuzapiInstanceKeys keys,
    TimeProvider clock,
    ILogger<WuzapiWebhookHandler> logger)
{
    public async Task<WebhookOutcome> HandleAsync(Guid channelId, byte[] body, string? signature, CancellationToken ct)
    {
        // 1. Authentification AVANT tout accès base : la clé se dérive du seul identifiant de canal.
        var instanceName = WuzapiInstanceKeys.InstanceName(channelId);
        var key = keys.HmacKeyFor(instanceName);
        if (!WuzapiSignature.IsValid(key, body, signature))
        {
            logger.LogWarning("Webhook Wuzapi rejeté (signature invalide) pour le canal {ChannelId}.", channelId);
            return WebhookOutcome.Unauthorized;
        }

        // 2. Le webhook n'a pas d'utilisateur connecté : on retrouve le canal SANS filtre de tenant
        //    (lecture seule, canal authentifié par signature), puis on fixe le tenant pour la suite.
        var channel = await db.Channels.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == channelId, ct);
        if (channel is null || channel.Kind != ChannelKind.WhatsApp || channel.Provider != ChannelProvider.Wuzapi) return WebhookOutcome.NotFound;
        tenantContext.Set(channel.TenantId);

        var now = clock.GetUtcNow();
        var parsed = WuzapiWebhookParser.Parse(body, instanceName, now);
        if (parsed is null) return WebhookOutcome.BadRequest;

        switch (parsed.Kind)
        {
            case WuzapiEventKind.Message:
                return parsed.Message is null
                    ? WebhookOutcome.Ignored
                    : await StoreMessageAsync(channel, parsed.Message, now, ct);

            case WuzapiEventKind.Connected:
            case WuzapiEventKind.PairSuccess:
                await UpdateStatusAsync(channel.Id, ChannelStatus.Connected, ct);
                return WebhookOutcome.Accepted;

            case WuzapiEventKind.Disconnected:
            case WuzapiEventKind.LoggedOut:
                await UpdateStatusAsync(channel.Id, ChannelStatus.Disconnected, ct);
                return WebhookOutcome.Accepted;

            default:
                return WebhookOutcome.Ignored;
        }
    }

    private async Task<WebhookOutcome> StoreMessageAsync(Channel channel,
        InboundChannelEvent message, DateTimeOffset now, CancellationToken ct)
    {
        if (await ExistsAsync(channel.Id, message.ExternalMessageId, ct)) return WebhookOutcome.Duplicate;

        var inbound = new InboundEvent(channel.TenantId, channel.Id, "Message", message.ExternalMessageId,
            JsonSerializer.Serialize(message), now);
        db.InboundEvents.Add(inbound);
        try
        {
            await db.SaveChangesAsync(ct);
            return WebhookOutcome.Accepted;
        }
        catch (DbUpdateException)
        {
            // Course entre deux livraisons du même webhook : l'index unique a joué son rôle.
            db.Entry(inbound).State = EntityState.Detached;
            if (await ExistsAsync(channel.Id, message.ExternalMessageId, ct)) return WebhookOutcome.Duplicate;
            throw;
        }
    }

    private Task<bool> ExistsAsync(Guid channelId, string externalMessageId, CancellationToken ct) =>
        db.InboundEvents.AnyAsync(e => e.ChannelId == channelId && e.ExternalMessageId == externalMessageId, ct);

    private async Task UpdateStatusAsync(Guid channelId, ChannelStatus status, CancellationToken ct)
    {
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == channelId, ct);
        if (channel is null || channel.Status == status) return;
        channel.SetStatus(status);
        await db.SaveChangesAsync(ct);
    }
}
