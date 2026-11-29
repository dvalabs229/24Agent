namespace DvaLabs.Agent24.Domain.Common;

/// <summary>Un fuseau proposé à l'entreprise : identifiant IANA et libellé lisible.</summary>
public sealed record CompanyTimeZone(string Id, string Label);

/// <summary>
/// Liste courte des fuseaux proposés (pas les 400 du système) et résolution vers <see cref="TimeZoneInfo"/>.
/// La validation se fait sur cette liste, pas sur la base de fuseaux de la machine : le résultat ne dépend pas du serveur.
/// Les identifiants sont ceux de la base IANA (Linux). Sous Windows, il faudrait une conversion : hors périmètre.
/// </summary>
public static class CompanyTimeZones
{
    public const string Default = "Africa/Lagos";

    public static IReadOnlyList<CompanyTimeZone> All { get; } =
    [
        new("Africa/Lagos", "Bénin, Nigeria, Cameroun, Gabon, Congo, RDC (Kinshasa), Niger, Tchad (UTC+1)"),
        new("Africa/Abidjan", "Côte d'Ivoire, Sénégal, Mali, Burkina Faso, Togo, Guinée, Ghana (UTC+0)"),
        new("Africa/Casablanca", "Maroc (UTC+1, UTC+0 pendant le ramadan)"),
        new("Africa/Algiers", "Algérie (UTC+1)"),
        new("Africa/Tunis", "Tunisie (UTC+1)"),
        new("Africa/Johannesburg", "Afrique du Sud (UTC+2)"),
        new("Africa/Nairobi", "Kenya, Éthiopie, Tanzanie (UTC+3)"),
        new("Europe/Paris", "France, Belgique, Suisse (Paris)"),
        new("Europe/London", "Royaume-Uni (Londres)"),
        new("America/Toronto", "Canada Est (Montréal, Toronto)"),
        new("America/New_York", "États-Unis Est (New York)"),
        new("UTC", "Temps universel (UTC)")
    ];

    public static bool IsSupported(string? id) =>
        id is not null && All.Any(z => string.Equals(z.Id, id, StringComparison.Ordinal));

    /// <summary>
    /// Fuseau système correspondant. Un identifiant non proposé donne le fuseau par défaut ; si la base de fuseaux
    /// de la machine ne le connaît pas, UTC (les tests vérifient que tous les fuseaux proposés se résolvent).
    /// </summary>
    public static TimeZoneInfo Resolve(string? id)
    {
        var effective = IsSupported(id) ? id! : Default;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(effective);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
