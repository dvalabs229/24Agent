using System.Text;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

public enum WebhookOutcome { Accepted, Duplicate, Ignored, Unauthorized, NotFound, BadRequest }

/// <summary>
/// Traite un webhook Wuzapi : authentifie (HMAC), résout canal et tenant, enregistre l'événement de façon idempotente
/// puis met en file la tâche ProcessExternalEvent. L'enregistrement est rapide ; le traitement se fait plus tard, par la file.
/// </summary>
public sealed class WuzapiWebhookHandler(
    AppDbContext db,
    TenantContext tenantContext,
    IJobQueue jobQueue,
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
                    : await StoreMessageAsync(channel, parsed.Message, body, now, ct);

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
        InboundChannelEvent message, byte[] body, DateTimeOffset now, CancellationToken ct)
    {
        if (await ExistsAsync(channel.Id, message.ExternalMessageId, ct)) return WebhookOutcome.Duplicate;

        // Corps brut : le connecteur du canal le normalisera au traitement (la limite de taille est appliquée par l'endpoint).
        var external = new ExternalEvent(channel.TenantId, ExternalEventSource.Channel, channel.Id, "Message",
            message.ExternalMessageId, Encoding.UTF8.GetString(body), now);
        db.ExternalEvents.Add(external);
        try
        {
            // Même contexte que db : l'enregistrement de la tâche valide AUSSI l'événement, dans une seule transaction.
            // Pas de fenêtre où l'événement existerait sans tâche ; la clé de déduplication protège d'une double tâche.
            var enqueued = await jobQueue.EnqueueAsync(
                ProcessExternalEventJob.Type,
                ProcessExternalEventJob.Payload(external.Id),
                channel.TenantId,
                serializationKey: ProcessExternalEventJob.SerializationKey(ExternalEventSource.Channel, channel.Id),
                dedupKey: ProcessExternalEventJob.DedupKey(external.Id),
                ct: ct);
            // Impossible avec un identifiant tout neuf ; si cela arrivait, l'événement n'est pas enregistré : on laisse Wuzapi rejouer.
            if (!enqueued) throw new InvalidOperationException("La tâche de traitement n'a pas pu être mise en file.");
            return WebhookOutcome.Accepted;
        }
        catch (DbUpdateException)
        {
            // Course entre deux livraisons du même webhook : l'index unique a joué son rôle (rien n'a été enregistré).
            db.Entry(external).State = EntityState.Detached;
            if (await ExistsAsync(channel.Id, message.ExternalMessageId, ct)) return WebhookOutcome.Duplicate;
            throw;
        }
    }

    private Task<bool> ExistsAsync(Guid channelId, string externalEventId, CancellationToken ct) =>
        db.ExternalEvents.AnyAsync(e => e.Source == ExternalEventSource.Channel && e.SourceId == channelId
            && e.ExternalEventId == externalEventId, ct);

    private async Task UpdateStatusAsync(Guid channelId, ChannelStatus status, CancellationToken ct)
    {
        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == channelId, ct);
        if (channel is null || channel.Status == status) return;
        channel.SetStatus(status);
        await db.SaveChangesAsync(ct);
    }
}
