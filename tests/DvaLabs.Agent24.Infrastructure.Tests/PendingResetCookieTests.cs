using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Cookie du parcours « mot de passe oublié » (A4.2a) : usage « réinitialisation » de PendingActivation.</summary>
public sealed class PendingResetCookieTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private const string Email = "fatou@boutique-demo.com";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly EphemeralDataProtectionProvider _keys = new();

    private PendingActivation Create(HttpContext? http, bool development = false, IDataProtectionProvider? keys = null) =>
        new(keys ?? _keys, new HttpContextAccessor { HttpContext = http }, _clock, new Env(development));

    private static DefaultHttpContext Request(string? cookieValue)
    {
        var next = new DefaultHttpContext();
        if (cookieValue is not null)
            next.Request.Headers.Cookie = $"{PendingActivation.ResetCookieName}={cookieValue}";
        return next;
    }

    /// <summary>Démarre la demande puis rejoue le cookie reçu dans une nouvelle requête (comme le navigateur).</summary>
    private (SetCookieHeaderValue Cookie, DefaultHttpContext Next) StartAndReplay(string email = Email, DateTimeOffset? requestedAt = null)
    {
        var response = new DefaultHttpContext();
        response.Request.Scheme = "https";
        Create(response).StartReset(email, requestedAt ?? T0);

        var cookie = SetCookieHeaderValue.Parse(response.Response.Headers.SetCookie.ToString());
        return (cookie, Request(cookie.Value.ToString()));
    }

    [Fact]
    public void A_started_request_is_found_again_with_its_address_and_instant()
    {
        var (_, next) = StartAndReplay(requestedAt: T0.AddSeconds(-12));

        var pending = Create(next).CurrentReset();

        Assert.NotNull(pending);
        Assert.Equal(Email, pending.Email);
        Assert.Equal(T0.AddSeconds(-12), pending.RequestedAt);
    }

    [Fact]
    public void The_cookie_is_http_only_scoped_to_forgot_password_lax_and_lasts_30_minutes()
    {
        var (cookie, _) = StartAndReplay();

        Assert.Equal(PendingActivation.ResetCookieName, cookie.Name.ToString());
        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);
        Assert.Equal("/forgot-password", cookie.Path.ToString());
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal(TimeSpan.FromMinutes(30), cookie.MaxAge);
    }

    [Fact]
    public void The_cookie_value_does_not_reveal_the_address()
    {
        var (cookie, _) = StartAndReplay();
        var value = cookie.Value.ToString();

        Assert.DoesNotContain("fatou", value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", value);
    }

    [Fact]
    public void An_address_containing_a_pipe_survives_the_round_trip()
    {
        var (_, next) = StartAndReplay("a|b@exemple.com");

        Assert.Equal("a|b@exemple.com", Create(next).CurrentReset()?.Email);
    }

    [Fact]
    public void The_request_is_still_valid_just_before_30_minutes_and_expires_after()
    {
        var (_, next) = StartAndReplay();

        _clock.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(59));
        Assert.NotNull(Create(next).CurrentReset());

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(Create(next).CurrentReset());
    }

    [Fact]
    public void Without_a_cookie_or_an_http_context_there_is_no_request()
    {
        Assert.Null(Create(Request(null)).CurrentReset());
        Assert.Null(Create(null).CurrentReset());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Starting_without_an_address_fails(string? email)
    {
        var http = new DefaultHttpContext();
        Assert.Throws<ArgumentException>(() => Create(http).StartReset(email!, T0));
    }

    [Fact]
    public void Starting_with_an_address_that_is_too_long_fails()
    {
        var http = new DefaultHttpContext();
        var tooLong = new string('a', PendingActivation.ResetEmailMaxLength) + "@x.com";

        Assert.Throws<ArgumentException>(() => Create(http).StartReset(tooLong, T0));
    }

    [Fact]
    public void Starting_without_an_http_context_fails_loudly()
    {
        Assert.Throws<InvalidOperationException>(() => Create(null).StartReset(Email, T0));
    }

    [Theory]
    [InlineData("n-importe-quoi")]
    [InlineData("1764669600000|1764671400|fatou@boutique-demo.com")] // charge utile en clair : jamais acceptée
    public void A_cookie_that_is_not_protected_is_ignored(string value)
    {
        Assert.Null(Create(Request(value)).CurrentReset());
    }

    [Fact]
    public void A_tampered_cookie_is_ignored()
    {
        var (cookie, _) = StartAndReplay();
        var value = cookie.Value.ToString();
        var middle = value.Length / 2;
        var tampered = value[..middle] + (value[middle] == 'A' ? 'B' : 'A') + value[(middle + 1)..];

        Assert.Null(Create(Request(tampered)).CurrentReset());
    }

    [Fact]
    public void A_cookie_that_is_too_long_is_ignored()
    {
        Assert.Null(Create(Request(new string('A', 5000))).CurrentReset());
    }

    [Fact]
    public void A_cookie_protected_with_other_keys_is_ignored()
    {
        var (_, next) = StartAndReplay();

        Assert.Null(Create(next, keys: new EphemeralDataProtectionProvider()).CurrentReset());
    }

    [Fact]
    public void An_activation_value_is_not_accepted_as_a_reset_cookie_and_the_reverse()
    {
        // Finalités Data Protection distinctes : un usage ne se rejoue pas comme l'autre.
        var activation = _keys.CreateProtector(PendingActivation.Purpose)
            .Protect($"{T0.ToUnixTimeMilliseconds()}|{T0.AddMinutes(30).ToUnixTimeSeconds()}|{Email}");
        Assert.Null(Create(Request(activation)).CurrentReset());

        var (cookie, _) = StartAndReplay();
        var asActivation = new DefaultHttpContext();
        asActivation.Request.Headers.Cookie = $"{PendingActivation.CookieName}={cookie.Value}";
        Assert.Null(Create(asActivation).Current());
    }

    [Fact]
    public void A_protected_payload_with_an_unexpected_shape_is_ignored()
    {
        var protector = _keys.CreateProtector(PendingActivation.ResetPurpose);
        var requested = T0.ToUnixTimeMilliseconds();
        var expiry = T0.AddMinutes(30).ToUnixTimeSeconds();

        Assert.Null(Create(Request(protector.Protect($"abc|{expiry}|{Email}"))).CurrentReset());
        Assert.Null(Create(Request(protector.Protect($"{requested}|abc|{Email}"))).CurrentReset());
        Assert.Null(Create(Request(protector.Protect($"{requested}|{expiry}"))).CurrentReset());
        Assert.Null(Create(Request(protector.Protect($"{requested}|{expiry}| "))).CurrentReset());
        Assert.Null(Create(Request(protector.Protect($"99999999999999999|{expiry}|{Email}"))).CurrentReset()); // instant hors plage
    }

    [Fact]
    public void ClearReset_expires_the_cookie_on_the_same_path()
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        Create(http).ClearReset();

        var cookie = SetCookieHeaderValue.Parse(http.Response.Headers.SetCookie.ToString());
        Assert.Equal(PendingActivation.ResetCookieName, cookie.Name.ToString());
        Assert.Equal("/forgot-password", cookie.Path.ToString());
        Assert.True(cookie.Expires < T0);
        Assert.True(string.IsNullOrEmpty(cookie.Value.ToString()));
    }

    private sealed class Env(bool development) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = development ? Environments.Development : Environments.Production;
        public string ApplicationName { get; set; } = "DvaLabs.Agent24.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
