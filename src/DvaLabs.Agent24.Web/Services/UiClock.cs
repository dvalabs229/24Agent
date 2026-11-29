using System.Globalization;

namespace DvaLabs.Agent24.Web.Services;

/// <summary>
/// Affiche les dates dans le fuseau configuré (Ui:TimeZone), pas celui du serveur.
/// Plus tard : fuseau par tenant ou détecté dans le navigateur.
/// </summary>
public sealed class UiClock(IConfiguration configuration)
{
    private readonly TimeZoneInfo _zone = Resolve(configuration["Ui:TimeZone"]);

    /// <summary>« 14:05 » pour aujourd'hui, « 28/11 14:05 » sinon.</summary>
    public string Format(DateTimeOffset value)
    {
        var local = TimeZoneInfo.ConvertTime(value, _zone);
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _zone).Date;
        return local.Date == today
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }

    private static TimeZoneInfo Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Utc;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
