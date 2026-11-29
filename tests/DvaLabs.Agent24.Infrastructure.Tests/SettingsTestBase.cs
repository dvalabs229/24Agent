using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Infrastructure.Knowledge;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Settings;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Horloge figée pour les tests de « ouvert maintenant ».</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>Outillage commun des tests des paramètres : un contexte et un service par appel, comme une requête réelle.</summary>
public abstract class SettingsTestBase : IDisposable
{
    protected readonly TestDb Database = new();

    public void Dispose() => Database.Dispose();

    private (AppDbContext Db, TenantContext TenantContext) NewScope(Guid? tenantId)
    {
        var tenantContext = new TenantContext();
        if (tenantId is { } id) tenantContext.Set(id);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Database.Connection).Options;
        return (new AppDbContext(options, tenantContext), tenantContext);
    }

    protected async Task<T> SettingsAsync<T>(Guid? tenantId, Func<CompanySettingsService, Task<T>> work)
    {
        var (db, tenantContext) = NewScope(tenantId);
        await using (db)
            return await work(new CompanySettingsService(db, tenantContext));
    }

    protected Task SettingsActionAsync(Guid? tenantId, Func<CompanySettingsService, Task> work) =>
        SettingsAsync(tenantId, async s =>
        {
            await work(s);
            return true;
        });

    protected async Task<T> ReaderAsync<T>(Guid? tenantId, Func<KnowledgeReader, Task<T>> work, DateTimeOffset? now = null)
    {
        var (db, _) = NewScope(tenantId);
        await using (db)
            return await work(new KnowledgeReader(db, now is { } n ? new FixedTimeProvider(n) : null));
    }

    /// <summary>Nombre de lignes d'une table, vu sans filtre de tenant (contrôle direct de la base).</summary>
    protected async Task<int> CountProfilesAsync()
    {
        var (db, _) = NewScope(null);
        await using (db)
            return await db.CompanyProfiles.IgnoreQueryFilters().CountAsync();
    }

    protected async Task<int> CountOpeningHoursAsync()
    {
        var (db, _) = NewScope(null);
        await using (db)
            return await db.OpeningHours.IgnoreQueryFilters().CountAsync();
    }

    protected static OpeningRange Range(DayOfWeek day, string from, string to)
    {
        Assert.True(TimeOfDayText.TryParse(from, out var start), $"Heure de test invalide : {from}");
        Assert.True(TimeOfDayText.TryParse(to, out var end), $"Heure de test invalide : {to}");
        return new OpeningRange(day, start, end);
    }
}
