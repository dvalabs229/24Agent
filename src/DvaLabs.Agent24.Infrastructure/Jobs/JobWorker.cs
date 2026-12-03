using System.Data.Common;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Jobs;

/// <summary>
/// Réglages du worker. Valeurs par défaut en production ; les tests SQLite imposent MaxConcurrency = 1, car une connexion
/// SQLite partagée n'accepte pas des commandes simultanées. <paramref name="BatchSize"/> = tâches prises d'un coup.
/// </summary>
public sealed record JobWorkerOptions(int BatchSize = JobWorker.DefaultBatchSize, int MaxConcurrency = JobWorker.DefaultBatchSize);

/// <summary>Bilan d'un passage du worker.</summary>
/// <param name="Released">Tâches rendues à la file parce que l'application s'arrête (aucun échec compté).</param>
public sealed record JobBatchResult(int Succeeded, int Retried, int Abandoned, int Released)
{
    public int Total => Succeeded + Retried + Abandoned + Released;
}

/// <summary>
/// Worker unique de la file de tâches (ADR-020). Prend les tâches échues, les exécute chacune dans un scope dédié
/// avec le tenant fixé, puis enregistre le résultat.
/// <list type="bullet">
/// <item>Prise : PostgreSQL = un UPDATE ... RETURNING sur une sélection FOR UPDATE SKIP LOCKED ; autres bases (SQLite des tests) =
/// sélection puis mise à jour conditionnelle ligne par ligne (équivalent portable, sans garantie multi-processus).</item>
/// <item>Verrou à durée limitée : une tâche « Running » dont le verrou a expiré (process mort) est reprise. La durée de traitement
/// d'un gestionnaire est bornée juste en dessous du verrou pour qu'une tâche vivante ne soit jamais reprise.</item>
/// <item>Sérialisation : jamais deux tâches de même SerializationKey en cours (ni dans un lot, ni entre instances).</item>
/// <item>Échec : attente croissante puis abandon à la 5e tentative. LastError = type d'exception ; ni message ni charge utile
/// dans la base ou les journaux (ils peuvent contenir des messages clients).</item>
/// </list>
/// Garantie « au moins une fois » : un crash après le traitement mais avant l'enregistrement rejoue la tâche.
/// </summary>
public sealed class JobWorker(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<JobWorker> logger,
    JobWorkerOptions? options = null) : BackgroundService
{
    public const int MaxAttempts = 5;
    /// <summary>Taille de lot et parallélisme par défaut (égaux : une tâche prise n'attend pas son tour en gardant son verrou).</summary>
    public const int DefaultBatchSize = 4;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(10);
    /// <summary>Temps maximal d'un gestionnaire ; inférieur au verrou pour éviter une exécution en double.</summary>
    public static readonly TimeSpan HandlerTimeout = TimeSpan.FromMinutes(9);
    /// <summary>Durée de conservation d'une tâche réussie ou abandonnée (diagnostic) avant purge.</summary>
    public static readonly TimeSpan RetentionPeriod = TimeSpan.FromDays(7);

    // Verrou consultatif PostgreSQL (xact) qui sérialise les PRISES entre instances : sans lui, deux instances pourraient
    // prendre en même temps deux tâches de même clé (lignes différentes, donc SKIP LOCKED ne les départage pas).
    private const long ClaimAdvisoryLockId = 7_240_401;
    /// <summary>On examine plus de candidates que le lot : certaines partagent une clé de sérialisation et sont écartées.</summary>
    private const int ScanFactor = 5;
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ErrorDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);

    // Attente avant la tentative suivante, selon le nombre de tentatives déjà faites.
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(15),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
    ];

    private enum Outcome { Skipped, Succeeded, Retried, Abandoned, Released }

    private readonly int _batchSize = Math.Max(1, options?.BatchSize ?? DefaultBatchSize);
    private readonly int _maxConcurrency = Math.Max(1, options?.MaxConcurrency ?? DefaultBatchSize);
    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;

    /// <summary>Attente avant la tentative suivante après <paramref name="attemptsMade"/> tentative(s) (au moins 1).</summary>
    public static TimeSpan RetryDelay(int attemptsMade) =>
        RetryDelays[Math.Clamp(attemptsMade, 1, RetryDelays.Length) - 1];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = IdleDelay;
            try
            {
                await PurgeIfDueAsync(stoppingToken);
                var result = await RunOnceAsync(stoppingToken);
                if (result.Total >= _batchSize) continue; // lot plein : il y en a peut-être d'autres
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Type seul : le message d'une exception de base peut citer des valeurs.
                logger.LogError("La boucle de la file de tâches a échoué ({Error}).", ex.GetType().Name);
                delay = ErrorDelay;
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Prend un lot de tâches échues et l'exécute. Public pour les tests.</summary>
    public async Task<JobBatchResult> RunOnceAsync(CancellationToken ct)
    {
        List<ClaimedJob> claimed;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            claimed = await ClaimAsync(db, clock.GetUtcNow(), _batchSize, ct);
        }
        if (claimed.Count == 0) return new JobBatchResult(0, 0, 0, 0);

        using var gate = new SemaphoreSlim(_maxConcurrency);
        var outcomes = await Task.WhenAll(claimed.Select(async c =>
        {
            try
            {
                await gate.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                // Arrêt pendant l'attente de son tour : la tâche est déjà verrouillée, on la rend tout de suite.
                await ReleaseAsync(c.Id, c.Attempt, "?");
                return Outcome.Released;
            }
            try
            {
                return await ProcessAsync(c, ct);
            }
            finally
            {
                gate.Release();
            }
        }));
        return new JobBatchResult(
            outcomes.Count(o => o == Outcome.Succeeded),
            outcomes.Count(o => o == Outcome.Retried),
            outcomes.Count(o => o == Outcome.Abandoned),
            outcomes.Count(o => o == Outcome.Released));
    }

    /// <summary>Supprime les tâches réussies ou abandonnées depuis plus de <see cref="RetentionPeriod"/>. Renvoie le nombre supprimé.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cutoff = clock.GetUtcNow() - RetentionPeriod;
        return await db.BackgroundJobs
            .Where(j => (j.Status == BackgroundJobStatus.Succeeded || j.Status == BackgroundJobStatus.Abandoned)
                        && j.FinishedAt != null && j.FinishedAt < cutoff)
            .ExecuteDeleteAsync(ct);
    }

    private async Task PurgeIfDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now - _lastPurge < PurgeInterval) return;
        _lastPurge = now; // en cas d'échec, nouvel essai dans une heure : la purge ne doit pas gêner les tâches

        try
        {
            var purged = await PurgeAsync(ct);
            if (purged > 0) logger.LogInformation("{Count} ancienne(s) tâche(s) purgée(s).", purged);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("La purge des anciennes tâches a échoué ({Error}).", ex.GetType().Name);
        }
    }

    // ---- Prise ----

    /// <summary>Tâche prise : <paramref name="Attempt"/> est le numéro d'essai ATTRIBUÉ à la prise (garde-fou des mises à jour suivantes).</summary>
    private sealed record ClaimedJob(Guid Id, int Attempt);

    private async Task<List<ClaimedJob>> ClaimAsync(AppDbContext db, DateTimeOffset now, int batch, CancellationToken ct)
    {
        var lockedUntil = now + LockDuration;
        var ids = db.Database.IsNpgsql()
            ? await ClaimPostgresAsync(db, now, lockedUntil, batch, ct)
            : await ClaimPortableAsync(db, now, lockedUntil, batch, ct);
        if (ids.Count == 0) return [];

        // Relecture du numéro d'essai attribué (incrémenté par la prise).
        var attempts = await db.BackgroundJobs.AsNoTracking()
            .Where(j => ids.Contains(j.Id))
            .Select(j => new { j.Id, j.Attempts })
            .ToDictionaryAsync(j => j.Id, j => j.Attempts, ct);
        // On garde l'ordre de prise (les plus anciennes d'abord).
        return ids.Where(attempts.ContainsKey).Select(id => new ClaimedJob(id, attempts[id])).ToList();
    }

    // Une tâche est prenable si elle est en attente (Pending/Failed) et échue, OU « Running » avec un verrou expiré.
    // Une clé de sérialisation avec une tâche vivante (Running, verrou valide) bloque les autres tâches de cette clé ;
    // dans un lot, seule la plus ancienne de chaque clé est prise.
    private static readonly string PostgresClaimSql = $"""
        UPDATE "BackgroundJobs" AS j
        SET "Status" = {(int)BackgroundJobStatus.Running}, "LockedUntil" = @lockedUntil, "Attempts" = j."Attempts" + 1
        WHERE j."Id" IN (
            SELECT c."Id" FROM (
                SELECT d."Id", d."RunAt", d."SerializationKey",
                       ROW_NUMBER() OVER (PARTITION BY d."SerializationKey" ORDER BY d."RunAt", d."Id") AS rn
                FROM (
                    SELECT b."Id", b."RunAt", b."SerializationKey"
                    FROM "BackgroundJobs" AS b
                    WHERE ((b."Status" IN ({(int)BackgroundJobStatus.Pending}, {(int)BackgroundJobStatus.Failed}) AND b."RunAt" <= @now)
                           OR (b."Status" = {(int)BackgroundJobStatus.Running} AND b."LockedUntil" <= @now))
                      AND (b."SerializationKey" IS NULL OR NOT EXISTS (
                            SELECT 1 FROM "BackgroundJobs" AS r
                            WHERE r."SerializationKey" = b."SerializationKey"
                              AND r."Status" = {(int)BackgroundJobStatus.Running} AND r."LockedUntil" > @now))
                    ORDER BY b."RunAt", b."Id"
                    LIMIT @scan
                    FOR UPDATE OF b SKIP LOCKED
                ) AS d
            ) AS c
            WHERE c."SerializationKey" IS NULL OR c.rn = 1
            ORDER BY c."RunAt", c."Id"
            LIMIT @batch
        )
        RETURNING j."Id"
        """;

    private static async Task<List<Guid>> ClaimPostgresAsync(AppDbContext db, DateTimeOffset now, DateTimeOffset lockedUntil, int batch, CancellationToken ct)
    {
        // ADO.NET direct : EF encapsulerait un UPDATE ... RETURNING dans une sous-requête, ce que PostgreSQL refuse.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var connection = db.Database.GetDbConnection();
        var transaction = tx.GetDbTransaction();

        await using (var lockCmd = connection.CreateCommand())
        {
            lockCmd.Transaction = transaction;
            lockCmd.CommandText = $"SELECT pg_advisory_xact_lock({ClaimAdvisoryLockId})";
            await lockCmd.ExecuteNonQueryAsync(ct);
        }

        var ids = new List<Guid>();
        await using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = transaction;
            cmd.CommandText = PostgresClaimSql;
            AddParameter(cmd, "@now", now);
            AddParameter(cmd, "@lockedUntil", lockedUntil);
            AddParameter(cmd, "@scan", batch * ScanFactor);
            AddParameter(cmd, "@batch", batch);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) ids.Add(reader.GetGuid(0));
        }

        await tx.CommitAsync(ct);
        return ids;
    }

    private static void AddParameter(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value; // DateTimeOffset UTC -> timestamptz
        cmd.Parameters.Add(p);
    }

    private static async Task<List<Guid>> ClaimPortableAsync(AppDbContext db, DateTimeOffset now, DateTimeOffset lockedUntil, int batch, CancellationToken ct)
    {
        var candidates = await db.BackgroundJobs.AsNoTracking()
            .Where(j => ((j.Status == BackgroundJobStatus.Pending || j.Status == BackgroundJobStatus.Failed) && j.RunAt <= now)
                        || (j.Status == BackgroundJobStatus.Running && j.LockedUntil <= now))
            .Where(j => j.SerializationKey == null
                        || !db.BackgroundJobs.Any(r => r.SerializationKey == j.SerializationKey
                                                       && r.Status == BackgroundJobStatus.Running && r.LockedUntil > now))
            .OrderBy(j => j.RunAt).ThenBy(j => j.Id)
            .Take(batch * ScanFactor)
            .Select(j => new { j.Id, j.Status, j.Attempts, j.SerializationKey })
            .ToListAsync(ct);

        var taken = new List<Guid>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in candidates)
        {
            if (taken.Count >= batch) break;
            // Une seule tâche par clé et par lot : la plus ancienne (liste déjà triée).
            if (c.SerializationKey is not null && !keys.Add(c.SerializationKey)) continue;

            // Prise conditionnelle : si la ligne a changé depuis la lecture, 0 ligne touchée et on passe.
            var id = c.Id;
            var status = c.Status;
            var attempts = c.Attempts;
            var rows = await db.BackgroundJobs
                .Where(j => j.Id == id && j.Status == status && j.Attempts == attempts)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, BackgroundJobStatus.Running)
                    .SetProperty(j => j.LockedUntil, (DateTimeOffset?)lockedUntil)
                    .SetProperty(j => j.Attempts, j => j.Attempts + 1), ct);
            if (rows == 1) taken.Add(id);
        }
        return taken;
    }

    // ---- Exécution ----

    private async Task<Outcome> ProcessAsync(ClaimedJob claimed, CancellationToken ct)
    {
        var (id, attempt) = claimed;
        string? failure = null;
        string type = "?";

        try
        {
            // Scope dédié à la tâche : un échec (et son DbContext) n'affecte pas les autres.
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var job = await db.BackgroundJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, ct);
            if (job is null || job.Status != BackgroundJobStatus.Running || job.Attempts != attempt) return Outcome.Skipped;
            type = job.Type;

            if (attempt > MaxAttempts)
            {
                // Reprise d'un verrou expiré alors que les tentatives sont épuisées (tâche qui plante le process).
                return await FinishFailureAsync(id, attempt, type, "LockExpired", clock.GetUtcNow());
            }

            // Le tenant est fixé AVANT de résoudre le gestionnaire : ses dépendances (DbContext...) le voient.
            if (job.TenantId is { } tenantId)
                scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);

            var handlers = scope.ServiceProvider.GetServices<IJobHandler>()
                .Where(h => string.Equals(h.Type, job.Type, StringComparison.Ordinal)).ToList();
            if (handlers.Count != 1)
            {
                failure = handlers.Count == 0 ? "HandlerNotFound" : "HandlerAmbiguous";
            }
            else
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(HandlerTimeout);
                try
                {
                    var context = new JobContext(job.Id, job.Type, job.TenantId, job.Payload, attempt, job.SerializationKey);
                    await handlers[0].HandleAsync(context, timeout.Token);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw; // arrêt de l'application : la tâche est rendue plus bas, sans échec compté
                }
                catch (OperationCanceledException)
                {
                    failure = "Timeout";
                }
                catch (Exception ex)
                {
                    failure = ex.GetType().Name; // jamais le message : il peut citer un contenu client
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await ReleaseAsync(id, attempt, type);
            return Outcome.Released;
        }

        var now = clock.GetUtcNow();
        if (failure is null) return await FinishSuccessAsync(id, attempt, type, now);
        return await FinishFailureAsync(id, attempt, type, failure, now);
    }

    // Les mises à jour d'état sont conditionnelles (Running + même numéro d'essai) : si le verrou a expiré et qu'une autre
    // instance a repris la tâche, notre résultat tardif n'écrase pas le sien. Jeton d'annulation : aucun, pour garder la trace.

    private async Task<Outcome> FinishSuccessAsync(Guid id, int attempt, string type, DateTimeOffset now)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.BackgroundJobs
            .Where(j => j.Id == id && j.Status == BackgroundJobStatus.Running && j.Attempts == attempt)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, BackgroundJobStatus.Succeeded)
                .SetProperty(j => j.FinishedAt, (DateTimeOffset?)now)
                .SetProperty(j => j.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(j => j.Payload, "{}")); // la charge utile peut contenir des messages : on ne la garde pas
        if (rows == 0) return Outcome.Skipped;
        logger.LogInformation("Tâche {JobId} ({Type}) réussie, tentative {Attempt}.", id, type, attempt);
        return Outcome.Succeeded;
    }

    private async Task<Outcome> FinishFailureAsync(Guid id, int attempt, string type, string error, DateTimeOffset now)
    {
        var lastError = error.Length <= BackgroundJob.LastErrorMaxLength ? error : error[..BackgroundJob.LastErrorMaxLength];
        var abandon = attempt >= MaxAttempts;
        var nextRun = now + RetryDelay(attempt);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var query = db.BackgroundJobs
            .Where(j => j.Id == id && j.Status == BackgroundJobStatus.Running && j.Attempts == attempt);
        var rows = abandon
            ? await query.ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, BackgroundJobStatus.Abandoned)
                .SetProperty(j => j.FinishedAt, (DateTimeOffset?)now)
                .SetProperty(j => j.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(j => j.LastError, (string?)lastError))
            : await query.ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, BackgroundJobStatus.Failed)
                .SetProperty(j => j.RunAt, nextRun)
                .SetProperty(j => j.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(j => j.LastError, (string?)lastError));
        if (rows == 0) return Outcome.Skipped;

        if (abandon)
        {
            logger.LogError("Tâche {JobId} ({Type}) abandonnée après {Attempt} tentative(s) : {Error}.", id, type, attempt, lastError);
            return Outcome.Abandoned;
        }
        logger.LogWarning("Tâche {JobId} ({Type}) : échec ({Error}), tentative {Attempt}/{Max}, nouvel essai à {NextRun:O}.",
            id, type, lastError, attempt, MaxAttempts, nextRun);
        return Outcome.Retried;
    }

    /// <summary>Arrêt de l'application en cours de tâche : on la remet en attente et on rend l'essai non consommé.</summary>
    private async Task ReleaseAsync(Guid id, int attempt, string type)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.BackgroundJobs
                .Where(j => j.Id == id && j.Status == BackgroundJobStatus.Running && j.Attempts == attempt)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, BackgroundJobStatus.Pending)
                    .SetProperty(j => j.LockedUntil, (DateTimeOffset?)null)
                    .SetProperty(j => j.Attempts, j => j.Attempts - 1));
            logger.LogInformation("Tâche {JobId} ({Type}) rendue à la file (arrêt de l'application).", id, type);
        }
        catch (Exception ex)
        {
            // Pas grave : le verrou expirera et la tâche sera reprise.
            logger.LogWarning("Tâche {JobId} ({Type}) non rendue ({Error}) : reprise après expiration du verrou.", id, type, ex.GetType().Name);
        }
    }
}
