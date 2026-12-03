using System.Text;
using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Jobs;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Inbox;

public enum ProcessOutcome
{
    /// <summary>Client, identité, conversation et message créés ; événement marqué traité.</summary>
    Processed,
    /// <summary>Déjà traité (ou disparu) : rien à faire.</summary>
    Skipped,
    /// <summary>Inexploitable : marqué traité avec la cause, pour ne pas être rejoué.</summary>
    Abandoned,
    /// <summary>Erreur : l'événement sera retenté (jusqu'à <see cref="ExternalEventProcessor.MaxAttempts"/>).</summary>
    Failed
}

/// <summary>
/// Traite un <see cref="ExternalEvent"/> de canal : le connecteur du canal normalise le webhook brut, puis le message devient
/// Client + Identité de canal + Conversation + Message, en une seule transaction. Appelé par la tâche ProcessExternalEvent
/// (un scope par tâche) : le tenant est fixé ici, jamais hérité d'un autre traitement.
/// Traitement provisoire : ConversationIngestService le remplacera en LA-5b.
/// </summary>
public sealed class ExternalEventProcessor(
    AppDbContext db,
    TenantContext tenantContext,
    IChannelConnectorRegistry connectors,
    IInboxNotifier notifier,
    TimeProvider clock,
    ILogger<ExternalEventProcessor> logger)
{
    // Aligné sur la file : l'événement est abandonné à la dernière tentative de la tâche.
    public const int MaxAttempts = JobWorker.MaxAttempts;
    public const string MediaPlaceholder = "📎 Pièce jointe";

    private const int MaxTextLength = 8000;
    private const int MaxNameLength = 200;

    public async Task<ProcessOutcome> ProcessAsync(Guid eventId, Guid tenantId, CancellationToken ct = default)
    {
        tenantContext.Set(tenantId);

        ProcessOutcome outcome;
        Guid? conversationId;
        try
        {
            (outcome, conversationId) = await ApplyAsync(eventId, tenantId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Type seul : le message d'une exception peut citer un contenu de client.
            logger.LogError("Échec de traitement de l'événement externe {EventId} ({Error}).", eventId, ex.GetType().Name);
            await RecordFailureAsync(eventId, ex, ct);
            return ProcessOutcome.Failed;
        }

        if (outcome == ProcessOutcome.Processed && conversationId is { } id)
            await notifier.PublishAsync(tenantId, new InboxEvent(id, InboxEventKind.MessageReceived));

        return outcome;
    }

    private async Task<(ProcessOutcome, Guid?)> ApplyAsync(Guid eventId, Guid tenantId, CancellationToken ct)
    {
        var evt = await db.ExternalEvents.FirstOrDefaultAsync(e => e.Id == eventId, ct);
        if (evt is null || evt.IsProcessed) return (ProcessOutcome.Skipped, null);

        var now = clock.GetUtcNow();

        if (evt.EventType != "Message")
        {
            evt.MarkProcessed(now);
            await db.SaveChangesAsync(ct);
            return (ProcessOutcome.Processed, null);
        }

        // Seuls les canaux sont traités ici ; les paiements auront leur propre gestionnaire (Lots F).
        if (evt.Source != ExternalEventSource.Channel)
            return (await AbandonAsync(evt, "Source non prise en charge.", now, ct), null);

        var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == evt.SourceId, ct);
        if (channel is null)
            return (await AbandonAsync(evt, "Canal introuvable.", now, ct), null);
        if (!connectors.TryResolve(channel.Kind, channel.Provider, out var connector))
            return (await AbandonAsync(evt, "Connecteur introuvable.", now, ct), null);

        // Le connecteur seul sait lire le webhook de son fournisseur.
        var normalization = connector.NormalizeInbound(Encoding.UTF8.GetBytes(evt.Payload), channel.ExternalId ?? string.Empty, evt.ReceivedAt);
        InboundChannelEvent? message;
        if (normalization is null)
        {
            // Événements enregistrés avant LA-4b : la charge utile est déjà un message normalisé (JSON).
            message = DeserializeNormalized(evt.Payload);
        }
        else if (normalization.Signal != InboundSignal.Message || normalization.Event is null)
        {
            // Écarté par le connecteur (message envoyé par nous, groupe, état de session…) : rien à créer.
            evt.MarkProcessed(now);
            await db.SaveChangesAsync(ct);
            return (ProcessOutcome.Processed, null);
        }
        else
        {
            message = normalization.Event;
        }

        // Un identifiant plus long que la colonne ne pourra jamais être enregistré : inutile de le rejouer.
        if (message is null || string.IsNullOrWhiteSpace(message.SenderExternalId)
            || message.SenderExternalId.Length > ChannelIdentity.ExternalIdMaxLength)
            return (await AbandonAsync(evt, "Contenu illisible.", now, ct), null);

        var name = Truncate(message.SenderDisplayName?.Trim(), MaxNameLength);
        if (string.IsNullOrEmpty(name)) name = null;

        var identity = await db.ChannelIdentities.FirstOrDefaultAsync(
            i => i.ChannelId == channel.Id && i.ExternalId == message.SenderExternalId, ct);
        Customer customer;
        if (identity is null)
        {
            // Première apparition : un client et son identité. Le numéro vient de l'identifiant quand le canal en fournit un.
            // Deux identités (deux canaux) donnent deux clients : le rapprochement par numéro sera une fusion explicite, plus tard.
            var phone = IdentityPhone.FromExternalId(channel.Kind, message.SenderExternalId);
            customer = new Customer(tenantId, name, phone, firstSeenAt: message.ReceivedAt);
            identity = new ChannelIdentity(tenantId, channel.Id, customer.Id, message.SenderExternalId, name);
            db.Customers.Add(customer);
            db.ChannelIdentities.Add(identity);
        }
        else
        {
            customer = await db.Customers.FirstAsync(c => c.Id == identity.CustomerId, ct);
            if (name is not null && identity.DisplayName != name)
            {
                // Le nom du client suit celui du canal tant que le responsable ne l'a pas modifié à la main.
                if (customer.DisplayName is null || customer.DisplayName == identity.DisplayName)
                    customer.Rename(name);
                identity.Rename(name);
            }
        }

        var conversation = await db.Conversations.FirstOrDefaultAsync(c => c.IdentityId == identity.Id, ct);
        if (conversation is null)
        {
            conversation = new Conversation(tenantId, channel.Id, identity.Id, customer.Id);
            db.Conversations.Add(conversation);
        }

        // Média sans légende : on garde un message vide (l'interface affiche une pastille), pas de téléchargement pour l'instant.
        var text = Truncate(message.Text, MaxTextLength) ?? string.Empty;
        // Le type vient du connecteur ; toute autre valeur (charge utile ancienne ou inconnue) reste un texte.
        // Les pièces jointes elles-mêmes seront créées par le pipeline d'ingestion (LA-5).
        var chatMessage = message.Kind is MessageKind.Image or MessageKind.Audio or MessageKind.Document or MessageKind.Sticker
            ? Message.InboundMedia(tenantId, conversation.Id, message.Kind, text, message.ExternalMessageId)
            : Message.InboundText(tenantId, conversation.Id, text, message.ExternalMessageId);
        chatMessage.StampAt(message.ReceivedAt);
        db.Messages.Add(chatMessage);

        conversation.RegisterInbound(text.Length > 0 ? text : MediaPlaceholder, message.ReceivedAt);
        evt.MarkProcessed(now);

        await db.SaveChangesAsync(ct); // tout ou rien
        return (ProcessOutcome.Processed, conversation.Id);
    }

    private async Task<ProcessOutcome> AbandonAsync(ExternalEvent evt, string reason, DateTimeOffset now, CancellationToken ct)
    {
        evt.RecordFailure(reason, now, maxAttempts: 1);
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Événement externe {EventId} abandonné : {Reason}", evt.Id, reason);
        return ProcessOutcome.Abandoned;
    }

    private async Task RecordFailureAsync(Guid eventId, Exception exception, CancellationToken ct)
    {
        try
        {
            db.ChangeTracker.Clear();
            var evt = await db.ExternalEvents.FirstOrDefaultAsync(e => e.Id == eventId, ct);
            if (evt is null) return;
            // Uniquement le type d'erreur : un message d'exception peut contenir des données de client.
            evt.RecordFailure(exception.GetType().Name, clock.GetUtcNow(), MaxAttempts);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Base injoignable : l'échec n'est pas compté, l'événement sera simplement retenté.
            logger.LogError("Impossible d'enregistrer l'échec de l'événement {EventId} ({Error}).", eventId, ex.GetType().Name);
        }
    }

    private static InboundChannelEvent? DeserializeNormalized(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<InboundChannelEvent>(payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
