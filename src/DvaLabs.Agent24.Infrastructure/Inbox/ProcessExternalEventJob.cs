using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Inbox;

/// <summary>
/// Tâche ProcessExternalEvent (ADR-020) : traite un <see cref="Domain.Entities.ExternalEvent"/> déjà enregistré.
/// Les formats de charge utile et de clés sont centralisés ici ; la migration LA-4b en reprend les chaînes en SQL.
/// </summary>
public static class ProcessExternalEventJob
{
    public const string Type = "ProcessExternalEvent";

    /// <summary>Uniquement l'identifiant : la charge utile de la tâche ne porte jamais de contenu de message.</summary>
    public static string Payload(Guid eventId) => JsonSerializer.Serialize(new { externalEventId = eventId });

    public static bool TryReadEventId(string payload, out Guid eventId)
    {
        eventId = Guid.Empty;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("externalEventId", out var value)
                && value.ValueKind == JsonValueKind.String
                && value.TryGetGuid(out eventId)
                && eventId != Guid.Empty;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Un seul traitement à la fois par canal : l'ordre des messages d'un même canal est conservé.</summary>
    public static string SerializationKey(ExternalEventSource source, Guid sourceId) =>
        $"{source.ToString().ToLowerInvariant()}:{sourceId:D}";

    /// <summary>Une seule tâche par événement, même si le webhook est livré plusieurs fois.</summary>
    public static string DedupKey(Guid eventId) => $"external-event:{eventId:D}";
}

/// <summary>Le traitement d'un événement a échoué : la tâche sera rejouée. La cause réelle est dans <c>ExternalEvent.LastError</c>.</summary>
public sealed class ExternalEventProcessingException() : Exception("Le traitement de l'événement externe a échoué.");

/// <summary>Gestionnaire de la tâche ProcessExternalEvent : délègue au traitement actuel (remplacé par l'ingestion en LA-5b).</summary>
public sealed class ProcessExternalEventJobHandler(
    ExternalEventProcessor processor,
    ILogger<ProcessExternalEventJobHandler> logger) : IJobHandler
{
    public string Type => ProcessExternalEventJob.Type;

    public async Task HandleAsync(JobContext context, CancellationToken ct)
    {
        if (context.TenantId is not { } tenantId || !ProcessExternalEventJob.TryReadEventId(context.Payload, out var eventId))
        {
            // Rejouer ne changerait rien : on classe la tâche sans la relancer (ni charge utile ni contenu dans le journal).
            logger.LogWarning("Tâche {JobId} ({Type}) ignorée : tenant ou identifiant d'événement invalide.", context.JobId, context.Type);
            return;
        }

        var outcome = await processor.ProcessAsync(eventId, tenantId, ct);
        // Échec enregistré sur l'événement par le traitement ; l'exception déclenche le nouvel essai (attente croissante, abandon).
        if (outcome == ProcessOutcome.Failed) throw new ExternalEventProcessingException();
    }
}
