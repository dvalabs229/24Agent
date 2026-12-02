using DvaLabs.Agent24.Application.Auth;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Délai de renvoi du code (A3.4) : calcul du temps restant et textes affichés.</summary>
public sealed class ActivationCountdownTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Remaining_is_the_time_left_before_the_resend_is_possible()
    {
        Assert.Equal(TimeSpan.FromSeconds(42), ActivationCountdown.Remaining(Now.AddSeconds(42), Now));
    }

    [Fact]
    public void Remaining_is_zero_without_a_date()
    {
        Assert.Equal(TimeSpan.Zero, ActivationCountdown.Remaining(null, Now));
    }

    [Fact]
    public void Remaining_is_zero_at_the_exact_end_and_after_it_never_negative()
    {
        Assert.Equal(TimeSpan.Zero, ActivationCountdown.Remaining(Now, Now));
        Assert.Equal(TimeSpan.Zero, ActivationCountdown.Remaining(Now.AddSeconds(-30), Now));
    }

    [Theory]
    [InlineData(42, "0:42")]
    [InlineData(60, "1:00")]
    [InlineData(9, "0:09")]
    [InlineData(0, "0:00")]
    [InlineData(-5, "0:00")]
    [InlineData(3599, "59:59")]
    public void Format_shows_minutes_and_two_digit_seconds(int seconds, string expected)
    {
        Assert.Equal(expected, ActivationCountdown.Format(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Format_rounds_up_so_the_button_never_re_enables_early()
    {
        Assert.Equal("0:42", ActivationCountdown.Format(TimeSpan.FromSeconds(41.2)));
        Assert.Equal("0:01", ActivationCountdown.Format(TimeSpan.FromMilliseconds(1)));
    }

    [Theory]
    [InlineData(0.2, "1 seconde")]
    [InlineData(1.0, "1 seconde")]
    [InlineData(45.0, "45 secondes")]
    [InlineData(59.5, "1 minute")]
    [InlineData(60.0, "1 minute")]
    [InlineData(61.0, "2 minutes")]
    [InlineData(240.0, "4 minutes")]
    [InlineData(241.0, "5 minutes")]
    public void Describe_gives_a_french_wait_that_is_never_too_short(double seconds, string expected)
    {
        Assert.Equal(expected, ActivationCountdown.Describe(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Describe_never_says_zero_seconds()
    {
        Assert.Equal("1 seconde", ActivationCountdown.Describe(TimeSpan.Zero));
        Assert.Equal("1 seconde", ActivationCountdown.Describe(TimeSpan.FromSeconds(-3)));
    }

    [Fact]
    public void ToIso_is_utc_with_three_decimals_whatever_the_offset()
    {
        var local = new DateTimeOffset(2026, 12, 2, 11, 0, 42, 123, TimeSpan.FromHours(1));

        Assert.Equal("2026-12-02T10:00:42.123Z", ActivationCountdown.ToIso(local));
    }
}
