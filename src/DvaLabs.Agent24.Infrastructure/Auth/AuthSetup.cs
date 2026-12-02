using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Auth;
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

    /// <summary>Nom du fournisseur de jeton de réinitialisation du mot de passe (ADR-015) : durée et protecteur propres.</summary>
    public const string PasswordResetTokenProviderName = "PasswordReset";

    /// <summary>
    /// Intervalle de contrôle du SecurityStamp par le cookie de connexion. Le défaut d'Identity (30 minutes) laisserait une session
    /// volée ouverte une demi-heure après un changement de mot de passe : 1 minute au plus (coût : une lecture par minute et par session active).
    /// </summary>
    public static readonly TimeSpan SecurityStampValidationInterval = TimeSpan.FromMinutes(1);

    public static void ConfigureIdentity(IdentityOptions options)
    {
        options.User.RequireUniqueEmail = true;

        // Politique de mot de passe (ADR-015) : les valeurs viennent de PasswordRules, source unique. Ce que ces options
        // ne savent pas exprimer (une lettre quelle que soit la casse, longueur maximale, mots courants) passe par les
        // validateurs enregistrés dans AddAgent24IdentityCore. Majuscule et minuscule ne sont volontairement pas exigées.
        options.Password.RequiredLength = PasswordRules.MinLength;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequireUppercase = false;
        options.Password.RequireLowercase = false;

        // La réinitialisation passe par son propre fournisseur (30 minutes, voir PasswordResetTokenProvider). Aucun fournisseur
        // par défaut n'est enregistré : les autres jetons Identity (confirmation d'e-mail, etc.) ne sont pas utilisés.
        options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProviderName;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);

        // Un compte doit être activé (adresse e-mail confirmée) avant de pouvoir se connecter. La migration A3.1 marque les
        // comptes existants comme confirmés pour ne bloquer personne ; l'activation se fait par code (A3.2).
        options.SignIn.RequireConfirmedAccount = true;
    }

    /// <summary>
    /// Identity sans cookie : options, rôles, stores EF, messages français, validateurs de mot de passe et fournisseur de jeton
    /// de réinitialisation. Partagé par l'application et les tests, pour qu'ils exercent exactement la même configuration.
    /// </summary>
    public static IdentityBuilder AddAgent24IdentityCore(this IServiceCollection services)
    {
        // Le UserManager instancie ses fournisseurs de jeton dès sa construction : Data Protection doit être connu, même d'un
        // hôte qui ne configure pas la persistance des clés (idempotent : AddAgent24DataProtection y ajoute la base).
        services.AddDataProtection();

        // Durée de vie (30 minutes) et protecteur propres au jeton de réinitialisation, sans toucher à DataProtectionTokenProviderOptions.
        services.Configure<PasswordResetTokenProviderOptions>(o =>
        {
            o.Name = PasswordResetTokenProviderName;
            o.TokenLifespan = PasswordResetPolicy.Validity;
        });

        return services.AddIdentityCore<ApplicationUser>(ConfigureIdentity)
            // Avant les stores : sans type de rôle connu, EF enregistre un store d'utilisateurs sans prise en charge des rôles.
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddErrorDescriber<FrenchIdentityErrorDescriber>()
            .AddPasswordValidator<LetterPasswordValidator>()
            .AddPasswordValidator<PasswordPolicyValidator>()
            .AddTokenProvider<PasswordResetTokenProvider<ApplicationUser>>(PasswordResetTokenProviderName);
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

        // Un changement de mot de passe renouvelle le SecurityStamp ; le cookie (AddIdentityCookies) le contrôle à chaque
        // intervalle et rejette alors la session : les sessions existantes tombent en 1 minute au plus.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = SecurityStampValidationInterval);

        services.AddAgent24IdentityCore()
            .AddSignInManager()
            .AddClaimsPrincipalFactory<TenantClaimsPrincipalFactory>();

        // Par IOptions pour connaître l'environnement : le drapeau Secure en dépend (voir ConfigureAuthCookie).
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IHostEnvironment>((options, env) => ConfigureAuthCookie(options, env.IsDevelopment()));

        services.AddAuthorization();
        return services;
    }

    /// <summary>
    /// Services d'inscription, d'activation par code, de connexion (A3.2) et de réinitialisation du mot de passe (A4.1), partagés par l'application et les tests.
    /// Suppose enregistrés : AppDbContext, TimeProvider, IAuthAttemptLimiter, IEmailTemplates, IEmailOutbox, AuthOptions
    /// et Identity (AddAgent24Auth ; LoginService exige SignInManager).
    /// </summary>
    public static IServiceCollection AddAgent24AccountServices(this IServiceCollection services)
    {
        // Sans état : singleton. Le secret des codes est lu une fois.
        services.AddSingleton<CodeHasher>();
        services.AddScoped<ActivationCodeIssuer>();
        services.AddScoped<IRegistrationService, RegistrationService>();
        services.AddScoped<IAccountActivationService, AccountActivationService>();
        services.AddScoped<ILoginService, LoginService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        // Parcours d'activation en cours (cookie protégé de 30 min, A3.3) ; l'accès au contexte HTTP est ambiant.
        services.AddHttpContextAccessor();
        services.AddScoped<PendingActivation>();
        // Écran /activate (A3.4) : relie ce cookie aux services d'activation et ouvre la session après un code exact.
        services.AddScoped<ActivationJourney>();
        // Écrans /forgot-password et /forgot-password/sent (A4.2a) : même cookie protégé (usage « réinitialisation »).
        services.AddScoped<PasswordResetJourney>();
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
