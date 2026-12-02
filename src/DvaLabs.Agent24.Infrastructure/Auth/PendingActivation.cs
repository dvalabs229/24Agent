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
/// Second usage, « réinitialisation » (A4.2a) : un cookie distinct (nom, Path et finalité Data Protection propres) porte l'adresse
/// saisie sur /forgot-password et l'instant de la dernière demande, pour l'écran « E-mail envoyé » et son décompte de renvoi.
/// Les deux usages ne se mélangent jamais : une valeur de l'un ne se déchiffre pas comme l'autre.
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
    public const string Purpose = "DvaLabs.Agent24.PendingActivation.v1";

    // Un cookie légitime fait ~200 caractères : au-delà, inutile de tenter un déchiffrement.
    private const int MaxCookieLength = 512;

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    // --- Usage « réinitialisation du mot de passe » (A4.2a) ---

    public const string ResetCookieName = "agent24.reset";

    /// <summary>Couvre /forgot-password et /forgot-password/sent (correspondance par segment), pas le reste du site.</summary>
    public const string ResetCookiePath = "/forgot-password";

    public const string ResetPurpose = "DvaLabs.Agent24.PendingPasswordReset.v1";

    /// <summary>Longueur maximale d'une adresse e-mail (RFC 5321), alignée sur le contrôle du service de réinitialisation.</summary>
    public const int ResetEmailMaxLength = 254;

    // Une adresse de 254 caractères donne un cookie protégé d'environ 600 caractères : marge large, sans déchiffrer l'absurde.
    private const int MaxResetCookieLength = 1024;

    private readonly IDataProtector _resetProtector = dataProtection.CreateProtector(ResetPurpose);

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

    /// <summary>
    /// Mémorise la demande de réinitialisation : adresse normalisée (celle qui a été soumise au service) et instant de la
    /// dernière demande, d'où se déduit la fin du délai de renvoi. Même durée de vie que l'activation (30 minutes, le temps de
    /// validité du lien). À appeler avant le début de la réponse (cookie = en-tête).
    /// </summary>
    public void StartReset(string email, DateTimeOffset requestedAt)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > ResetEmailMaxLength)
            throw new ArgumentException("L'adresse du parcours de réinitialisation est vide ou trop longue.", nameof(email));

        var http = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("Aucun contexte HTTP : le parcours de réinitialisation ne peut pas être mémorisé.");

        // L'adresse est en dernier : elle peut contenir « | » (valide dans une partie locale), pas les deux nombres.
        var expiresAt = clock.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds();
        var payload = string.Create(CultureInfo.InvariantCulture, $"{requestedAt.ToUnixTimeMilliseconds()}|{expiresAt}|{email}");
        http.Response.Cookies.Append(ResetCookieName, _resetProtector.Protect(payload), BuildOptions(http, Lifetime, ResetCookiePath));
    }

    /// <summary>La demande de réinitialisation en cours, ou null (pas de cookie, expiré, altéré, d'un autre usage).</summary>
    public PendingReset? CurrentReset()
    {
        var http = httpContextAccessor.HttpContext;
        if (http is null
            || !http.Request.Cookies.TryGetValue(ResetCookieName, out var raw)
            || string.IsNullOrEmpty(raw)
            || raw.Length > MaxResetCookieLength)
            return null;

        string payload;
        try
        {
            payload = _resetProtector.Unprotect(raw);
        }
        catch (CryptographicException)
        {
            return null;
        }

        var parts = payload.Split('|', 3);
        if (parts.Length != 3
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var requestedMs)
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var expiresAt)
            || string.IsNullOrWhiteSpace(parts[2])
            || parts[2].Length > ResetEmailMaxLength
            || clock.GetUtcNow().ToUnixTimeSeconds() >= expiresAt)
            return null;

        try
        {
            return new PendingReset(parts[2], DateTimeOffset.FromUnixTimeMilliseconds(requestedMs));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // instant hors plage : charge utile inattendue, même traitement qu'une absence de cookie
        }
    }

    /// <summary>Termine le parcours de réinitialisation (cookie expiré immédiatement, sur le même Path).</summary>
    public void ClearReset()
    {
        var http = httpContextAccessor.HttpContext;
        http?.Response.Cookies.Delete(ResetCookieName, BuildOptions(http, maxAge: null, ResetCookiePath));
    }

    /// <summary>Termine le parcours (compte activé, ou « Modifier l'e-mail » qui repart de l'inscription).</summary>
    public void Clear()
    {
        var http = httpContextAccessor.HttpContext;
        http?.Response.Cookies.Delete(CookieName, BuildOptions(http, maxAge: null));
    }

    private CookieOptions BuildOptions(HttpContext http, TimeSpan? maxAge, string path = CookiePath) => new()
    {
        HttpOnly = true,
        // Lax : le cookie suit la redirection qui suit le POST ; Strict n'apporterait rien (aucun lien externe n'y mène).
        SameSite = SameSiteMode.Lax,
        Path = path,
        // Comme le cookie de connexion : en Development le HTTP local et Codespaces restent utilisables, ailleurs toujours Secure.
        Secure = !environment.IsDevelopment() || http.Request.IsHttps,
        IsEssential = true,
        MaxAge = maxAge,
    };
}

/// <summary>Demande de réinitialisation en cours : adresse normalisée saisie et instant de la dernière demande.</summary>
public sealed record PendingReset(string Email, DateTimeOffset RequestedAt);
