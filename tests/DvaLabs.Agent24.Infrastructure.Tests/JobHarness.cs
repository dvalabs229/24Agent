using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Jobs;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Outillage des tests de la file de tâches : base SQLite, horloge manuelle et conteneur de services identique à celui de
/// l'application (un scope par opération). Le worker est limité à une tâche à la fois : une connexion SQLite partagée
/// n'accepte pas de commandes simultanées.
/// </summary>
internal sealed class JobHarness : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _provider;

    public JobHarness(IEnumerable<IJobHandler>? handlers = null, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(Database.Connection));
        services.AddScoped<IJobQueue, JobQueue>();
        foreach (var handler in handlers ?? Array.Empty<IJobHandler>())
        {
            var h = handler;
            services.AddScoped<IJobHandler>(_ => h);
        }
        configure?.Invoke(services);
        _provider = services.BuildServiceProvider();
    }

    public TestDb Database { get; } = new();
    public ManualTimeProvider Clock { get; } = new(T0);

    public JobWorker NewWorker(JobWorkerOptions? options = null) =>
        new(_provider.GetRequiredService<IServiceScopeFactory>(), Clock, NullLogger<JobWorker>.Instance,
            options ?? new JobWorkerOptions(BatchSize: 4, MaxConcurrency: 1));

    /// <summary>Un scope du conteneur de l'application (une « requête »), pour résoudre un service comme le ferait l'application.</summary>
    public AsyncServiceScope CreateScope() => _provider.CreateAsyncScope();

    public async Task<bool> EnqueueAsync(string type, string payload = "{}", Guid? tenantId = null,
        DateTimeOffset? runAt = null, string? serializationKey = null, string? dedupKey = null)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IJobQueue>()
            .EnqueueAsync(type, payload, tenantId, runAt, serializationKey, dedupKey);
    }

    public async Task<List<BackgroundJob>> ReadAllAsync()
    {
        await using var db = Database.CreateContext(null);
        return await db.BackgroundJobs.AsNoTracking().OrderBy(j => j.RunAt).ThenBy(j => j.Id).ToListAsync();
    }

    public async Task<BackgroundJob> ReadSingleAsync() => Assert.Single(await ReadAllAsync());

    /// <summary>Force l'état d'une tâche (simule un plantage, une tâche ancienne…). Les entités n'ont pas de setters publics.</summary>
    public async Task SetStateAsync(Guid id, BackgroundJobStatus status, DateTimeOffset? lockedUntil = null,
        int attempts = 0, DateTimeOffset? finishedAt = null)
    {
        await using var db = Database.CreateContext(null);
        var rows = await db.BackgroundJobs.Where(j => j.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, status)
                .SetProperty(j => j.LockedUntil, lockedUntil)
                .SetProperty(j => j.Attempts, attempts)
                .SetProperty(j => j.FinishedAt, finishedAt));
        Assert.Equal(1, rows);
    }

    public void Dispose()
    {
        _provider.Dispose();
        Database.Dispose();
    }
}

/// <summary>Gestionnaire dont le comportement est décidé par le test ; garde les contextes reçus.</summary>
internal sealed class ScriptedJobHandler(string type, Func<JobContext, CancellationToken, Task>? script = null) : IJobHandler
{
    private readonly object _lock = new();
    private readonly List<JobContext> _calls = [];

    public string Type => type;

    public IReadOnlyList<JobContext> Calls
    {
        get { lock (_lock) return _calls.ToList(); }
    }

    public Task HandleAsync(JobContext context, CancellationToken ct)
    {
        lock (_lock) _calls.Add(context);
        return script?.Invoke(context, ct) ?? Task.CompletedTask;
    }
}

/// <summary>Ce qu'un gestionnaire a vu : tenant annoncé, tenant ambiant du scope et nombre de clients visibles (filtre de tenant).</summary>
internal sealed record TenantProbe(Guid? Declared, Guid? Ambient, int VisibleCustomers);

internal sealed class ProbeLog
{
    private readonly object _lock = new();
    private readonly List<TenantProbe> _items = [];

    public IReadOnlyList<TenantProbe> Items
    {
        get { lock (_lock) return _items.ToList(); }
    }

    public void Add(TenantProbe probe)
    {
        lock (_lock) _items.Add(probe);
    }
}

/// <summary>Gestionnaire injecté comme un vrai : il reçoit le tenant ambiant et le DbContext du scope de la tâche.</summary>
internal sealed class TenantProbeHandler(ITenantContext tenant, AppDbContext db, ProbeLog log) : IJobHandler
{
    public const string JobType = "test.probe";

    public string Type => JobType;

    public async Task HandleAsync(JobContext context, CancellationToken ct)
    {
        log.Add(new TenantProbe(context.TenantId, tenant.TenantId, await db.Customers.CountAsync(ct)));
    }
}
