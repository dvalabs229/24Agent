using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Jobs;

/// <summary>Mise en file des tâches (ADR-020) dans la table BackgroundJobs, via le contexte du scope appelant.</summary>
public sealed class JobQueue(AppDbContext db, TimeProvider clock) : IJobQueue
{
    public async Task<bool> EnqueueAsync(string type, string payload, Guid? tenantId = null, DateTimeOffset? runAt = null,
        string? serializationKey = null, string? dedupKey = null, CancellationToken ct = default)
    {
        // Même horloge que le worker : une tâche sans échéance est échue immédiatement.
        var job = new BackgroundJob(type, payload, tenantId, runAt ?? clock.GetUtcNow(), serializationKey, dedupKey);

        // Chemin courant : on évite l'aller-retour d'une insertion vouée à l'échec.
        if (dedupKey is not null && await db.BackgroundJobs.AnyAsync(j => j.DedupKey == dedupKey, ct))
            return false;

        db.BackgroundJobs.Add(job);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) when (dedupKey is not null)
        {
            // Course : une autre requête a inséré la même clé entre le test et l'insertion (index unique).
            // On ne conclut à un doublon que si la clé existe vraiment ; toute autre erreur remonte.
            db.Entry(job).State = EntityState.Detached;
            if (await db.BackgroundJobs.AsNoTracking().AnyAsync(j => j.DedupKey == dedupKey, ct))
                return false;
            throw;
        }
    }
}
