using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>En-têtes de sécurité et attributs des cookies, tels que le navigateur les reçoit (A5.1b).</summary>
public sealed class AuthSecurityHeadersTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    private const string AuthCookie = "agent24.auth";

    [Theory]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/activate")]
    [InlineData("/forgot-password")]
    [InlineData("/forgot-password/sent")]
    [InlineData("/reset-password")]
    [InlineData("/reset-password?uid=abc&token=def")]
    [InlineData("/reset-password/done")]
    public async Task Authentication_pages_forbid_the_referrer_framing_and_content_sniffing(string url)
    {
        using var browser = new TestBrowser(factory);

        var page = await browser.GetAsync(url);

        Assert.Equal("no-referrer", page.Header("Referrer-Policy"));
        Assert.Equal("nosniff", page.Header("X-Content-Type-Options"));
        Assert.Equal("DENY", page.Header("X-Frame-Options"));
        Assert.Equal("frame-ancestors 'none'", page.Header("Content-Security-Policy"));
    }

    [Fact]
    public async Task A_form_post_response_carries_the_same_headers()
    {
        using var browser = new TestBrowser(factory);

        var posted = await Journeys.LoginAsync(browser, "inconnu@example.test", TestAccount.ValidPassword);

        Assert.Equal("no-referrer", posted.Header("Referrer-Policy"));
        Assert.Equal("nosniff", posted.Header("X-Content-Type-Options"));
    }

    [Fact]
    public async Task Pages_outside_authentication_still_forbid_content_sniffing()
    {
        using var browser = new TestBrowser(factory);

        var health = await browser.GetAsync("/health");
        var home = await browser.GetAsync("/");

        Assert.Equal("nosniff", health.Header("X-Content-Type-Options"));
        Assert.Equal("nosniff", home.Header("X-Content-Type-Options"));
    }

    [Fact]
    public async Task The_activation_and_session_cookies_are_secure_httponly_and_lax()
    {
        var account = TestAccount.New("Boutique Cookies");
        using (var registration = new TestBrowser(factory))
        {
            var registered = await Journeys.RegisterAsync(factory, registration, account);
            AssertSecureCookie(registered, PendingActivation.CookieName);
            await Journeys.ActivateAsync(factory, registration, account);
        }

        using var browser = new TestBrowser(factory);
        var login = await Journeys.LoginAsync(browser, account.Email, account.Password);

        AssertSecureCookie(login, AuthCookie);
    }

    [Fact]
    public async Task Cookies_stay_secure_even_when_the_request_arrives_over_plain_http()
    {
        var account = TestAccount.New("Atelier Http");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var plain = new TestBrowser(factory, new Uri("http://localhost"));

        // Cookie de session : Secure quel que soit le schéma de la requête (hors Development).
        var login = await Journeys.LoginAsync(plain, account.Email, account.Password);
        AssertSecureCookie(login, AuthCookie);

        // Cookie du parcours d'activation : même règle.
        var pending = TestAccount.New("Atelier Http Attente");
        var registered = await Journeys.RegisterAsync(factory, plain, pending);
        AssertSecureCookie(registered, PendingActivation.CookieName);
    }

    private static void AssertSecureCookie(PageResponse response, string name)
    {
        var attributes = response.CookieAttributes(name);

        Assert.True(attributes is not null, $"Cookie « {name} » absent. Cookies posés : [{string.Join(", ", response.CookieNames)}].");
        Assert.Contains("secure", attributes!);
        Assert.Contains("httponly", attributes!);
        Assert.Contains("samesite=lax", attributes!);
    }
}
