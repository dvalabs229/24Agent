using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>
/// L'application complète (pipeline, Blazor SSR, Identity, Data Protection, services) dans un serveur de test, avec
/// quatre substitutions : SQLite en mémoire à la place de PostgreSQL, <see cref="FakeEmailSender"/> à la place du SMTP,
/// <see cref="TestClock"/> à la place de l'horloge système, et aucun service d'arrière-plan (e-mails : pilotés à la main
/// par <see cref="FlushEmailsAsync"/>). Une fabrique = une application = une base ; l'état (limiteurs, base) est partagé
/// par tous ses clients : les scénarios d'une même fabrique utilisent chacun leurs propres adresses e-mail.
/// </summary>
public sealed class Agent24WebFactory : WebApplicationFactory<Program>
{
    /// <summary>Secret de test des codes (32 caractères minimum, exigé hors Development).</summary>
    public const string CodePepper = "tests-only-pepper-0123456789-abcdefghij";

    public const string PublicBaseUrl = "https://app.test";

    /// <summary>Secret de test des URL signées des médias (32 caractères minimum, exigé hors Development).</summary>
    public const string MediaUrlSecret = "tests-only-media-secret-0123456789-abcdef";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly CapturingLoggerProvider _logs = new();

    // Racine des médias propre à cette fabrique (dans le répertoire temporaire du système : fichiers de test uniquement).
    private readonly string _mediaRoot = Path.Combine(Path.GetTempPath(), "agent24-web-tests-media-" + Guid.NewGuid().ToString("N"));

    static Agent24WebFactory()
    {
        // Program.cs lit ces clés à la construction du builder, avant que les réglages de la fabrique n'y soient visibles :
        // variables d'environnement (valeurs constantes, sans effet d'une fabrique à l'autre).
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", "Data Source=:memory:"); // exigée par AddInfrastructure, valeur inutilisée
        Environment.SetEnvironmentVariable("Auth__CodePepper", CodePepper);
        Environment.SetEnvironmentVariable("Auth__PublicBaseUrl", PublicBaseUrl);
    }

    public Agent24WebFactory()
    {
        // Ouverte tout de suite et gardée : une base SQLite en mémoire disparaît avec sa dernière connexion.
        _connection.Open();

        // Section « Media » : racine et secret sont obligatoires hors Development (contrôlés au démarrage).
        Settings["Media:RootPath"] = _mediaRoot;
        Settings["Media:UrlSecret"] = MediaUrlSecret;
    }

    public FakeEmailSender Emails { get; } = new();

    public TestClock Clock { get; } = new();

    /// <summary>
    /// Tout ce que l'application journalise, aux niveaux de sa configuration réelle (appsettings.json) : ce que la production écrirait.
    /// Sert à vérifier qu'aucun code, jeton ni mot de passe n'y figure.
    /// </summary>
    public IReadOnlyList<LogEntry> Logs => _logs.Entries;

    /// <summary>
    /// Réglages de services propres à un scénario, appliqués en dernier (après les substitutions de la fabrique).
    /// À remplir AVANT le premier accès à l'application, comme <see cref="Settings"/>.
    /// </summary>
    public List<Action<IServiceCollection>> ServiceOverrides { get; } = [];

    /// <summary>
    /// Réglages ajoutés à la configuration. À modifier AVANT le premier accès à l'application (Services, CreateClient, TestBrowser).
    /// Par défaut, les limites sont relevées pour que les scénarios n'en déclenchent aucune par accident ; les scénarios qui testent
    /// une limite la rétablissent (ex. « AuthLimits:Register:MaxPerIp » = « 2 »). Exception : le plafond par adresse e-mail
    /// des codes d'activation reste celui de la production, il fait partie de ce que les scénarios exercent.
    /// </summary>
    public IDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
    {
        ["AuthLimits:Login:MaxPerIp"] = "10000",
        ["AuthLimits:Login:MaxPerEmail"] = "10000",
        ["AuthLimits:Register:MaxPerIp"] = "10000",
        ["AuthLimits:Register:MaxPerEmail"] = "10000",
        ["AuthLimits:Activate:MaxPerIp"] = "10000",
        ["AuthLimits:ResendCode:MaxPerIp"] = "10000",
        ["AuthLimits:ResendCode:MaxPerEmail"] = "10000",
        ["AuthLimits:ForgotPassword:MaxPerIp"] = "10000",
        ["AuthLimits:ForgotPassword:MaxPerEmail"] = "10000",
        ["AuthLimits:Routes:PermitLimit"] = "100000",
    };

    /// <summary>
    /// Envoie les e-mails en attente dans l'outbox. Le worker d'arrière-plan est supprimé (il sonderait la base en parallèle
    /// des scénarios) : on le pilote, un passage à la fois, avec la même horloge que l'application.
    /// </summary>
    public Task<OutboundBatchResult> FlushEmailsAsync(CancellationToken ct = default)
    {
        var worker = new OutboundEmailWorker(
            Services.GetRequiredService<IServiceScopeFactory>(),
            Clock,
            NullLogger<OutboundEmailWorker>.Instance);
        return worker.RunOnceAsync(ct);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Ni Development (qui migrerait PostgreSQL au démarrage), ni Production-sans-secrets : les contrôles de démarrage
        // hors Development s'appliquent, avec les valeurs de test ci-dessus.
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));

        // Un fournisseur de plus, sans toucher aux niveaux : les règles d'appsettings.json filtrent comme en production.
        builder.ConfigureLogging(logging => logging.AddProvider(_logs));

        builder.ConfigureTestServices(services =>
        {
            // Base : SQLite en mémoire. Les anciens réglages du contexte (Npgsql) sont retirés tous, y compris la liste
            // de configurations d'EF Core 9+ : deux fournisseurs dans le même contexte feraient échouer sa construction.
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<DbContextOptions>();
            var contextConfigurations = services
                .Where(d => d.ServiceType.IsGenericType
                            && d.ServiceType.GenericTypeArguments.Contains(typeof(AppDbContext))
                            && d.ServiceType.Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal))
                .ToList();
            foreach (var descriptor in contextConfigurations)
                services.Remove(descriptor);
            services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));

            // Enregistrée par fabrique de service : le conteneur la possède et la ferme avec l'application.
            services.AddSingleton(_ => _connection);

            // Services d'arrière-plan de l'application (purge des comptes, e-mails, événements entrants) : supprimés.
            var workers = services
                .Where(d => d.ServiceType == typeof(IHostedService)
                            && d.ImplementationType?.Namespace?.StartsWith("DvaLabs.Agent24", StringComparison.Ordinal) == true)
                .ToList();
            foreach (var descriptor in workers)
                services.Remove(descriptor);

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            foreach (var configure in ServiceOverrides)
                configure(services);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        // Schéma créé d'après le modèle (comme TestDb). Pas de migrations : elles sont écrites pour PostgreSQL.
        using (var scope = host.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();

        // Résolue une fois pour que le conteneur la possède, donc la ferme à l'arrêt de l'application.
        host.Services.GetRequiredService<SqliteConnection>();
        return host;
    }
}
