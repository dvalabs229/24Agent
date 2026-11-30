using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Outillage des tests de l'outbox d'e-mails : base SQLite, horloge manuelle, faux expéditeur et conteneur
/// de services identique à celui de l'application (un scope par opération, aucun tenant : l'outbox n'en a pas).
/// </summary>
internal sealed class OutboxHarness : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _provider;

    public OutboxHarness(IEmailSender? sender = null)
    {
        Sender = sender ?? Fake;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton(Sender);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(Database.Connection));
        services.AddScoped<IEmailOutbox, EmailOutbox>();
        _provider = services.BuildServiceProvider();
    }

    public TestDb Database { get; } = new();
    public ManualTimeProvider Clock { get; } = new(T0);
    /// <summary>Faux expéditeur par défaut (celui qui garde les messages envoyés).</summary>
    public FakeEmailSender Fake { get; } = new();
    public IEmailSender Sender { get; }

    public OutboundEmailWorker NewWorker() =>
        new(_provider.GetRequiredService<IServiceScopeFactory>(), Clock, NullLogger<OutboundEmailWorker>.Instance);

    public async Task EnqueueAsync(EmailMessage message)
    {
        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IEmailOutbox>().EnqueueAsync(message);
    }

    public async Task<List<OutboundEmail>> ReadAllAsync()
    {
        await using var db = Database.CreateContext(null);
        return await db.OutboundEmails.AsNoTracking().ToListAsync();
    }

    public async Task<OutboundEmail> ReadSingleAsync() => Assert.Single(await ReadAllAsync());

    public async Task SeedAsync(params OutboundEmail[] emails)
    {
        await using var db = Database.CreateContext(null);
        db.OutboundEmails.AddRange(emails);
        await db.SaveChangesAsync();
    }

    public void Dispose()
    {
        _provider.Dispose();
        Database.Dispose();
    }
}

/// <summary>Expéditeur dont le comportement est décidé message par message (échecs ciblés, erreurs inattendues).</summary>
internal sealed class ScriptedEmailSender(Func<EmailMessage, CancellationToken, Exception?> script) : IEmailSender
{
    private readonly List<EmailMessage> _sent = [];

    public IReadOnlyList<EmailMessage> Sent => _sent;

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (script(message, ct) is { } error) throw error;
        _sent.Add(message);
        return Task.CompletedTask;
    }
}
