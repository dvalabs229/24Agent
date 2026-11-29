using System.Globalization;

namespace DvaLabs.Agent24.Domain.Common;

/// <summary>
/// Heure du jour exprimée en minutes depuis minuit (0 à 1440). 1440 = « 24:00 », fin de journée :
/// un <c>TimeOnly</c> ne sait pas la représenter, et « ouvert jusqu'à minuit » est un cas courant.
/// </summary>
public static class TimeOfDayText
{
    public const int MinutesPerDay = 24 * 60;

    /// <summary>« 08:05 », « 24:00 ». Hors de 0 à 1440, la valeur est bornée.</summary>
    public static string Format(int minutes)
    {
        minutes = Math.Clamp(minutes, 0, MinutesPerDay);
        return string.Create(CultureInfo.InvariantCulture, $"{minutes / 60:00}:{minutes % 60:00}");
    }

    /// <summary>
    /// Accepte « 8:30 », « 08:30 », « 8h30 », « 8h », « 24:00 ». Refuse le reste (« 25:00 », « 8:75 », « abc »).
    /// </summary>
    public static bool TryParse(string? text, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Trim().ToLowerInvariant().Replace('h', ':').Split(':');
        if (parts.Length is < 1 or > 2) return false;

        if (!TryDigits(parts[0], 1, 2, out var hours)) return false;

        var mins = 0;
        if (parts.Length == 2 && parts[1].Length > 0 && !TryDigits(parts[1], 2, 2, out mins)) return false;

        if (hours > 24 || mins > 59 || (hours == 24 && mins != 0)) return false;

        minutes = hours * 60 + mins;
        return true;
    }

    private static bool TryDigits(string text, int minLength, int maxLength, out int value)
    {
        value = 0;
        if (text.Length < minLength || text.Length > maxLength) return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
