using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class TimeOfDayTextTests
{
    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(495, "08:15")]
    [InlineData(1080, "18:00")]
    [InlineData(1439, "23:59")]
    [InlineData(1440, "24:00")]
    public void Format_gives_hours_and_minutes(int minutes, string expected) =>
        Assert.Equal(expected, TimeOfDayText.Format(minutes));

    [Fact]
    public void Format_clamps_out_of_range_values()
    {
        Assert.Equal("00:00", TimeOfDayText.Format(-5));
        Assert.Equal("24:00", TimeOfDayText.Format(5000));
    }

    [Theory]
    [InlineData("8:30", 510)]
    [InlineData("08:30", 510)]
    [InlineData("8h30", 510)]
    [InlineData("8H30", 510)]
    [InlineData("8h", 480)]
    [InlineData(" 9:05 ", 545)]
    [InlineData("0:00", 0)]
    [InlineData("24:00", 1440)]
    [InlineData("23:59", 1439)]
    public void TryParse_accepts_common_ways_to_write_a_time(string text, int expected)
    {
        Assert.True(TimeOfDayText.TryParse(text, out var minutes));
        Assert.Equal(expected, minutes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("25:00")]
    [InlineData("24:01")]
    [InlineData("8:75")]
    [InlineData("8:5")]
    [InlineData("abc")]
    [InlineData("1:2:3")]
    [InlineData("-1:00")]
    [InlineData("8:30pm")]
    public void TryParse_refuses_anything_else(string? text)
    {
        Assert.False(TimeOfDayText.TryParse(text, out var minutes));
        Assert.Equal(0, minutes);
    }
}
