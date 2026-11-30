using System.Security.Cryptography;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Cookie de connexion, clés Data Protection en base et câblage du limiteur (A2.3).</summary>
public sealed class AuthHardeningSetupTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "DvaLabs.Agent24.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private ServiceCollection BaseServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_db.Connection));
        return services;
    }

    // --- Cookie d'authentification ---

    [Fact]
    public void The_auth_cookie_is_always_secure_outside_development()
    {
        var options = new CookieAuthenticationOptions();

        AuthSetup.ConfigureAuthCookie(options, isDevelopment: false);

        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
        Assert.True(options.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.Cookie.SameSite);
        Assert.Equal("agent24.auth", options.Cookie.Name);
        Assert.Equal("/login", options.LoginPath.Value);
        Assert.Equal(TimeSpan.FromDays(14), options.ExpireTimeSpan);
        Assert.True(options.SlidingExpiration);
    }

    [Fact]
    public void The_auth_cookie_follows_the_request_scheme_in_development()
    {
        var options = new CookieAuthenticationOptions();

        AuthSetup.ConfigureAuthCookie(options, isDevelopment: true);

        // Codespaces et le HTTP local doivent continuer à fonctionner.
        Assert.Equal(CookieSecurePolicy.SameAsRequest, options.Cookie.SecurePolicy);
        Assert.True(options.Cookie.HttpOnly);
    }

    [Theory]
    [InlineData("Production", CookieSecurePolicy.Always)]
    [InlineData("Staging", CookieSecurePolicy.Always)]
    [InlineData("Development", CookieSecurePolicy.SameAsRequest)]
    public void The_registered_application_cookie_depends_on_the_hosting_environment(string environment, CookieSecurePolicy expected)
    {
        var services = BaseServices();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IHostEnvironment>(new FakeHostEnvironment(environment));
        services.AddAgent24Auth();
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);

        Assert.Equal(expected, options.Cookie.SecurePolicy);
        Assert.Equal("agent24.auth", options.Cookie.Name);
        Assert.Equal("/login", options.LoginPath.Value);
    }

    // --- Data Protection ---

    private ServiceProvider BuildDataProtectionProvider()
    {
        var services = BaseServices();
        services.AddAgent24DataProtection();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void The_application_name_is_fixed()
    {
        using var provider = BuildDataProtectionProvider();

        var options = provider.GetRequiredService<IOptions<DataProtectionOptions>>().Value;

        Assert.Equal("DvaLabs.Agent24", AuthSetup.DataProtectionApplicationName);
        Assert.Equal(AuthSetup.DataProtectionApplicationName, options.ApplicationDiscriminator);
    }

    [Fact]
    public void Keys_are_stored_in_the_database_and_survive_a_restart()
    {
        string protectedText;
        using (var first = BuildDataProtectionProvider())
        {
            protectedText = first.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("test.a23").Protect("valeur-secrète");
        }

        // Au moins une clé a été écrite en base.
        using (var db = _db.CreateContext(null))
        {
            Assert.NotEmpty(db.DataProtectionKeys.ToList());
        }

        // « Redémarrage » : un nouveau fournisseur relit les clés de la base et déchiffre.
        using var second = BuildDataProtectionProvider();
        var clear = second.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("test.a23").Unprotect(protectedText);

        Assert.Equal("valeur-secrète", clear);
    }

    [Fact]
    public void A_restart_reuses_the_existing_key_instead_of_creating_a_new_one()
    {
        using (var first = BuildDataProtectionProvider())
            first.GetRequiredService<IDataProtectionProvider>().CreateProtector("test.a23").Protect("x");
        int keysAfterFirstRun;
        using (var db = _db.CreateContext(null))
            keysAfterFirstRun = db.DataProtectionKeys.Count();

        using (var second = BuildDataProtectionProvider())
            second.GetRequiredService<IDataProtectionProvider>().CreateProtector("test.a23").Protect("y");
        using var check = _db.CreateContext(null);

        Assert.Equal(keysAfterFirstRun, check.DataProtectionKeys.Count());
    }

    [Fact]
    public void A_different_application_name_cannot_read_the_payload()
    {
        string protectedText;
        using (var first = BuildDataProtectionProvider())
        {
            protectedText = first.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("test.a23").Protect("valeur-secrète");
        }

        // Même base, autre nom d'application : l'isolation par nom empêche la lecture.
        var services = BaseServices();
        services.AddDataProtection().SetApplicationName("autre-application").PersistKeysToDbContext<AppDbContext>();
        using var other = services.BuildServiceProvider();
        var protector = other.GetRequiredService<IDataProtectionProvider>().CreateProtector("test.a23");

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(protectedText));
    }

    [Fact]
    public void The_data_protection_keys_table_is_part_of_the_model()
    {
        using var db = _db.CreateContext(null);

        var entity = db.Model.FindEntityType(typeof(Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey));

        Assert.NotNull(entity);
        Assert.Equal("DataProtectionKeys", entity!.GetTableName());
        // Non tenant : utilisée avant toute connexion, donc ni TenantId ni filtre de requête.
        Assert.False(typeof(TenantEntity).IsAssignableFrom(entity.ClrType));
        Assert.Empty(db.DataProtectionKeys.ToList()); // lisible sans tenant courant
    }

    // --- Câblage du limiteur de tentatives ---

    private static ServiceProvider BuildInfrastructure(params (string Key, string Value)[] settings)
    {
        var data = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = "Host=localhost;Database=test;Username=test;Password=test",
        };
        foreach (var (key, value) in settings) data[key] = value;

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(data).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void The_attempt_limiter_is_a_singleton()
    {
        using var provider = BuildInfrastructure();

        var first = provider.GetRequiredService<IAuthAttemptLimiter>();
        using var scope = provider.CreateScope();
        var second = scope.ServiceProvider.GetRequiredService<IAuthAttemptLimiter>();

        Assert.IsType<AuthAttemptLimiter>(first);
        // Singleton : l'état en mémoire est partagé entre les requêtes, sinon rien ne serait jamais limité.
        Assert.Same(first, second);
    }

    [Fact]
    public void The_attempt_limiter_reads_its_thresholds_from_the_configuration()
    {
        using var provider = BuildInfrastructure(
            ("AuthLimits:ForgotPassword:MaxPerIp", "1"),
            ("AuthLimits:ForgotPassword:MaxPerEmail", "1"),
            ("AuthLimits:ForgotPassword:WindowSeconds", "3600"));
        var limiter = provider.GetRequiredService<IAuthAttemptLimiter>();

        Assert.True(limiter.TryAcquire(AuthAction.ForgotPassword, "203.0.113.5", "awa@example.com").Allowed);
        Assert.False(limiter.TryAcquire(AuthAction.ForgotPassword, "203.0.113.5", "autre@example.com").Allowed);
    }
}
