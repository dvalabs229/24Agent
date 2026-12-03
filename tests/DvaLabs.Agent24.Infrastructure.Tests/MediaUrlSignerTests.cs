using System.Text.RegularExpressions;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Application.Media;
using DvaLabs.Agent24.Infrastructure.Media;
using DvaLabs.Agent24.Infrastructure.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Jetons de lecture des médias (LA-3b) : liés au tenant et à la clé, expirants, infalsifiables.</summary>
public sealed class MediaUrlSignerTests
{
    private const string Secret = "tests-only-media-secret-0123456789-abcdef";
    private static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly string KeyA = $"{TenantA:N}/2026/12/{new string('a', 32)}.png";
    private static readonly string KeyB = $"{TenantB:N}/2026/12/{new string('b', 32)}.png";

    private sealed class MutableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly MutableTime _time = new(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));

    private MediaUrlSigner Signer(string secret = Secret, int lifetimeSeconds = 300) =>
        new(MsOptions.Create(new MediaOptions { UrlSecret = secret, UrlLifetimeSeconds = lifetimeSeconds }), _time);

    // --- Nominal ---

    [Fact]
    public void A_token_carries_the_tenant_the_key_and_the_expiry()
    {
        var signer = Signer();

        var token = signer.CreateToken(TenantA, KeyA);

        Assert.True(signer.TryValidate(token, out var claims));
        Assert.Equal(TenantA, claims.TenantId);
        Assert.Equal(KeyA, claims.Key);
        Assert.Equal(_time.Now.AddSeconds(300), claims.ExpiresAt);
    }

    [Fact]
    public void A_token_is_url_safe_and_a_single_path_segment()
    {
        var token = Signer().CreateToken(TenantA, KeyA);

        Assert.Matches(new Regex(@"\A[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\z"), token);
        Assert.DoesNotContain(KeyA, token); // pas de clé en clair dans l'URL
    }

    [Fact]
    public void A_custom_lifetime_is_honoured()
    {
        var signer = Signer();

        var token = signer.CreateToken(TenantA, KeyA, TimeSpan.FromMinutes(10));

        Assert.True(signer.TryValidate(token, out var claims));
        Assert.Equal(_time.Now.AddMinutes(10), claims.ExpiresAt);
    }

    // --- Expiration ---

    [Fact]
    public void A_token_is_valid_until_its_expiry_and_refused_from_then_on()
    {
        var signer = Signer(lifetimeSeconds: 300);
        var token = signer.CreateToken(TenantA, KeyA);

        _time.Now = _time.Now.AddSeconds(299);
        Assert.True(signer.TryValidate(token, out _));

        _time.Now = _time.Now.AddSeconds(1);
        Assert.False(signer.TryValidate(token, out var claims));
        Assert.Equal(default(MediaTokenClaims), claims);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(3601)]
    public void A_lifetime_outside_the_limits_is_refused(int seconds)
    {
        var signer = Signer();

        Assert.Throws<ArgumentOutOfRangeException>(() => signer.CreateToken(TenantA, KeyA, TimeSpan.FromSeconds(seconds)));
    }

    // --- Falsification ---

    [Fact]
    public void A_modified_payload_is_refused()
    {
        var signer = Signer();
        var token = signer.CreateToken(TenantA, KeyA);

        Assert.False(signer.TryValidate(Mutate(token, index: 10), out _));
    }

    [Fact]
    public void A_modified_signature_is_refused()
    {
        var signer = Signer();
        var token = signer.CreateToken(TenantA, KeyA);
        var dot = token.IndexOf('.');

        Assert.False(signer.TryValidate(Mutate(token, index: dot + 5), out _));
    }

    [Fact]
    public void A_signature_cannot_be_moved_to_another_payload()
    {
        var signer = Signer();
        var tokenA = signer.CreateToken(TenantA, KeyA);
        var tokenB = signer.CreateToken(TenantB, KeyB);

        var payloadOfB = tokenB[..tokenB.IndexOf('.')];
        var signatureOfA = tokenA[(tokenA.IndexOf('.') + 1)..];

        Assert.False(signer.TryValidate(payloadOfB + "." + signatureOfA, out _));
    }

    [Fact]
    public void A_token_signed_with_another_secret_is_refused()
    {
        var foreign = Signer(secret: "another-secret-0123456789-abcdefghijklmnop").CreateToken(TenantA, KeyA);

        Assert.False(Signer().TryValidate(foreign, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("abc")]
    [InlineData("abc.")]
    [InlineData(".abc")]
    [InlineData("a.b.c")]
    [InlineData("!!!.???")]
    [InlineData("../../etc/passwd")]
    public void Garbage_is_refused_without_an_exception(string? token)
    {
        Assert.False(Signer().TryValidate(token, out _));
    }

    [Fact]
    public void An_oversized_token_is_refused()
    {
        Assert.False(Signer().TryValidate(new string('a', 5000) + "." + new string('b', 100), out _));
    }

    [Fact]
    public void A_truncated_token_is_refused()
    {
        var signer = Signer();
        var token = signer.CreateToken(TenantA, KeyA);

        Assert.False(signer.TryValidate(token[..^4], out _));
    }

    // --- Tenant ---

    [Fact]
    public void A_tenant_cannot_obtain_a_token_for_another_tenants_key()
    {
        var signer = Signer();

        Assert.Throws<ArgumentException>(() => signer.CreateToken(TenantB, KeyA));
        Assert.Throws<ArgumentException>(() => signer.CreateToken(TenantA, KeyB));
    }

    [Theory]
    [InlineData("../x.png")]
    [InlineData("")]
    [InlineData("11111111111111111111111111111111/2026/12/../../x.png")]
    public void A_token_cannot_be_created_for_a_malformed_key(string key)
    {
        Assert.Throws<ArgumentException>(() => Signer().CreateToken(TenantA, key));
    }

    [Fact]
    public void Each_token_is_bound_to_its_own_tenant_and_key()
    {
        var signer = Signer();

        Assert.True(signer.TryValidate(signer.CreateToken(TenantA, KeyA), out var a));
        Assert.True(signer.TryValidate(signer.CreateToken(TenantB, KeyB), out var b));

        Assert.Equal((TenantA, KeyA), (a.TenantId, a.Key));
        Assert.Equal((TenantB, KeyB), (b.TenantId, b.Key));
    }

    // --- Secret ---

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("trop-court")]
    public void A_missing_or_short_secret_refuses_to_start(string secret)
    {
        Assert.Throws<InvalidOperationException>(() => Signer(secret));
    }

    /// <summary>Remplace le caractère à l'index par un autre caractère base64url, quel que soit l'original.</summary>
    private static string Mutate(string token, int index)
    {
        var chars = token.ToCharArray();
        chars[index] = chars[index] == 'A' ? 'B' : 'A';
        return new string(chars);
    }
}
