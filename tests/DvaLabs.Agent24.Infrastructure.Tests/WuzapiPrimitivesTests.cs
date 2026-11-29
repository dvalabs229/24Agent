using System.Text;
using DvaLabs.Agent24.Infrastructure.Wuzapi;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class WuzapiSignatureTests
{
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"type":"Message"}""");

    [Fact]
    public void A_correct_signature_is_accepted()
    {
        var signature = WuzapiSignature.Compute("k", Body);

        Assert.True(WuzapiSignature.IsValid("k", Body, signature));
    }

    [Fact]
    public void Hex_case_does_not_matter()
    {
        var signature = WuzapiSignature.Compute("k", Body).ToUpperInvariant();

        Assert.True(WuzapiSignature.IsValid("k", Body, signature));
    }

    [Fact]
    public void A_wrong_key_is_rejected()
    {
        var signature = WuzapiSignature.Compute("autre-cle", Body);

        Assert.False(WuzapiSignature.IsValid("k", Body, signature));
    }

    [Fact]
    public void A_tampered_body_is_rejected()
    {
        var signature = WuzapiSignature.Compute("k", Body);
        var tampered = Encoding.UTF8.GetBytes("""{"type":"Other"}""");

        Assert.False(WuzapiSignature.IsValid("k", tampered, signature));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas-du-hex")]
    public void A_missing_or_malformed_signature_is_rejected(string? header)
    {
        Assert.False(WuzapiSignature.IsValid("k", Body, header));
    }
}

public class WuzapiInstanceKeysTests
{
    [Fact]
    public void Token_and_hmac_key_are_stable_and_different()
    {
        var keys = new WuzapiInstanceKeys(WuzapiTestSupport.Options());
        var name = WuzapiInstanceKeys.InstanceName(Guid.NewGuid());

        Assert.Equal(keys.TokenFor(name), keys.TokenFor(name));
        Assert.NotEqual(keys.TokenFor(name), keys.HmacKeyFor(name));
        Assert.True(keys.HmacKeyFor(name).Length >= 32); // minimum exigé par Wuzapi
    }

    [Fact]
    public void Two_channels_never_share_keys()
    {
        var keys = new WuzapiInstanceKeys(WuzapiTestSupport.Options());

        var a = WuzapiInstanceKeys.InstanceName(Guid.NewGuid());
        var b = WuzapiInstanceKeys.InstanceName(Guid.NewGuid());

        Assert.NotEqual(keys.TokenFor(a), keys.TokenFor(b));
        Assert.NotEqual(keys.HmacKeyFor(a), keys.HmacKeyFor(b));
    }

    [Fact]
    public void A_short_secret_is_refused()
    {
        var keys = new WuzapiInstanceKeys(WuzapiTestSupport.Options(o => o.InstanceSecret = "trop-court"));

        Assert.Throws<InvalidOperationException>(() => keys.TokenFor("a24-x"));
    }
}

public class SendRateLimiterTests
{
    [Fact]
    public void Sends_beyond_the_per_minute_cap_are_refused()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var limiter = new SendRateLimiter(WuzapiTestSupport.Options(o => o.MaxSendsPerMinute = 2), clock);

        Assert.True(limiter.TryAcquire("canal"));
        Assert.True(limiter.TryAcquire("canal"));
        Assert.False(limiter.TryAcquire("canal"));
    }

    [Fact]
    public void The_window_slides_after_a_minute()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var limiter = new SendRateLimiter(WuzapiTestSupport.Options(o => o.MaxSendsPerMinute = 1), clock);
        Assert.True(limiter.TryAcquire("canal"));
        Assert.False(limiter.TryAcquire("canal"));

        clock.Advance(TimeSpan.FromSeconds(61));

        Assert.True(limiter.TryAcquire("canal"));
    }

    [Fact]
    public void Each_channel_has_its_own_budget()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var limiter = new SendRateLimiter(WuzapiTestSupport.Options(o => o.MaxSendsPerMinute = 1), clock);

        Assert.True(limiter.TryAcquire("canal-a"));
        Assert.True(limiter.TryAcquire("canal-b"));
    }
}

public class WuzapiResponseTests
{
    [Fact]
    public void The_usual_envelope_is_a_success()
    {
        var response = WuzapiResponse.Parse(System.Net.HttpStatusCode.OK, WuzapiTestSupport.Ok("{\"connected\":true}"));

        Assert.True(response.Success);
        Assert.NotNull(response.Data);
    }

    [Fact]
    public void A_200_without_envelope_is_a_success()
    {
        // Cas réel : POST /session/hmac/config
        var response = WuzapiResponse.Parse(System.Net.HttpStatusCode.OK, WuzapiTestSupport.HmacSavedBody);

        Assert.True(response.Success);
        Assert.Null(response.Error);
        response.EnsureSuccess(); // ne lève pas
    }

    [Fact]
    public void An_explicit_success_false_is_a_failure_even_with_a_200()
    {
        var response = WuzapiResponse.Parse(System.Net.HttpStatusCode.OK, "{\"success\":false,\"error\":\"boom\"}");

        Assert.False(response.Success);
        var ex = Assert.Throws<WuzapiException>(() => { response.EnsureSuccess(); });
        Assert.Equal("boom", ex.Message);
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.Unauthorized)]
    [InlineData(System.Net.HttpStatusCode.BadRequest)]
    [InlineData(System.Net.HttpStatusCode.InternalServerError)]
    public void Error_statuses_are_failures_even_without_a_success_field(System.Net.HttpStatusCode status)
    {
        var response = WuzapiResponse.Parse(status, "{\"Details\":\"quelque chose\"}");

        Assert.False(response.Success);
    }

    [Fact]
    public void A_non_json_body_follows_the_status()
    {
        Assert.True(WuzapiResponse.Parse(System.Net.HttpStatusCode.OK, "OK").Success);
        Assert.False(WuzapiResponse.Parse(System.Net.HttpStatusCode.BadGateway, "Bad Gateway").Success);
    }
}
