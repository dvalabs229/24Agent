using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Identity configuré comme en production (AddAgent24IdentityCore : options, rôles, messages français, validateurs)
/// sur une base SQLite en mémoire. Chaque appel doit ouvrir son propre scope, comme une requête.
/// </summary>
internal sealed class IdentityTestHost : IDisposable
{
    public IdentityTestHost()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        // Les fournisseurs de jeton d'Identity (réinitialisation) exigent Data Protection ; clés éphémères : aucun fichier écrit par les tests.
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(Db.Connection));
        services.AddAgent24IdentityCore()
            .AddClaimsPrincipalFactory<TenantClaimsPrincipalFactory>();
        Provider = services.BuildServiceProvider();
    }

    public TestDb Db { get; } = new();

    public ServiceProvider Provider { get; }

    public void Dispose()
    {
        Provider.Dispose();
        Db.Dispose();
    }
}
