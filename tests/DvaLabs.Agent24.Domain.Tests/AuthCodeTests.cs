using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class AuthCodeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Validity = TimeSpan.FromMinutes(15);
    private static readonly string Hash1 = new('a', AuthCode.CodeHashLength);
    private static readonly string Hash2 = new('b', AuthCode.CodeHashLength);

    private static AuthCode New(string? hash = null, DateTimeOffset? at = null) =>
        new(Guid.NewGuid(), AuthCodePurpose.Activation, hash ?? Hash1, at ?? T0, Validity);

    [Fact]
    public void A_new_code_is_active_unconsumed_and_valid_for_its_duration()
    {
        var code = New();

        Assert.Equal(0, code.Attempts);
        Assert.False(code.IsConsumed);
        Assert.Null(code.ConsumedAt);
        Assert.Equal(T0, code.LastSentAt);
        Assert.Equal(T0 + Validity, code.ExpiresAt);
        Assert.Equal(Hash1, code.CodeHash);
        Assert.Equal(AuthCodePurpose.Activation, code.Purpose);
    }

    [Fact]
    public void A_code_is_valid_until_the_exact_expiry_instant()
    {
        var code = New();

        Assert.False(code.IsExpired(T0));
        Assert.False(code.IsExpired(T0 + Validity - TimeSpan.FromSeconds(1)));
        Assert.True(code.IsExpired(T0 + Validity));
        Assert.True(code.IsExpired(T0 + Validity + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Times_are_stored_in_utc()
    {
        var code = New(at: new DateTimeOffset(2026, 11, 30, 11, 0, 0, TimeSpan.FromHours(1)));

        Assert.Equal(TimeSpan.Zero, code.LastSentAt.Offset);
        Assert.Equal(TimeSpan.Zero, code.ExpiresAt.Offset);
        Assert.Equal(T0, code.LastSentAt);
    }

    [Fact]
    public void Reissue_replaces_the_hash_resets_attempts_and_restarts_the_clock()
    {
        var code = New();
        var later = T0 + TimeSpan.FromMinutes(10);

        code.Reissue(Hash2, later, Validity);

        Assert.Equal(Hash2, code.CodeHash);
        Assert.Equal(0, code.Attempts);
        Assert.Null(code.ConsumedAt);
        Assert.Equal(later, code.LastSentAt);
        Assert.Equal(later + Validity, code.ExpiresAt);
    }

    [Fact]
    public void MarkConsumed_uses_the_code_once()
    {
        var code = New();

        code.MarkConsumed(T0 + TimeSpan.FromMinutes(1));

        Assert.True(code.IsConsumed);
        Assert.Equal(T0 + TimeSpan.FromMinutes(1), code.ConsumedAt);
        Assert.Throws<InvalidOperationException>(() => code.MarkConsumed(T0 + TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void A_consumed_code_becomes_active_again_only_by_reissue()
    {
        var code = New();
        code.MarkConsumed(T0);

        code.Reissue(Hash2, T0, Validity);

        Assert.False(code.IsConsumed);
    }

    [Theory]
    [InlineData(0, 5, false)]
    [InlineData(4, 5, false)]
    [InlineData(5, 5, true)]
    [InlineData(6, 5, true)]
    public void IsLocked_when_attempts_reach_the_maximum(int attempts, int max, bool expected)
    {
        var code = New();
        // Attempts n'a pas d'accesseur public : il est modifié par SQL côté base ; on simule via réflexion.
        typeof(AuthCode).GetProperty(nameof(AuthCode.Attempts))!.SetValue(code, attempts);

        Assert.Equal(expected, code.IsLocked(max));
    }

    [Fact]
    public void An_empty_user_is_refused()
    {
        Assert.Throws<ArgumentException>(() =>
            new AuthCode(Guid.Empty, AuthCodePurpose.Activation, Hash1, T0, Validity));
    }

    [Fact]
    public void An_unknown_purpose_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AuthCode(Guid.NewGuid(), (AuthCodePurpose)99, Hash1, T0, Validity));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("trop-court")]
    public void A_malformed_hash_is_refused(string hash)
    {
        Assert.Throws<ArgumentException>(() => New(hash));
    }

    [Fact]
    public void A_hash_of_the_wrong_length_is_refused_on_reissue_and_changes_nothing()
    {
        var code = New();

        Assert.Throws<ArgumentException>(() => code.Reissue("court", T0, Validity));

        Assert.Equal(Hash1, code.CodeHash);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_non_positive_validity_is_refused(int minutes)
    {
        var span = TimeSpan.FromMinutes(minutes);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AuthCode(Guid.NewGuid(), AuthCodePurpose.Activation, Hash1, T0, span));
        Assert.Throws<ArgumentOutOfRangeException>(() => New().Reissue(Hash2, T0, span));
    }
}
