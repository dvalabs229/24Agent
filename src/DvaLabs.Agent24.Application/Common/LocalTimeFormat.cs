using System.Globalization;

namespace DvaLabs.Agent24.Application.Common;

/// <summary>
/// Affichage d'un instant dans le fuseau de l'entreprise : « 14:05 » pour aujourd'hui, « 28/11 14:05 » sinon.
/// « Aujourd'hui » se juge dans ce même fuseau, pas dans celui du serveur. Calcul pur : l'instant courant est fourni.
/// </summary>
public static class LocalTimeFormat
{
    public static string Format(DateTimeOffset value, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(zone);

        var local = TimeZoneInfo.ConvertTime(value, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        return local.Date == today
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }
}
