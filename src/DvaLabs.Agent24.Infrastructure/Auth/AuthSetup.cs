using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DvaLabs.Agent24.Infrastructure.Auth;

public static class AuthSetup
{
    /// <summary>
    /// Nom d'application Data Protection, fixe : il isole les clés de l'application. Sans lui, il dépend du chemin
    /// du contenu et change d'un déploiement à l'autre, ce qui invaliderait toutes les sessions.
    /// </summary>
    public const string DataProtectionApplicationName = "DvaLabs.Agent24";

    public static void ConfigureIdentity(IdentityOptions options)
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 10;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
        options.SignIn.RequireConfirmedAccount = false; // à activer avec l'envoi d'e-mails
    }

    public static IServiceCollection AddAgent24Auth(this IServiceCollection services)
    {
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = IdentityConstants.ApplicationScheme;
                options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
            })
            .AddIdentityCookies();

        services.AddAgent24DataProtection();

        services.AddIdentityCore<ApplicationUser>(ConfigureIdentity)
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddClaimsPrincipalFactory<TenantClaimsPrincipalFactory>();

        // Par IOptions pour connaître l'environnement : le drapeau Secure en dépend (voir ConfigureAuthCookie).
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IHostEnvironment>((options, env) => ConfigureAuthCookie(options, env.IsDevelopment()));

        services.AddAuthorization();
        return services;
    }

    /// <summary>Réglages du cookie de connexion. Secure hors Development : le cookie ne voyage jamais en clair.</summary>
    public static void ConfigureAuthCookie(CookieAuthenticationOptions options, bool isDevelopment)
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.Cookie.Name = "agent24.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        // En Development, SameAsRequest : Codespaces et le HTTP local fonctionnent. Ailleurs, toujours Secure
        // (derrière un proxy TLS, c'est ForwardedHeaders qui rétablit le schéma https).
        options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
    }

    /// <summary>
    /// Clés Data Protection en base (table DataProtectionKeys) et nom d'application fixe : les sessions survivent
    /// aux redémarrages et sont partagées entre instances. Limite : les clés sont stockées en clair en base
    /// (pas de chiffrement au repos configuré), au même niveau de protection que le reste des données.
    /// </summary>
    public static IServiceCollection AddAgent24DataProtection(this IServiceCollection services)
    {
        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<AppDbContext>();
        return services;
    }
}
