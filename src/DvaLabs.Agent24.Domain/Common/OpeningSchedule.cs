namespace DvaLabs.Agent24.Domain.Common;

public enum OpeningState
{
    /// <summary>Aucun horaire saisi : on ne sait pas. L'agent ne doit dire ni « ouvert » ni « fermé ».</summary>
    Unknown = 0,
    Open = 1,
    Closed = 2
}

/// <summary>
/// Une plage d'ouverture d'un jour de la semaine, en minutes depuis minuit : début inclus, fin exclue (0 à 1440).
/// Une plage ne passe pas minuit : « ouvert de 18:00 à 02:00 » s'écrit 18:00–24:00 puis 00:00–02:00 le lendemain.
/// </summary>
public readonly record struct OpeningRange(DayOfWeek Day, int StartMinute, int EndMinute);

/// <summary>
/// Résultat de « est-ce ouvert maintenant ? ». <paramref name="LocalTime"/> est l'instant dans le fuseau de l'entreprise.
/// <paramref name="NextChangeAt"/> : fermeture (si ouvert, en fusionnant les plages qui se touchent à minuit) ou prochaine
/// ouverture (si fermé), avec le décalage horaire de l'entreprise ; null si inconnu ou ouvert en permanence.
/// </summary>
public sealed record OpeningStatus(OpeningState State, DateTimeOffset LocalTime, DateTimeOffset? NextChangeAt);

/// <summary>
/// Horaires hebdomadaires d'une entreprise. Calcul pur (aucun accès base, l'heure est fournie) : le modèle de langage
/// ne fait jamais ce calcul. Les messages d'erreur sont destinés à l'écran.
/// </summary>
public sealed class OpeningSchedule
{
    public const int MinutesPerDay = TimeOfDayText.MinutesPerDay;
    public const int MaxRangesPerDay = 4;

    private static readonly string[] DayNames =
        ["Dimanche", "Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi"];

    private readonly OpeningRange[][] _byDay; // indexé par (int)DayOfWeek, plages triées par début

    public OpeningSchedule(IEnumerable<OpeningRange> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);

        var all = ranges.ToList();
        foreach (var r in all)
            ValidateRange(r.Day, r.StartMinute, r.EndMinute);

        _byDay = new OpeningRange[7][];
        for (var d = 0; d < 7; d++)
        {
            var day = (DayOfWeek)d;
            var sorted = all.Where(r => r.Day == day).OrderBy(r => r.StartMinute).ThenBy(r => r.EndMinute).ToArray();

            if (sorted.Length > MaxRangesPerDay)
                throw new ArgumentException($"{DayName(day)} : {MaxRangesPerDay} plages au maximum.");

            for (var i = 1; i < sorted.Length; i++)
            {
                if (sorted[i - 1].EndMinute > sorted[i].StartMinute)
                    throw new ArgumentException(
                        $"{DayName(day)} : les plages {Describe(sorted[i - 1])} et {Describe(sorted[i])} se chevauchent.");
            }

            _byDay[d] = sorted;
        }
    }

    public static OpeningSchedule Empty => new([]);

    public bool IsEmpty => _byDay.All(d => d.Length == 0);

    /// <summary>Toutes les plages, du lundi au dimanche, triées par début.</summary>
    public IReadOnlyList<OpeningRange> Ranges =>
        MondayFirst().SelectMany(d => _byDay[(int)d]).ToList();

    /// <summary>Plages d'un jour, triées par début (liste vide : fermé ce jour-là).</summary>
    public IReadOnlyList<OpeningRange> RangesOn(DayOfWeek day) => _byDay[(int)day];

    public static IEnumerable<DayOfWeek> MondayFirst() =>
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    ];

    public static string DayName(DayOfWeek day) =>
        Enum.IsDefined(day) ? DayNames[(int)day] : "Jour inconnu";

    public static string Describe(OpeningRange range) =>
        $"{TimeOfDayText.Format(range.StartMinute)}–{TimeOfDayText.Format(range.EndMinute)}";

    /// <exception cref="ArgumentException">Plage invalide ; le message est destiné à l'écran.</exception>
    public static void ValidateRange(DayOfWeek day, int startMinute, int endMinute)
    {
        if (!Enum.IsDefined(day))
            throw new ArgumentException("Le jour de la semaine est invalide.");

        if (startMinute < 0 || endMinute > MinutesPerDay || startMinute > MinutesPerDay)
            throw new ArgumentException($"{DayName(day)} : les heures doivent être comprises entre 00:00 et 24:00.");

        if (startMinute >= endMinute)
            throw new ArgumentException(
                $"{DayName(day)} : l'heure de fermeture doit être après l'heure d'ouverture " +
                "(pour ouvrir après minuit, ajoutez une plage de 00:00 le jour suivant).");
    }

    /// <summary>
    /// Ouvert, fermé ou inconnu à <paramref name="instant"/>, avec l'heure locale du fuseau <paramref name="zone"/>
    /// (heure d'été comprise). Les secondes sont ignorées : à 18:00:30, la plage qui s'ouvre à 18:00 est ouverte.
    /// </summary>
    public OpeningStatus GetStatus(DateTimeOffset instant, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        var local = TimeZoneInfo.ConvertTime(instant, zone);
        if (IsEmpty)
            return new OpeningStatus(OpeningState.Unknown, local, null);

        var date = local.Date; // minuit local, sans fuseau attaché
        var minute = local.Hour * 60 + local.Minute;

        foreach (var range in _byDay[(int)date.DayOfWeek])
        {
            if (range.StartMinute <= minute && minute < range.EndMinute)
            {
                var closing = ClosingAt(date, range);
                return new OpeningStatus(OpeningState.Open, local, closing is { } c ? At(zone, c) : null);
            }
        }

        // Fermé : prochaine ouverture dans les 7 jours (le jour même d'abord, puis le même jour de la semaine suivante).
        for (var offset = 0; offset <= 7; offset++)
        {
            var day = date.AddDays(offset);
            foreach (var range in _byDay[(int)day.DayOfWeek])
            {
                if (offset == 0 && range.StartMinute <= minute) continue;
                return new OpeningStatus(OpeningState.Closed, local, At(zone, day.AddMinutes(range.StartMinute)));
            }
        }

        return new OpeningStatus(OpeningState.Closed, local, null);
    }

    /// <summary>
    /// Heure locale de fermeture d'une plage ouverte. Une plage qui finit à 24:00 est prolongée par une plage du lendemain
    /// qui commence à 00:00 (ouvert de 18:00 à 02:00). Null si l'entreprise est ouverte en permanence.
    /// </summary>
    private DateTime? ClosingAt(DateTime date, OpeningRange range)
    {
        var endDate = date;
        var end = range.EndMinute;

        for (var i = 0; i < 7 && end == MinutesPerDay; i++)
        {
            endDate = endDate.AddDays(1);
            var continuation = _byDay[(int)endDate.DayOfWeek].Where(r => r.StartMinute == 0).ToArray();
            if (continuation.Length == 0)
                return endDate; // la plage s'arrête à minuit

            end = continuation[0].EndMinute;
        }

        return end == MinutesPerDay ? null : endDate.AddMinutes(end);
    }

    /// <summary>Instant correspondant à une heure locale. Une heure qui n'existe pas (passage à l'heure d'été) est décalée d'une heure.</summary>
    private static DateTimeOffset At(TimeZoneInfo zone, DateTime local)
    {
        if (zone.IsInvalidTime(local))
            local = local.AddHours(1);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}
