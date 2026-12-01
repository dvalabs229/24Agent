using DvaLabs.Agent24.Infrastructure.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Cookie du parcours d'activation (A3.3) : protégé, de courte durée, sans adresse e-mail.</summary>
public sealed class PendingActivationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.Parse("0197a1c2-3b4d-7e5f-8a6b-9c0d1e2f3a4b");

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly EphemeralDataProtectionProvider _keys = new();

    private PendingActivation Create(HttpContext? http, bool development = false, IDataProtectionProvider? keys = null) =>
        new(keys ?? _keys, new HttpContextAccessor { HttpContext = http }, _clock, new Env(development));

    /// <summary>Démarre le parcours puis rejoue le cookie reçu dans une nouvelle requête (comme le navigateur).</summary>
    private (SetCookieHeaderValue Cookie, DefaultHttpContext Next) StartAndReplay(bool development = false)
    {
        var response = new DefaultHttpContext();
        response.Request.Scheme = "https";
        Create(response, development).Start(UserId);

        var cookie = SetCookieHeaderValue.Parse(response.Response.Headers.SetCookie.ToString());
        return (cookie, Request(cookie.Value.ToString()));
    }

    private static DefaultHttpContext Request(string? cookieValue)
    {
        var next = new DefaultHttpContext();
        if (cookieValue is not null)
            next.Request.Headers.Cookie = $"{PendingActivation.CookieName}={cookieValue}";
        return next;
    }

    [Fact]
    public void A_started_journey_is_found_again_with_the_same_user()
    {
        var (_, next) = StartAndReplay();

        Assert.Equal(UserId, Create(next).Current());
    }

    [Fact]
    public void The_cookie_is_http_only_scoped_to_activate_lax_and_lasts_30_minutes()
    {
        var (cookie, _) = StartAndReplay();

        Assert.Equal(PendingActivation.CookieName, cookie.Name.ToString());
        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);
        Assert.Equal("/activate", cookie.Path.ToString());
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal(TimeSpan.FromMinutes(30), cookie.MaxAge);
    }

    [Fact]
    public void The_cookie_value_reveals_neither_the_user_id_nor_any_email()
    {
        var (cookie, _) = StartAndReplay();
        var value = cookie.Value.ToString();

        Assert.DoesNotContain(UserId.ToString("N"), value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(UserId.ToString(), value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", value);
    }

    [Fact]
    public void In_development_over_plain_http_the_cookie_is_not_forced_secure()
    {
        var http = new DefaultHttpContext(); // schéma http
        Create(http, development: true).Start(UserId);

        var cookie = SetCookieHeaderValue.Parse(http.Response.Headers.SetCookie.ToString());
        Assert.False(cookie.Secure);
    }

    [Fact]
    public void Outside_development_the_cookie_is_secure_even_over_plain_http()
    {
        var http = new DefaultHttpContext(); // schéma http, ex. derrière un proxy mal configuré
        Create(http, development: false).Start(UserId);

        var cookie = SetCookieHeaderValue.Parse(http.Response.Headers.SetCookie.ToString());
        Assert.True(cookie.Secure);
    }

    [Fact]
    public void The_journey_is_still_valid_just_before_30_minutes()
    {
        var (_, next) = StartAndReplay();
        _clock.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(59));

        Assert.Equal(UserId, Create(next).Current());
    }

    [Fact]
    public void The_journey_expires_after_30_minutes_even_if_the_browser_keeps_the_cookie()
    {
        var (_, next) = StartAndReplay();
        _clock.Advance(TimeSpan.FromMinutes(30));

        Assert.Null(Create(next).Current());
    }

    [Fact]
    public void Without_a_cookie_there_is_no_journey()
    {
        Assert.Null(Create(Request(null)).Current());
    }

    [Fact]
    public void Without_an_http_context_there_is_no_journey()
    {
        Assert.Null(Create(null).Current());
    }

    [Fact]
    public void Starting_without_an_http_context_fails_loudly()
    {
        Assert.Throws<InvalidOperationException>(() => Create(null).Start(UserId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("n-importe-quoi")]
    [InlineData("0197a1c23b4d7e5f8a6b9c0d1e2f3a4b|9999999999")] // charge utile en clair : jamais acceptée
    public void A_cookie_that_is_not_protected_is_ignored(string value)
    {
        Assert.Null(Create(Request(value)).Current());
    }

    [Fact]
    public void A_tampered_cookie_is_ignored()
    {
        var (cookie, _) = StartAndReplay();
        var value = cookie.Value.ToString();
        // Au milieu : les derniers caractères du base64 peuvent ne porter que des bits de bourrage, ignorés au décodage.
        var middle = value.Length / 2;
        var tampered = value[..middle] + (value[middle] == 'A' ? 'B' : 'A') + value[(middle + 1)..];

        Assert.Null(Create(Request(tampered)).Current());
    }

    [Fact]
    public void A_cookie_that_is_too_long_is_ignored()
    {
        Assert.Null(Create(Request(new string('A', 5000))).Current());
    }

    [Fact]
    public void A_cookie_protected_with_other_keys_is_ignored()
    {
        var (_, next) = StartAndReplay();

        Assert.Null(Create(next, keys: new EphemeralDataProtectionProvider()).Current());
    }

    [Fact]
    public void A_value_protected_for_another_purpose_is_ignored()
    {
        // Ex. : un jeton d'un autre usage de l'application rejoué comme cookie d'activation.
        var foreign = _keys.CreateProtector("DvaLabs.Agent24.AutreUsage")
            .Protect($"{UserId:N}|{T0.AddMinutes(30).ToUnixTimeSeconds()}");

        Assert.Null(Create(Request(foreign)).Current());
    }

    [Fact]
    public void A_protected_payload_with_an_unexpected_shape_is_ignored()
    {
        var protector = _keys.CreateProtector(PendingActivation.Purpose);
        var expiry = T0.AddMinutes(30).ToUnixTimeSeconds();

        Assert.Null(Create(Request(protector.Protect("pas-un-guid|" + expiry))).Current());
        Assert.Null(Create(Request(protector.Protect($"{UserId:N}"))).Current());
        Assert.Null(Create(Request(protector.Protect($"{UserId:N}|abc"))).Current());
        Assert.Null(Create(Request(protector.Protect($"{Guid.Empty:N}|{expiry}"))).Current());
    }

    [Fact]
    public void Clear_expires_the_cookie_on_the_same_path()
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        Create(http).Clear();

        var cookie = SetCookieHeaderValue.Parse(http.Response.Headers.SetCookie.ToString());
        Assert.Equal(PendingActivation.CookieName, cookie.Name.ToString());
        Assert.Equal("/activate", cookie.Path.ToString());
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
