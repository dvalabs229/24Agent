using DvaLabs.Agent24.Application.Common;
using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class LocalTimeFormatTests
{
    private static readonly TimeZoneInfo Lagos = CompanyTimeZones.Resolve("Africa/Lagos"); // UTC+1, sans heure d'été
    private static readonly TimeZoneInfo Paris = CompanyTimeZones.Resolve("Europe/Paris");

    private static DateTimeOffset Utc(int month, int day, int hour, int minute) =>
        new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void Today_shows_only_the_time_in_the_company_zone()
    {
        var text = LocalTimeFormat.Format(Utc(11, 29, 13, 5), Lagos, now: Utc(11, 29, 20, 0));
        Assert.Equal("14:05", text);
    }

    [Fact]
    public void Another_day_shows_date_and_time()
    {
        var text = LocalTimeFormat.Format(Utc(11, 28, 13, 5), Lagos, now: Utc(11, 29, 20, 0));
        Assert.Equal("28/11 14:05", text);
    }

    [Fact]
    public void Today_is_judged_in_the_company_zone_not_in_utc()
    {
        // 23:30 UTC le 29 = 00:30 le 30 à Lagos : « aujourd'hui » à Lagos est déjà le 30.
        var now = Utc(11, 29, 23, 30);

        Assert.Equal("29/11 23:30", LocalTimeFormat.Format(Utc(11, 29, 22, 30), Lagos, now));
        Assert.Equal("00:15", LocalTimeFormat.Format(Utc(11, 29, 23, 15), Lagos, now));
    }

    [Fact]
    public void Daylight_saving_time_is_applied()
    {
        // En juillet, Paris est à UTC+2.
        Assert.Equal("14:00", LocalTimeFormat.Format(Utc(7, 1, 12, 0), Paris, now: Utc(7, 1, 12, 30)));
        // En novembre, UTC+1.
        Assert.Equal("13:00", LocalTimeFormat.Format(Utc(11, 29, 12, 0), Paris, now: Utc(11, 29, 12, 30)));
    }
}
