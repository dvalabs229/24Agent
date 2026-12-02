using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class PasswordResetThrottleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    private static readonly string Hash = new('a', PasswordResetThrottle.AddressHashLength);

    [Fact]
    public void A_new_throttle_remembers_the_hash_and_the_request_time()
    {
        var throttle = new PasswordResetThrottle(Hash, T0);

        Assert.Equal(Hash, throttle.AddressHash);
        Assert.Equal(T0, throttle.LastRequestedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    public void A_hash_of_the_wrong_length_is_refused(string hash)
    {
        Assert.Throws<ArgumentException>(() => new PasswordResetThrottle(hash, T0));
    }

    [Fact]
    public void A_hash_that_is_too_long_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new PasswordResetThrottle(new string('a', PasswordResetThrottle.AddressHashLength + 1), T0));
    }

    [Fact]
    public void The_time_is_stored_in_utc()
    {
        var local = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(1));

        var throttle = new PasswordResetThrottle(Hash, local);

        Assert.Equal(TimeSpan.Zero, throttle.LastRequestedAt.Offset);
        Assert.Equal(local, throttle.LastRequestedAt);
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(30, 30)]
    [InlineData(59, 1)]
    [InlineData(60, 0)]
    [InlineData(61, 0)]
    [InlineData(3600, 0)]
    public void The_remaining_cooldown_counts_down_to_zero_and_never_goes_negative(int elapsedSeconds, int expectedSeconds)
    {
        var throttle = new PasswordResetThrottle(Hash, T0);

        var remaining = throttle.RemainingCooldown(T0.AddSeconds(elapsedSeconds), Cooldown);

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), remaining);
    }

    [Fact]
    public void A_new_request_restarts_the_cooldown()
    {
        var throttle = new PasswordResetThrottle(Hash, T0);

        throttle.MarkRequested(T0.AddMinutes(5));

        Assert.Equal(T0.AddMinutes(5), throttle.LastRequestedAt);
        Assert.Equal(TimeSpan.FromSeconds(60), throttle.RemainingCooldown(T0.AddMinutes(5), Cooldown));
    }
}
