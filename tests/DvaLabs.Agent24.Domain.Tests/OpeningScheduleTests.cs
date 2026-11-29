using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class OpeningScheduleTests
{
    private static readonly TimeZoneInfo Lagos = TimeZoneInfo.FindSystemTimeZoneById("Africa/Lagos");   // UTC+1, sans heure d'été
    private static readonly TimeZoneInfo Nairobi = TimeZoneInfo.FindSystemTimeZoneById("Africa/Nairobi"); // UTC+3
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    private static readonly DateTime Monday = new(2026, 11, 30); // un lundi

    private static int M(string time)
    {
        Assert.True(TimeOfDayText.TryParse(time, out var minutes), $"Heure de test invalide : {time}");
        return minutes;
    }

    private static OpeningRange R(DayOfWeek day, string from, string to) => new(day, M(from), M(to));

    /// <summary>Instant à Lagos (UTC+1) : <paramref name="dayOffset"/> jours après le lundi 30/11/2026.</summary>
    private static DateTimeOffset InLagos(int dayOffset, string time) =>
        new(Monday.AddDays(dayOffset).AddMinutes(M(time)), TimeSpan.FromHours(1));

    private static OpeningSchedule EveryDay(string from, string to) =>
        new(Enum.GetValues<DayOfWeek>().Select(d => R(d, from, to)));

    // ---- Calcul ----------------------------------------------------------------------------------------

    [Fact]
    public void Without_any_hours_the_status_is_unknown()
    {
        var status = OpeningSchedule.Empty.GetStatus(InLagos(0, "10:00"), Lagos);

        Assert.Equal(OpeningState.Unknown, status.State);
        Assert.Null(status.NextChangeAt);
        Assert.True(OpeningSchedule.Empty.IsEmpty);
    }

    [Fact]
    public void Open_inside_a_range_with_start_included_and_end_excluded()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "12:00"), R(DayOfWeek.Monday, "14:00", "18:00")]);

        Assert.Equal(OpeningState.Closed, schedule.GetStatus(InLagos(0, "07:59"), Lagos).State);
        Assert.Equal(OpeningState.Open, schedule.GetStatus(InLagos(0, "08:00"), Lagos).State);
        Assert.Equal(OpeningState.Open, schedule.GetStatus(InLagos(0, "11:59"), Lagos).State);
        Assert.Equal(OpeningState.Closed, schedule.GetStatus(InLagos(0, "12:00"), Lagos).State);
        Assert.Equal(OpeningState.Open, schedule.GetStatus(InLagos(0, "14:00"), Lagos).State);
        Assert.Equal(OpeningState.Closed, schedule.GetStatus(InLagos(0, "18:00"), Lagos).State);
    }

    [Fact]
    public void Seconds_are_ignored()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "12:00")]);

        Assert.Equal(OpeningState.Open, schedule.GetStatus(InLagos(0, "11:59").AddSeconds(59), Lagos).State);
        Assert.Equal(OpeningState.Closed, schedule.GetStatus(InLagos(0, "12:00").AddSeconds(1), Lagos).State);
    }

    [Fact]
    public void When_open_the_next_change_is_the_closing_of_the_current_range()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "12:00"), R(DayOfWeek.Monday, "14:00", "18:00")]);

        var status = schedule.GetStatus(InLagos(0, "09:30"), Lagos);

        Assert.Equal<DateTimeOffset?>(InLagos(0, "12:00"), status.NextChangeAt);
    }

    [Fact]
    public void When_closed_between_two_ranges_the_next_change_is_the_next_opening_the_same_day()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "12:00"), R(DayOfWeek.Monday, "14:00", "18:00")]);

        var status = schedule.GetStatus(InLagos(0, "13:00"), Lagos);

        Assert.Equal(OpeningState.Closed, status.State);
        Assert.Equal<DateTimeOffset?>(InLagos(0, "14:00"), status.NextChangeAt);
    }

    [Fact]
    public void When_closed_for_the_day_the_next_opening_is_the_next_open_day()
    {
        // Ouvert le lundi et le mercredi seulement.
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "18:00"), R(DayOfWeek.Wednesday, "09:00", "17:00")]);

        var mondayEvening = schedule.GetStatus(InLagos(0, "19:00"), Lagos);
        var tuesday = schedule.GetStatus(InLagos(1, "10:00"), Lagos);
        var wednesdayEvening = schedule.GetStatus(InLagos(2, "18:00"), Lagos);

        Assert.Equal<DateTimeOffset?>(InLagos(2, "09:00"), mondayEvening.NextChangeAt);
        Assert.Equal<DateTimeOffset?>(InLagos(2, "09:00"), tuesday.NextChangeAt);
        Assert.Equal<DateTimeOffset?>(InLagos(7, "08:00"), wednesdayEvening.NextChangeAt); // lundi suivant
    }

    [Fact]
    public void After_the_last_range_of_the_only_open_day_the_next_opening_is_next_week()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "12:00")]);

        var status = schedule.GetStatus(InLagos(0, "12:00"), Lagos);

        Assert.Equal(OpeningState.Closed, status.State);
        Assert.Equal<DateTimeOffset?>(InLagos(7, "08:00"), status.NextChangeAt);
    }

    [Fact]
    public void A_range_ending_at_midnight_continues_into_a_range_starting_at_midnight()
    {
        // Ouvert le vendredi de 18:00 à 24:00 puis le samedi de 00:00 à 02:00 : une seule période, fermeture à 02:00.
        var schedule = new OpeningSchedule([R(DayOfWeek.Friday, "18:00", "24:00"), R(DayOfWeek.Saturday, "00:00", "02:00")]);

        var friday = schedule.GetStatus(InLagos(4, "23:30"), Lagos);
        var saturday = schedule.GetStatus(InLagos(5, "01:00"), Lagos);
        var closed = schedule.GetStatus(InLagos(5, "02:00"), Lagos);

        Assert.Equal(OpeningState.Open, friday.State);
        Assert.Equal<DateTimeOffset?>(InLagos(5, "02:00"), friday.NextChangeAt);
        Assert.Equal(OpeningState.Open, saturday.State);
        Assert.Equal<DateTimeOffset?>(InLagos(5, "02:00"), saturday.NextChangeAt);
        Assert.Equal(OpeningState.Closed, closed.State);
        Assert.Equal<DateTimeOffset?>(InLagos(11, "18:00"), closed.NextChangeAt); // vendredi suivant
    }

    [Fact]
    public void A_range_ending_at_midnight_closes_at_midnight_when_the_next_day_does_not_start_at_midnight()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "24:00"), R(DayOfWeek.Tuesday, "01:00", "03:00")]);

        var status = schedule.GetStatus(InLagos(0, "23:00"), Lagos);

        Assert.Equal(OpeningState.Open, status.State);
        Assert.Equal<DateTimeOffset?>(InLagos(1, "00:00"), status.NextChangeAt);
    }

    [Fact]
    public void Open_around_the_clock_never_closes()
    {
        var status = EveryDay("00:00", "24:00").GetStatus(InLagos(3, "15:00"), Lagos);

        Assert.Equal(OpeningState.Open, status.State);
        Assert.Null(status.NextChangeAt);
    }

    [Fact]
    public void The_company_time_zone_decides_not_the_server()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "09:00")]);
        var instant = new DateTimeOffset(2026, 11, 30, 7, 30, 0, TimeSpan.Zero); // 08:30 à Lagos, 10:30 à Nairobi

        var inLagos = schedule.GetStatus(instant, Lagos);
        var inNairobi = schedule.GetStatus(instant, Nairobi);

        Assert.Equal(OpeningState.Open, inLagos.State);
        Assert.Equal(8, inLagos.LocalTime.Hour);
        Assert.Equal(OpeningState.Closed, inNairobi.State);
        Assert.Equal(10, inNairobi.LocalTime.Hour);
    }

    [Fact]
    public void Daylight_saving_time_changes_the_offset_of_the_next_change()
    {
        // Passage à l'heure d'été à Paris : dimanche 28/03/2027 à 01:00 UTC.
        var schedule = EveryDay("08:00", "20:00");

        var saturdayWinter = schedule.GetStatus(new DateTimeOffset(2027, 3, 27, 18, 30, 0, TimeSpan.Zero), Paris);   // 19:30 UTC+1
        var sundaySummer = schedule.GetStatus(new DateTimeOffset(2027, 3, 28, 17, 30, 0, TimeSpan.Zero), Paris);     // 19:30 UTC+2
        var sundayEvening = schedule.GetStatus(new DateTimeOffset(2027, 3, 28, 18, 30, 0, TimeSpan.Zero), Paris);    // 20:30 UTC+2

        Assert.Equal(OpeningState.Open, saturdayWinter.State);
        Assert.Equal<DateTimeOffset?>(new DateTimeOffset(2027, 3, 27, 19, 0, 0, TimeSpan.Zero), saturdayWinter.NextChangeAt);
        Assert.Equal(TimeSpan.FromHours(1), saturdayWinter.NextChangeAt!.Value.Offset);

        Assert.Equal(OpeningState.Open, sundaySummer.State);
        Assert.Equal<DateTimeOffset?>(new DateTimeOffset(2027, 3, 28, 18, 0, 0, TimeSpan.Zero), sundaySummer.NextChangeAt);
        Assert.Equal(TimeSpan.FromHours(2), sundaySummer.NextChangeAt!.Value.Offset);

        Assert.Equal(OpeningState.Closed, sundayEvening.State);
        Assert.Equal<DateTimeOffset?>(new DateTimeOffset(2027, 3, 29, 6, 0, 0, TimeSpan.Zero), sundayEvening.NextChangeAt); // lundi 08:00 UTC+2
    }

    [Fact]
    public void An_opening_time_that_does_not_exist_on_the_daylight_saving_day_is_moved_one_hour_later()
    {
        // Dimanche 28/03/2027 à Paris, 02:30 n'existe pas (02:00 devient 03:00) : ouverture à 03:30 (UTC+2) = 01:30 UTC.
        var schedule = new OpeningSchedule([R(DayOfWeek.Sunday, "02:30", "10:00")]);

        var status = schedule.GetStatus(new DateTimeOffset(2027, 3, 27, 12, 0, 0, TimeSpan.Zero), Paris);

        Assert.Equal(OpeningState.Closed, status.State);
        Assert.Equal<DateTimeOffset?>(new DateTimeOffset(2027, 3, 28, 1, 30, 0, TimeSpan.Zero), status.NextChangeAt);
    }

    // ---- Validation ------------------------------------------------------------------------------------

    [Theory]
    [InlineData("12:00", "12:00")]
    [InlineData("18:00", "08:00")]
    public void A_range_must_end_after_it_starts(string from, string to)
    {
        var ex = Assert.Throws<ArgumentException>(() => new OpeningSchedule([R(DayOfWeek.Tuesday, from, to)]));

        Assert.Contains("Mardi", ex.Message);
    }

    [Theory]
    [InlineData(-1, 600)]
    [InlineData(600, 1441)]
    [InlineData(1441, 1442)]
    public void Hours_must_stay_between_midnight_and_24h(int start, int end)
    {
        Assert.Throws<ArgumentException>(() => new OpeningSchedule([new OpeningRange(DayOfWeek.Monday, start, end)]));
    }

    [Fact]
    public void A_day_of_the_week_must_exist()
    {
        Assert.Throws<ArgumentException>(() => new OpeningSchedule([new OpeningRange((DayOfWeek)42, 480, 720)]));
    }

    [Fact]
    public void Overlapping_ranges_are_refused_with_a_message_for_the_screen()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "12:00"), R(DayOfWeek.Monday, "11:00", "14:00")]));

        Assert.Contains("Lundi", ex.Message);
        Assert.Contains("chevauchent", ex.Message);
        Assert.Contains("08:00–12:00", ex.Message);
        Assert.Contains("11:00–14:00", ex.Message);
    }

    [Fact]
    public void Ranges_that_touch_are_allowed()
    {
        var schedule = new OpeningSchedule([R(DayOfWeek.Monday, "08:00", "12:00"), R(DayOfWeek.Monday, "12:00", "14:00")]);

        Assert.Equal(2, schedule.RangesOn(DayOfWeek.Monday).Count);
    }

    [Fact]
    public void At_most_four_ranges_per_day()
    {
        var five = new[]
        {
            R(DayOfWeek.Friday, "00:00", "01:00"), R(DayOfWeek.Friday, "02:00", "03:00"), R(DayOfWeek.Friday, "04:00", "05:00"),
            R(DayOfWeek.Friday, "06:00", "07:00"), R(DayOfWeek.Friday, "08:00", "09:00")
        };

        var ex = Assert.Throws<ArgumentException>(() => new OpeningSchedule(five));
        Assert.Contains("Vendredi", ex.Message);

        Assert.Equal(4, new OpeningSchedule(five.Take(4)).RangesOn(DayOfWeek.Friday).Count);
    }

    [Fact]
    public void Ranges_come_back_monday_first_and_sorted_by_start()
    {
        var schedule = new OpeningSchedule(
        [
            R(DayOfWeek.Sunday, "10:00", "12:00"),
            R(DayOfWeek.Monday, "14:00", "18:00"),
            R(DayOfWeek.Monday, "08:00", "12:00")
        ]);

        var ranges = schedule.Ranges;

        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Monday, DayOfWeek.Sunday], ranges.Select(r => r.Day).ToList());
        Assert.Equal(M("08:00"), ranges[0].StartMinute);
        Assert.Equal(M("14:00"), ranges[1].StartMinute);
    }

    [Fact]
    public void Day_names_are_in_french()
    {
        Assert.Equal("Lundi", OpeningSchedule.DayName(DayOfWeek.Monday));
        Assert.Equal("Dimanche", OpeningSchedule.DayName(DayOfWeek.Sunday));
        Assert.Equal("Samedi", OpeningSchedule.DayName(DayOfWeek.Saturday));
    }
}
