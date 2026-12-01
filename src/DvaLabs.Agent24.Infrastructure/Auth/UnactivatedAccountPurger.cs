using DvaLabs.Agent24.Infrastructure.Options;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Supprime chaque jour les comptes jamais activés depuis plus de N jours (Auth:UnactivatedAccountRetentionDays, défaut 7) :
/// l'utilisateur d'abord, puis son entreprise (clé étrangère en Restrict : l'ordre compte). Cela libère l'adresse e-mail
/// d'une inscription abandonnée (ADR-015). Un compte activé n'est jamais touché, quel que soit son âge.
/// Chaque compte est purgé dans sa propre transaction : un échec n'empêche pas les autres. Plusieurs instances
/// peuvent tourner en parallèle sans danger (les suppressions sont conditionnelles). Journaux : des nombres seulement.
/// </summary>
public sealed class UnactivatedAccountPurger(
    IServiceScopeFactory scopes,
    IOptions<AuthOptions> options,
    TimeProvider clock,
    ILogger<UnactivatedAccountPurger> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    // Laisse l'application finir de démarrer (migrations, premières requêtes) avant la première purge.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);

    // Borne un passage : le reste sera traité au passage suivant.
    private const int MaxPerRun = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var purged = await PurgeAsync(stoppingToken);
                if (purged > 0)
                    logger.LogInformation("{Count} compte(s) non activé(s) purgé(s).", purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "La purge des comptes non activés a échoué.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Un passage de purge. Renvoie le nombre de comptes supprimés. Public pour les tests.</summary>
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow() - TimeSpan.FromDays(options.Value.UnactivatedAccountRetentionDays);

        List<(Guid UserId, Guid TenantId)> candidates;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.Users.AsNoTracking()
                .Where(u => !u.EmailConfirmed && u.CreatedAt < cutoff)
                .OrderBy(u => u.CreatedAt)
                .Select(u => new { u.Id, u.TenantId })
                .Take(MaxPerRun)
                .ToListAsync(ct);
            candidates = rows.Select(r => (r.Id, r.TenantId)).ToList();
        }

        var purged = 0;
        var failed = 0;
        foreach (var (userId, tenantId) in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (await PurgeOneAsync(userId, tenantId, ct))
                    purged++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // La transaction est annulée : le compte reste entier et sera retenté au prochain passage.
                failed++;
                logger.LogWarning(ex, "Un compte non activé n'a pas pu être purgé.");
            }
        }

        if (failed > 0)
            logger.LogWarning("{Count} compte(s) non activé(s) n'ont pas pu être purgés.", failed);
        return purged;
    }

    private async Task<bool> PurgeOneAsync(Guid userId, Guid tenantId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Le compte a pu être activé depuis la lecture de la liste : on ne supprime jamais un compte activé.
        if (!await db.Users.AnyAsync(u => u.Id == userId && !u.EmailConfirmed, ct))
            return false;

        // Dépendants d'abord, explicitement : on ne compte pas sur les suppressions en cascade de la base.
        await db.AuthCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserRoles.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);

        // Suppression conditionnelle : si l'activation a eu lieu entre-temps, rien n'est supprimé et tout est annulé.
        var removed = await db.Users.Where(u => u.Id == userId && !u.EmailConfirmed).ExecuteDeleteAsync(ct);
        if (removed == 0)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        // L'entreprise ensuite, et seulement si plus aucun utilisateur n'y est rattaché.
        await db.Tenants
            .Where(t => t.Id == tenantId && !db.Users.Any(u => u.TenantId == tenantId))
            .ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        return true;
    }
}
