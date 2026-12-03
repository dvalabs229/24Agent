using System.Collections.Concurrent;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Jobs;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Test exécuté seulement si POSTGRES_TEST_CONNECTION est défini ; sinon il est ignoré (et non en échec).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "POSTGRES_TEST_CONNECTION";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvironmentVariable)))
            Skip = $"{EnvironmentVariable} n'est pas défini : test PostgreSQL ignoré.";
    }
}

/// <summary>
/// Base PostgreSQL jetable : créée à partir de POSTGRES_TEST_CONNECTION (le rôle doit pouvoir créer des bases), migrée avec les
/// vraies migrations (ce qui vérifie aussi que la migration s'applique), puis supprimée.
/// </summary>
internal sealed class PostgresJobEnvironment : IAsyncDisposable
{
    private readonly string _adminConnectionString;
    private readonly string _databaseName;

    private PostgresJobEnvironment(string adminConnectionString, string databaseName, ServiceProvider provider)
    {
        _adminConnectionString = adminConnectionString;
        _databaseName = databaseName;
        Provider = provider;
    }

    public ServiceProvider Provider { get; }

    public static async Task<PostgresJobEnvironment> CreateAsync(IEnumerable<IJobHandler> handlers)
    {
        var baseConnection = Environment.GetEnvironmentVariable(PostgresFactAttribute.EnvironmentVariable)!;
        var name = "agent24_jobs_" + Guid.NewGuid().ToString("N");

        await using (var admin = new NpgsqlConnection(baseConnection))
        {
            await admin.OpenAsync();
            await using var cmd = admin.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{name}\"";
            await cmd.ExecuteNonQueryAsync();
        }

        var testConnection = new NpgsqlConnectionStringBuilder(baseConnection) { Database = name }.ConnectionString;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(testConnection));
        services.AddScoped<IJobQueue, JobQueue>();
        foreach (var handler in handlers)
        {
            var h = handler;
            services.AddScoped<IJobHandler>(_ => h);
        }
        var provider = services.BuildServiceProvider();

        await using (var scope = provider.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();

        return new PostgresJobEnvironment(baseConnection, name, provider);
    }

    /// <summary>Un worker aux réglages de production (lot et parallélisme par défaut), comme une instance de l'application.</summary>
    public JobWorker NewWorker() =>
        new(Provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<JobWorker>.Instance);

    public async Task<bool> EnqueueAsync(string type, DateTimeOffset? runAt = null, string? serializationKey = null, string? dedupKey = null)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IJobQueue>()
            .EnqueueAsync(type, "{}", null, runAt, serializationKey, dedupKey);
    }

    public async Task<List<BackgroundJob>> ReadAllAsync()
    {
        await using var scope = Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().BackgroundJobs.AsNoTracking().ToListAsync();
    }

    /// <summary>Plusieurs workers (comme plusieurs instances) vident la file ensemble, chacun dans sa boucle.</summary>
    public async Task DrainAsync(int workers)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await Task.WhenAll(Enumerable.Range(0, workers).Select(async _ =>
        {
            var worker = NewWorker();
            while ((await worker.RunOnceAsync(timeout.Token)).Total > 0) { }
        }));
    }

    public async ValueTask DisposeAsync()
    {
        await Provider.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_adminConnectionString);
        await admin.OpenAsync();
        await using var cmd = admin.CreateCommand();
        cmd.CommandText = $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)";
        await cmd.ExecuteNonQueryAsync();
    }
}

/// <summary>Concurrence réelle de la file sur PostgreSQL (FOR UPDATE SKIP LOCKED, verrou consultatif de prise). Catégorie « Postgres ».</summary>
[Trait("Category", "Postgres")]
public sealed class JobWorkerPostgresTests
{
    private const string Type = "pg.work";

    [PostgresFact]
    public async Task Concurrent_workers_never_run_the_same_job_twice()
    {
        var runs = new ConcurrentDictionary<Guid, int>();
        var handler = new ScriptedJobHandler(Type, async (c, ct) =>
        {
            runs.AddOrUpdate(c.JobId, 1, (_, n) => n + 1);
            await Task.Delay(5, ct);
        });
        await using var env = await PostgresJobEnvironment.CreateAsync([handler]);
        for (var i = 0; i < 60; i++) await env.EnqueueAsync(Type);

        await env.DrainAsync(workers: 4);

        var jobs = await env.ReadAllAsync();
        Assert.Equal(60, jobs.Count);
        Assert.All(jobs, j => Assert.Equal(BackgroundJobStatus.Succeeded, j.Status));
        Assert.Equal(60, runs.Count);
        Assert.All(runs.Values, n => Assert.Equal(1, n));
    }

    [PostgresFact]
    public async Task Jobs_sharing_a_serialization_key_never_overlap_and_keep_their_order()
    {
        var gate = new object();
        var running = new Dictionary<string, int>();
        var overlaps = 0;
        var handler = new ScriptedJobHandler(Type, async (c, ct) =>
        {
            var key = c.SerializationKey!;
            lock (gate)
            {
                running[key] = running.GetValueOrDefault(key) + 1;
                if (running[key] > 1) overlaps++;
            }
            await Task.Delay(15, ct);
            lock (gate) running[key]--;
        });
        await using var env = await PostgresJobEnvironment.CreateAsync([handler]);
        var past = DateTimeOffset.UtcNow.AddMinutes(-5);
        foreach (var key in new[] { "conv-1", "conv-2", "conv-3" })
            for (var i = 0; i < 8; i++)
                await env.EnqueueAsync(Type, runAt: past.AddSeconds(i), serializationKey: key);

        await env.DrainAsync(workers: 4);

        var jobs = await env.ReadAllAsync();
        Assert.Equal(24, jobs.Count);
        Assert.All(jobs, j => Assert.Equal(BackgroundJobStatus.Succeeded, j.Status));
        Assert.Equal(0, overlaps);
        Assert.Equal(3, handler.Calls.Select(c => c.SerializationKey).Distinct().Count());
        // Dans une même clé, les tâches passent dans l'ordre de leur échéance (un seul passage chacune).
        foreach (var key in new[] { "conv-1", "conv-2", "conv-3" })
        {
            var ids = handler.Calls.Where(c => c.SerializationKey == key).Select(c => c.JobId).ToList();
            var expected = jobs.Where(j => j.SerializationKey == key).OrderBy(j => j.RunAt).Select(j => j.Id).ToList();
            Assert.Equal(expected, ids);
        }
    }

    [PostgresFact]
    public async Task A_job_whose_lock_expired_is_taken_over_on_postgres()
    {
        var handler = new ScriptedJobHandler(Type);
        await using var env = await PostgresJobEnvironment.CreateAsync([handler]);
        await env.EnqueueAsync(Type);
        var job = Assert.Single(await env.ReadAllAsync());
        await using (var scope = env.Provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var expired = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.BackgroundJobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, BackgroundJobStatus.Running)
                .SetProperty(j => j.LockedUntil, (DateTimeOffset?)expired)
                .SetProperty(j => j.Attempts, 1));
        }

        var result = await env.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(2, Assert.Single(handler.Calls).Attempt);
    }

    [PostgresFact]
    public async Task The_migration_applies_and_the_dedup_index_is_enforced()
    {
        await using var env = await PostgresJobEnvironment.CreateAsync([]);

        Assert.True(await env.EnqueueAsync(Type, dedupKey: "msg-1"));
        Assert.False(await env.EnqueueAsync(Type, dedupKey: "msg-1"));

        // Filet de l'index unique (course entre deux requêtes) : insertion directe refusée par la base.
        await using var scope = env.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.BackgroundJobs.Add(new BackgroundJob(Type, "{}", null, DateTimeOffset.UtcNow, null, "msg-1"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
