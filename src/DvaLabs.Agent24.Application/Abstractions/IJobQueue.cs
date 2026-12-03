namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>File de tâches durable unique (ADR-020). Garantie « au moins une fois » : les gestionnaires doivent être idempotents.</summary>
public interface IJobQueue
{
    /// <summary>
    /// Met une tâche en file. <paramref name="payload"/> est du JSON (« {} » si vide). Sans <paramref name="runAt"/>, la tâche
    /// est échue tout de suite. Deux tâches de même <paramref name="serializationKey"/> ne s'exécutent jamais en parallèle.
    /// Une <paramref name="dedupKey"/> déjà connue n'ajoute rien. Enregistre immédiatement (SaveChanges du contexte courant).
    /// </summary>
    /// <returns>true si la tâche a été ajoutée, false si c'était un doublon de <paramref name="dedupKey"/>.</returns>
    Task<bool> EnqueueAsync(string type, string payload, Guid? tenantId = null, DateTimeOffset? runAt = null,
        string? serializationKey = null, string? dedupKey = null, CancellationToken ct = default);
}
