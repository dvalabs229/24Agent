using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Parcours d'activation en cours (ADR-015) : après l'inscription, ou une connexion sur un compte non activé, l'écran
/// d'activation doit savoir de quel compte il s'agit sans que l'adresse e-mail transite dans l'URL (historique, Referer,
/// journaux du proxy). Le cookie ne porte que l'identifiant de l'utilisateur, chiffré et signé par Data Protection, avec sa
/// propre date d'expiration (30 minutes) : une valeur falsifiée, expirée ou issue d'un autre usage est ignorée.
/// Le cookie n'est lisible que par /activate (Path) et inaccessible au JavaScript (HttpOnly).
/// </summary>
public sealed class PendingActivation(
    IDataProtectionProvider dataProtection,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider clock,
    IHostEnvironment environment)
{
    public const string CookieName = "agent24.activation";

    /// <summary>Seule page qui lit le cookie : il n'est pas envoyé avec les autres requêtes.</summary>
    public const string CookiePath = "/activate";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    /// <summary>Finalité Data Protection : un cookie d'un autre usage (session…) ne s'y déchiffre jamais.</summary>
    internal const string Purpose = "DvaLabs.Agent24.PendingActivation.v1";

    // Un cookie légitime fait ~200 caractères : au-delà, inutile de tenter un déchiffrement.
    private const int MaxCookieLength = 512;

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    /// <summary>Mémorise l'utilisateur à activer. À appeler avant le début de la réponse (cookie = en-tête).</summary>
    public void Start(Guid userId)
    {
        var http = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("Aucun contexte HTTP : le parcours d'activation ne peut pas être mémorisé.");

        var expiresAt = clock.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds();
        var payload = string.Create(CultureInfo.InvariantCulture, $"{userId:N}|{expiresAt}");
        http.Response.Cookies.Append(CookieName, _protector.Protect(payload), BuildOptions(http, Lifetime));
    }

    /// <summary>L'utilisateur du parcours en cours, ou null (pas de cookie, expiré, altéré).</summary>
    public Guid? Current()
    {
        var http = httpContextAccessor.HttpContext;
        if (http is null
            || !http.Request.Cookies.TryGetValue(CookieName, out var raw)
            || string.IsNullOrEmpty(raw)
            || raw.Length > MaxCookieLength)
            return null;

        string payload;
        try
        {
            payload = _protector.Unprotect(raw);
        }
        catch (CryptographicException)
        {
            // Falsifié, ou chiffré avec une clé disparue : même traitement qu'une absence de cookie.
            return null;
        }

        var parts = payload.Split('|');
        if (parts.Length != 2
            || !Guid.TryParseExact(parts[0], "N", out var userId)
            || userId == Guid.Empty
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var expiresAt))
            return null;

        return clock.GetUtcNow().ToUnixTimeSeconds() < expiresAt ? userId : null;
    }

    /// <summary>Termine le parcours (compte activé, ou « Modifier l'e-mail » qui repart de l'inscription).</summary>
    public void Clear()
    {
        var http = httpContextAccessor.HttpContext;
        http?.Response.Cookies.Delete(CookieName, BuildOptions(http, maxAge: null));
    }

    private CookieOptions BuildOptions(HttpContext http, TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        // Lax : le cookie suit la redirection qui suit le POST ; Strict n'apporterait rien (aucun lien externe n'y mène).
        SameSite = SameSiteMode.Lax,
        Path = CookiePath,
        // Comme le cookie de connexion : en Development le HTTP local et Codespaces restent utilisables, ailleurs toujours Secure.
        Secure = !environment.IsDevelopment() || http.Request.IsHttps,
        IsEssential = true,
        MaxAge = maxAge,
    };
}
