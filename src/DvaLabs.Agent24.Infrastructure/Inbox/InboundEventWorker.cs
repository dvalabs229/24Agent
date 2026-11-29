using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Inbox;

public sealed record BatchResult(int Succeeded, int Failed);

/// <summary>
/// Traite en continu les événements entrants non traités, tous tenants confondus, du plus ancien au plus récent.
/// Un seul worker par application : le traitement d'un même événement n'est jamais concurrent.
/// </summary>
public sealed class InboundEventWorker(IServiceScopeFactory scopes, ILogger<InboundEventWorker> logger) : BackgroundService
{
    private const int BatchSize = 50;
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ErrorDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = IdleDelay;
            try
            {
                var result = await RunOnceAsync(stoppingToken);
                if (result.Failed > 0) delay = ErrorDelay;      // pas de rejeu immédiat : laisse une panne passagère se résorber
                else if (result.Succeeded > 0) continue;        // il y en a peut-être d'autres : on enchaîne
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "La boucle de traitement des événements entrants a échoué.");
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

    /// <summary>Traite un lot d'événements. Public pour les tests.</summary>
    public async Task<BatchResult> RunOnceAsync(CancellationToken ct)
    {
        List<(Guid Id, Guid TenantId)> pending;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Lecture transverse (sans filtre de tenant) : le worker n'a pas d'utilisateur. Chaque événement
            // est ensuite traité dans son propre scope, avec le tenant de l'événement.
            // Tri par Id (UUID v7 : ordre de création de l'événement).
            var rows = await db.InboundEvents.IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.ProcessedAt == null)
                .OrderBy(e => e.Id)
                .Select(e => new { e.Id, e.TenantId })
                .Take(BatchSize)
                .ToListAsync(ct);
            pending = rows.Select(r => (r.Id, r.TenantId)).ToList();
        }

        int succeeded = 0, failed = 0;
        foreach (var (id, tenantId) in pending)
        {
            await using var scope = scopes.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<InboundEventProcessor>();
            var outcome = await processor.ProcessAsync(id, tenantId, ct);
            if (outcome == ProcessOutcome.Failed) failed++; else succeeded++;
        }
        return new BatchResult(succeeded, failed);
    }
}
