using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DvaLabs.Agent24.Application.Media;

public sealed record MediaKeyParts(Guid TenantId, int Year, int Month, string Id, string Extension)
{
    /// <summary>La clé reconstruite depuis ses parties : c'est elle, jamais le texte reçu, qui sert à bâtir un chemin.</summary>
    public string Key => MediaKey.Build(TenantId, Year, Month, Id, Extension);
}

/// <summary>
/// Forme unique des clés : <c>{tenant}/{année}/{mois}/{identifiant aléatoire}.{extension}</c>, par exemple
/// <c>3f2a…/2026/12/9c1d….jpg</c>. Tout ce qui s'en écarte (« .. », séparateurs, majuscules, caractères de contrôle)
/// est refusé : l'analyse stricte est la première barrière contre la traversée de répertoire.
/// </summary>
public static partial class MediaKey
{
    // [0-9] et non \d (qui accepte d'autres chiffres Unicode) ; \z et non $ (qui accepte un saut de ligne final).
    [GeneratedRegex(@"\A(?<t>[0-9a-f]{32})/(?<y>[0-9]{4})/(?<m>0[1-9]|1[0-2])/(?<i>[0-9a-f]{32})\.(?<e>[a-z0-9]{2,5})\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static string Build(Guid tenantId, int year, int month, string id, string extension) =>
        string.Create(CultureInfo.InvariantCulture, $"{tenantId:N}/{year:D4}/{month:D2}/{id}.{extension}");

    public static bool TryParse(string? key, [NotNullWhen(true)] out MediaKeyParts? parts)
    {
        parts = null;
        if (key is null || key.Length > 100) return false;

        var match = Pattern().Match(key);
        if (!match.Success) return false;
        if (!Guid.TryParseExact(match.Groups["t"].Value, "N", out var tenantId) || tenantId == Guid.Empty) return false;

        parts = new MediaKeyParts(
            tenantId,
            int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture),
            match.Groups["i"].Value,
            match.Groups["e"].Value);
        return true;
    }

    /// <summary>Vrai si la clé est bien formée et située sous le répertoire du tenant.</summary>
    public static bool BelongsToTenant(string? key, Guid tenantId) =>
        TryParse(key, out var parts) && parts.TenantId == tenantId;
}
