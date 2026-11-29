using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class InboundEventTests
{
    private static InboundEvent New(string externalId = "3EB0AAA", DateTimeOffset? at = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Message", externalId, "{}", at ?? DateTimeOffset.UtcNow);

    [Fact]
    public void New_event_is_not_processed()
    {
        Assert.False(New().IsProcessed);
    }

    [Fact]
    public void MarkProcessed_sets_the_processing_date()
    {
        var e = New();

        e.MarkProcessed(DateTimeOffset.UtcNow);

        Assert.True(e.IsProcessed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_external_id_is_rejected(string externalId)
    {
        Assert.Throws<ArgumentException>(() => New(externalId));
    }

    [Fact]
    public void Dates_are_normalised_to_utc()
    {
        var local = new DateTimeOffset(2026, 11, 28, 19, 30, 0, TimeSpan.FromHours(1));

        var e = New(at: local);

        Assert.Equal(TimeSpan.Zero, e.ReceivedAt.Offset);
        Assert.Equal(local.UtcDateTime, e.ReceivedAt.UtcDateTime);
    }

    [Fact]
    public void RecordFailure_counts_attempts_and_keeps_the_event_pending_below_the_limit()
    {
        var e = New();

        e.RecordFailure("TimeoutException", DateTimeOffset.UtcNow, maxAttempts: 3);
        e.RecordFailure("TimeoutException", DateTimeOffset.UtcNow, maxAttempts: 3);

        Assert.Equal(2, e.Attempts);
        Assert.Equal("TimeoutException", e.LastError);
        Assert.False(e.IsProcessed);
    }

    [Fact]
    public void RecordFailure_gives_up_at_the_limit()
    {
        var e = New();

        e.RecordFailure("TimeoutException", DateTimeOffset.UtcNow, maxAttempts: 2);
        e.RecordFailure("TimeoutException", DateTimeOffset.UtcNow, maxAttempts: 2);

        Assert.True(e.IsProcessed);
        Assert.Equal("TimeoutException", e.LastError);
    }
}
