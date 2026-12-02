using System.Security.Claims;
using System.Text.RegularExpressions;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Mailing;
using DvaLabs.Agent24.Infrastructure.Options;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Conteneur de services identique à celui de l'application pour l'inscription, l'activation et la connexion
/// (AddAgent24Auth + AddAgent24AccountServices) sur SQLite en mémoire, avec horloge manuelle. Chaque opération ouvre son
/// propre scope, comme une requête. Les e-mails restent dans l'outbox (aucun worker) : les tests y lisent le code.
/// </summary>
internal sealed class AuthTestHost : IDisposable
{
    public const string Pepper = "test-pepper-0123456789-abcdefghijklmnopqrstuvwxyz";
    public const string StrongPassword = "Str0ng!Passw0rd";
    /// <summary>Adresse publique de test : racine des liens de réinitialisation (Auth:PublicBaseUrl).</summary>
    public const string PublicBaseUrl = "https://app.example.com";
    public static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    public AuthTestHost(Action<AuthLimitsOptions>? limits = null, int retentionDays = 7, Action<IServiceCollection>? configure = null)
    {
        var limitOptions = Generous();
        limits?.Invoke(limitOptions);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(Db.Connection));
        services.AddOptions<AuthOptions>().Configure(o =>
        {
            o.CodePepper = Pepper;
            o.UnactivatedAccountRetentionDays = retentionDays;
            o.PublicBaseUrl = PublicBaseUrl;
        });
        services.AddOptions<EmailOptions>();
        services.AddSingleton<IAuthAttemptLimiter>(new AuthAttemptLimiter(MsOptions.Create(limitOptions), Clock));
        services.AddSingleton<IEmailTemplates, EmailTemplates>();
        services.AddScoped<IEmailOutbox, EmailOutbox>();
        services.AddAgent24Auth();
        services.AddAgent24AccountServices();
        configure?.Invoke(services);
        Provider = services.BuildServiceProvider();
    }

    public TestDb Db { get; } = new();
    public ManualTimeProvider Clock { get; } = new(T0);
    public ServiceProvider Provider { get; }

    /// <summary>Limites très hautes : les tests qui ne parlent pas de limitation n'en rencontrent jamais.</summary>
    private static AuthLimitsOptions Generous()
    {
        AuthLimitPolicy Big() => new() { MaxPerIp = 1000, MaxPerEmail = 1000, WindowSeconds = 3600 };
        return new AuthLimitsOptions
        {
            Login = Big(), Register = Big(), Activate = Big(), ResendCode = Big(), ForgotPassword = Big(),
        };
    }

    public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Provider.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public Task<RegistrationResult> RegisterAsync(
        string email = "awa@example.com", string company = "Boutique Awa", string password = StrongPassword,
        string fullName = "Awa Koné", string terms = "2026-11", string? ip = null) =>
        RunAsync(sp => sp.GetRequiredService<IRegistrationService>()
            .RegisterAsync(new RegisterRequest(fullName, company, email, password, terms), ip));

    public Task<VerifyActivationResult> VerifyAsync(string email, string code, string? ip = null) =>
        RunAsync(sp => sp.GetRequiredService<IAccountActivationService>().VerifyAsync(email, code, ip));

    public Task<ResendCodeResult> ResendAsync(string email, string? ip = null) =>
        RunAsync(sp => sp.GetRequiredService<IAccountActivationService>().ResendAsync(email, ip));

    public Task<ChangeEmailResult> ChangeEmailAsync(string current, string next, string? ip = null) =>
        RunAsync(sp => sp.GetRequiredService<IAccountActivationService>().ChangeEmailAsync(current, next, ip));

    /// <summary>Connexion avec un vrai contexte HTTP : renvoie aussi l'en-tête Set-Cookie (le cookie de session).</summary>
    public async Task<(LoginOutcome Outcome, string SetCookie)> LoginAsync(string email, string password, string? ip = null)
    {
        await using var scope = Provider.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = http;
        var outcome = await scope.ServiceProvider.GetRequiredService<ILoginService>().LoginAsync(email, password, ip);
        return (outcome, http.Response.Headers.SetCookie.ToString());
    }

    /// <summary>Inscrit un compte et renvoie le code reçu par e-mail.</summary>
    public async Task<string> RegisterAndGetCodeAsync(string email = "awa@example.com", string company = "Boutique Awa")
    {
        var result = await RegisterAsync(email, company);
        Assert.True(result.Succeeded, string.Join(" | ", result.Errors));
        return await LatestCodeAsync(email);
    }

    /// <summary>Inscrit puis active un compte.</summary>
    public async Task ActivateAsync(string email = "awa@example.com", string company = "Boutique Awa")
    {
        var code = await RegisterAndGetCodeAsync(email, company);
        var verified = await VerifyAsync(email, code);
        Assert.True(verified.Succeeded);
    }

    /// <summary>Le code du dernier e-mail mis en file pour ce destinataire (le corps texte porte le code sur sa propre ligne).</summary>
    public async Task<string> LatestCodeAsync(string recipient)
    {
        await using var db = Db.CreateContext(null);
        var mails = await db.OutboundEmails.AsNoTracking().Where(e => e.Recipient == recipient).ToListAsync();
        Assert.NotEmpty(mails);
        var last = mails.OrderBy(e => e.CreatedAt).Last();
        var match = Regex.Match(last.TextBody!, @"^\s*(\d{6})\s*$", RegexOptions.Multiline);
        Assert.True(match.Success, "Aucun code à 6 chiffres dans le dernier e-mail.");
        return match.Groups[1].Value;
    }

    public async Task<int> EmailCountAsync(string? recipient = null)
    {
        await using var db = Db.CreateContext(null);
        return recipient is null
            ? await db.OutboundEmails.CountAsync()
            : await db.OutboundEmails.CountAsync(e => e.Recipient == recipient);
    }

    public async Task<ApplicationUser> UserAsync(string email)
    {
        await using var db = Db.CreateContext(null);
        return await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
    }

    public async Task<AuthCode> CodeRowAsync(string email)
    {
        var user = await UserAsync(email);
        await using var db = Db.CreateContext(null);
        return await db.AuthCodes.AsNoTracking().SingleAsync(c => c.UserId == user.Id);
    }

    // ───────────── Réinitialisation du mot de passe (A4.1) ─────────────

    public Task<PasswordResetRequestResult> RequestResetAsync(string email, string? ip = null) =>
        RunAsync(sp => sp.GetRequiredService<IPasswordResetService>().RequestAsync(email, ip));

    public Task<bool> ValidateResetTokenAsync(Guid userId, string token) =>
        RunAsync(sp => sp.GetRequiredService<IPasswordResetService>().ValidateTokenAsync(userId, token));

    public Task<string?> FindResetEmailAsync(Guid userId, string token) =>
        RunAsync(sp => sp.GetRequiredService<IPasswordResetService>().FindEmailForTokenAsync(userId, token));

    public Task<PasswordResetResult> ResetPasswordAsync(Guid userId, string token, string newPassword) =>
        RunAsync(sp => sp.GetRequiredService<IPasswordResetService>().ResetAsync(userId, token, newPassword));

    /// <summary>Le dernier e-mail mis en file pour ce destinataire dont l'objet contient ce fragment.</summary>
    public async Task<OutboundEmail> LatestMailAsync(string recipient, string subjectFragment)
    {
        await using var db = Db.CreateContext(null);
        var mails = await db.OutboundEmails.AsNoTracking().Where(e => e.Recipient == recipient).ToListAsync();
        var match = mails.Where(e => e.Subject.Contains(subjectFragment, StringComparison.Ordinal)).OrderBy(e => e.CreatedAt).LastOrDefault();
        Assert.NotNull(match);
        return match;
    }

    public Task<OutboundEmail> LatestResetMailAsync(string recipient) => LatestMailAsync(recipient, "Réinitialisez");

    public Task<int> ResetEmailCountAsync(string recipient) => CountBySubjectAsync(recipient, "Réinitialisez");

    public Task<int> PasswordChangedEmailCountAsync(string recipient) => CountBySubjectAsync(recipient, "a été modifié");

    private async Task<int> CountBySubjectAsync(string recipient, string subjectFragment)
    {
        await using var db = Db.CreateContext(null);
        var mails = await db.OutboundEmails.AsNoTracking().Where(e => e.Recipient == recipient).ToListAsync();
        return mails.Count(e => e.Subject.Contains(subjectFragment, StringComparison.Ordinal));
    }

    /// <summary>Identifiant du compte et jeton lus dans le lien du dernier e-mail de réinitialisation (le jeton est décodé comme le ferait la page).</summary>
    public async Task<(Guid UserId, string Token)> LatestResetLinkAsync(string recipient)
    {
        var mail = await LatestResetMailAsync(recipient);
        var match = Regex.Match(mail.TextBody!, @"/reset-password\?uid=([0-9a-f]{32})&token=(\S+)");
        Assert.True(match.Success, "Aucun lien de réinitialisation dans le dernier e-mail.");
        return (Guid.ParseExact(match.Groups[1].Value, "N"), Uri.UnescapeDataString(match.Groups[2].Value));
    }

    public async Task<int> ThrottleCountAsync()
    {
        await using var db = Db.CreateContext(null);
        return await db.PasswordResetThrottles.CountAsync();
    }

    public async Task<List<PasswordResetThrottle>> ThrottleRowsAsync()
    {
        await using var db = Db.CreateContext(null);
        return await db.PasswordResetThrottles.AsNoTracking().ToListAsync();
    }

    /// <summary>Le principal que porterait le cookie d'une session ouverte maintenant (avec le SecurityStamp du moment).</summary>
    public Task<ClaimsPrincipal> OpenSessionPrincipalAsync(string email) =>
        RunAsync(async sp =>
        {
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(email);
            Assert.NotNull(user);
            return await sp.GetRequiredService<SignInManager<ApplicationUser>>().CreateUserPrincipalAsync(user);
        });

    /// <summary>Ce que le contrôle périodique du cookie conclurait : la session est-elle encore acceptée ?</summary>
    public Task<bool> SessionIsValidAsync(ClaimsPrincipal principal) =>
        RunAsync(async sp => await sp.GetRequiredService<SignInManager<ApplicationUser>>().ValidateSecurityStampAsync(principal) is not null);

    /// <summary>Un code à 6 chiffres qui n'est pas celui-ci.</summary>
    public static string WrongCodeFor(string code) => code == "000000" ? "000001" : "000000";

    public void Dispose()
    {
        Provider.Dispose();
        Db.Dispose();
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "DvaLabs.Agent24.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
