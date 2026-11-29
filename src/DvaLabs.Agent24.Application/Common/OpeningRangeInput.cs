using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Application.Common;

/// <summary>
/// Passe de la saisie d'un écran (deux champs texte : « 08:00 », « 8h30 », « 24:00 ») à une plage d'ouverture.
/// Seule la lecture des heures est vérifiée ici ; l'ordre et les chevauchements le sont par <see cref="OpeningSchedule"/>.
/// Les messages sont destinés à l'écran.
/// </summary>
public static class OpeningRangeInput
{
    /// <returns>Null si les deux champs sont vides (ligne laissée en blanc : ignorée).</returns>
    /// <exception cref="ArgumentException">Un seul champ rempli, ou une heure illisible.</exception>
    public static OpeningRange? Parse(DayOfWeek day, string? start, string? end)
    {
        var hasStart = !string.IsNullOrWhiteSpace(start);
        var hasEnd = !string.IsNullOrWhiteSpace(end);
        if (!hasStart && !hasEnd) return null;

        var dayName = OpeningSchedule.DayName(day);
        if (!hasStart || !hasEnd)
            throw new ArgumentException($"{dayName} : renseignez l'heure d'ouverture et l'heure de fermeture.");

        return new OpeningRange(day, ParseTime(dayName, start!), ParseTime(dayName, end!));
    }

    private static int ParseTime(string dayName, string text)
    {
        if (TimeOfDayText.TryParse(text, out var minutes)) return minutes;
        throw new ArgumentException($"{dayName} : l'heure « {text.Trim()} » n'est pas valide (exemples : 08:00, 8h30, 24:00).");
    }
}
