using System.Net;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Plafond de requêtes par IP sur les routes d'authentification : au-delà du seuil, 429 (A2.3, vérifié ici de bout en bout).</summary>
public sealed class AuthRateLimitTests
{
    private const int Threshold = 3;

    [Theory]
    [InlineData("/login")]
    [InlineData("/activate")]
    [InlineData("/forgot-password")]
    public async Task Beyond_the_threshold_the_route_answers_429(string route)
    {
        using var factory = LimitedFactory();
        using var browser = new TestBrowser(factory);

        for (var request = 1; request <= Threshold; request++)
        {
            var allowed = await browser.GetAsync(route);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, allowed.Status);
        }

        var limited = await browser.GetAsync(route);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.Status);
        Assert.Equal(AuthRateLimiting.RejectionMessage, limited.Body);
        Assert.True(int.TryParse(limited.Header("Retry-After"), out var retryAfter) && retryAfter > 0, limited.ToString());
        // Même refusée, la réponse porte les en-têtes de sécurité (le middleware d'en-têtes passe avant le limiteur).
        Assert.Equal("no-referrer", limited.Header("Referrer-Policy"));
        Assert.Equal("nosniff", limited.Header("X-Content-Type-Options"));
    }

    [Fact]
    public async Task The_ceiling_is_shared_by_all_authentication_routes_of_the_same_address()
    {
        using var factory = LimitedFactory();
        using var browser = new TestBrowser(factory);

        // Le seuil est atteint sur /login…
        for (var request = 1; request <= Threshold; request++)
            await browser.GetAsync("/login");

        // …les autres routes d'authentification de la même adresse sont refusées aussi.
        foreach (var route in new[] { "/register", "/activate", "/forgot-password", "/forgot-password/sent", "/reset-password" })
        {
            var page = await browser.GetAsync(route);
            Assert.True(page.Status == HttpStatusCode.TooManyRequests, $"{route} : {page}");
        }
    }

    [Fact]
    public async Task A_form_post_counts_like_any_other_request()
    {
        using var factory = LimitedFactory();
        using var browser = new TestBrowser(factory);

        var form = await browser.GetAsync("/login");                                                    // 1
        var first = await Journeys.LoginAsync(browser, "inconnu@example.test", TestAccount.ValidPassword); // 2 (GET) + 3 (POST)
        Assert.NotEqual(HttpStatusCode.TooManyRequests, first.Status);
        Assert.Equal(HttpStatusCode.OK, form.Status);

        var next = await browser.GetAsync("/login");                                                    // 4 : au-delà du seuil

        Assert.Equal(HttpStatusCode.TooManyRequests, next.Status);
    }

    [Fact]
    public async Task Pages_outside_authentication_are_never_limited()
    {
        using var factory = LimitedFactory();
        using var browser = new TestBrowser(factory);

        for (var request = 1; request <= Threshold + 3; request++)
        {
            var health = await browser.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, health.Status);
        }
    }

    /// <summary>Seuil bas, fenêtre longue : la fenêtre ne se renouvelle pas pendant le scénario.</summary>
    private static Agent24WebFactory LimitedFactory()
    {
        var factory = new Agent24WebFactory();
        factory.Settings["AuthLimits:Routes:PermitLimit"] = Threshold.ToString();
        factory.Settings["AuthLimits:Routes:WindowSeconds"] = "3600";
        return factory;
    }
}
