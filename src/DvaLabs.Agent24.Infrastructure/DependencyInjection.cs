using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Catalog;
using DvaLabs.Agent24.Infrastructure.Channels;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Jobs;
using DvaLabs.Agent24.Infrastructure.Knowledge;
using DvaLabs.Agent24.Infrastructure.Media;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Options;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Settings;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LlmOptions>().Bind(configuration.GetSection(LlmOptions.SectionName));
        services.AddOptions<EmbeddingOptions>().Bind(configuration.GetSection(EmbeddingOptions.SectionName));
        services.AddOptions<WuzapiOptions>().Bind(configuration.GetSection(WuzapiOptions.SectionName));
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddOptions<AuthLimitsOptions>().Bind(configuration.GetSection(AuthLimitsOptions.SectionName));
        // Section « Auth » (secret des codes, purge) : contrôlée au démarrage, hors Development un secret manquant l'empêche.
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();
        services.AddOptions<AuthOptions>().Bind(configuration.GetSection(AuthOptions.SectionName)).ValidateOnStart();

        // Médias (ADR-019, LA-3b) : racine, secret des URL signées et liste blanche contrôlés au démarrage (hors Development).
        services.AddSingleton<IValidateOptions<MediaOptions>, MediaOptionsValidator>();
        services.AddOptions<MediaOptions>().Bind(configuration.GetSection(MediaOptions.SectionName)).ValidateOnStart();

        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:Default est manquant.");

        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
        // Inscription, activation par code et connexion (A3.2) ; la purge des comptes jamais activés tourne chaque jour.
        services.AddAgent24AccountServices();
        services.AddHostedService<UnactivatedAccountPurger>();
        // Limitation des tentatives d'authentification (A2.3) : état en mémoire, donc singleton.
        services.AddSingleton<IAuthAttemptLimiter, AuthAttemptLimiter>();

        // Canaux et WhatsApp (Wuzapi).
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<WuzapiInstanceKeys>();
        services.AddSingleton<SendRateLimiter>();
        services.AddHttpClient<WuzapiClient>((sp, http) =>
        {
            var wuzapi = sp.GetRequiredService<IOptions<WuzapiOptions>>().Value;
            http.BaseAddress = new Uri(wuzapi.BaseUrl.TrimEnd('/') + "/");
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        // Un connecteur et une fabrique par fournisseur ; le registre route par (type de canal, fournisseur).
        services.AddScoped<IChannelConnector, WuzapiChannelConnector>();
        services.AddScoped<IChannelConnectorRegistry, ChannelConnectorRegistry>();
        services.AddSingleton<IChannelFactory, WuzapiChannelFactory>();
        services.AddScoped<IChannelManagementService, ChannelManagementService>();
        services.AddScoped<IChannelSessionService, WuzapiChannelSessionService>();
        services.AddScoped<WuzapiWebhookHandler>();

        // Boîte de réception : événements externes -> conversations, temps réel, envoi manuel.
        services.AddSingleton<IInboxNotifier, InboxNotifier>();
        services.AddScoped<ExternalEventProcessor>();
        services.AddScoped<IInboxService, InboxService>();
        // Les événements externes sont traités par la file de tâches (ADR-020), plus par un worker dédié.
        services.AddScoped<IJobHandler, ProcessExternalEventJobHandler>();

        // Connaissance de l'entreprise : catalogue (écrans) et lecteur de l'agent.
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<IKnowledgeReader, KnowledgeReader>();

        // Paramètres de l'entreprise (identité, ton, horaires, FAQ) : écrans de l'application.
        services.AddScoped<ICompanySettingsService, CompanySettingsService>();

        // E-mail : SMTP (Brevo en production, Mailpit en développement). Sans état : singleton.
        services.AddSingleton<IEmailSender, SmtpEmailSender>();

        // Outbox d'e-mails (A2.2) : les services enfilent, le worker envoie avec reprises ; modèles de messages.
        services.AddScoped<IEmailOutbox, EmailOutbox>();
        services.AddHostedService<OutboundEmailWorker>();
        services.AddSingleton<IEmailTemplates, EmailTemplates>();

        // File de tâches durable (ADR-020, LA-4a) : mise en file ; un worker unique. Les gestionnaires métier
        // s'ajoutent avec AddScoped<IJobHandler, ...> (LA-5 et suivants).
        services.AddScoped<IJobQueue, JobQueue>();
        services.AddHostedService<JobWorker>();

        // Stockage des fichiers (système de fichiers) et jetons de lecture expirants. Sans état : singletons.
        services.AddSingleton<IMediaStorage, LocalFileMediaStorage>();
        services.AddSingleton<IMediaUrlSigner, MediaUrlSigner>();

        // Prochains zips : clients LLM / embeddings.
        return services;
    }
}
