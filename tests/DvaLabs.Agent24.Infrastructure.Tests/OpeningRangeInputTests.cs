using DvaLabs.Agent24.Application.Common;
using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class OpeningRangeInputTests
{
    [Theory]
    [InlineData("08:00", "18:00", 480, 1080)]
    [InlineData("8h30", "12h", 510, 720)]
    [InlineData(" 8:00 ", " 24:00 ", 480, 1440)]
    public void Valid_times_give_a_range(string start, string end, int expectedStart, int expectedEnd)
    {
        var range = OpeningRangeInput.Parse(DayOfWeek.Tuesday, start, end);

        Assert.Equal(new OpeningRange(DayOfWeek.Tuesday, expectedStart, expectedEnd), range);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "  ")]
    public void Blank_row_is_ignored(string? start, string? end)
    {
        Assert.Null(OpeningRangeInput.Parse(DayOfWeek.Monday, start, end));
    }

    [Theory]
    [InlineData("08:00", "")]
    [InlineData(null, "18:00")]
    public void One_empty_field_is_refused_with_the_day_name(string? start, string? end)
    {
        var ex = Assert.Throws<ArgumentException>(() => OpeningRangeInput.Parse(DayOfWeek.Friday, start, end));

        Assert.Contains("Vendredi", ex.Message);
    }

    [Theory]
    [InlineData("25:00", "18:00")]
    [InlineData("08:00", "abc")]
    [InlineData("8:75", "18:00")]
    public void Unreadable_time_is_refused_with_the_day_and_the_text(string start, string end)
    {
        var ex = Assert.Throws<ArgumentException>(() => OpeningRangeInput.Parse(DayOfWeek.Sunday, start, end));

        Assert.Contains("Dimanche", ex.Message);
        Assert.Contains(start == "08:00" ? end : start, ex.Message);
    }

    [Fact]
    public void Order_is_not_checked_here_but_by_the_schedule()
    {
        // Fermeture avant ouverture : la lecture réussit, c'est OpeningSchedule qui refuse.
        var range = OpeningRangeInput.Parse(DayOfWeek.Monday, "18:00", "08:00");

        Assert.NotNull(range);
        Assert.Throws<ArgumentException>(() => new OpeningSchedule([range!.Value]));
    }
}
