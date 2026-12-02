using System.Net;
using DvaLabs.Agent24.Web.Components.Auth;
using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Connexion : compte non activé, redirection après connexion (A5.1a).</summary>
public sealed class LoginFlowTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    [Fact]
    public async Task An_unactivated_account_signing_in_is_sent_to_the_activation_screen_without_a_session()
    {
        var account = TestAccount.New("Boutique Zéphyr");
        using (var registration = new TestBrowser(factory))
            await Journeys.RegisterAsync(factory, registration, account);

        // Autre appareil : aucun cookie de parcours, seulement l'adresse et le mot de passe.
        using var browser = new TestBrowser(factory);
        var login = await Journeys.LoginAsync(browser, account.Email, account.Password);

        Assert.True(login.RedirectsTo("/activate"), login.ToString());
        var activatePage = await browser.FollowAsync(login);
        Assert.Equal(HttpStatusCode.OK, activatePage.Status);
        Assert.True(activatePage.ContainsText(AuthMessages.ActivateTitle), activatePage.ToString());
        Assert.True(activatePage.ContainsText(account.Email), activatePage.ToString());

        // Pas de session ouverte pour autant.
        var home = await browser.GetAsync("/");
        Assert.True(home.IsRedirect, home.ToString());
        Assert.Equal("/login", home.Location!.AbsolutePath);
    }

    [Fact]
    public async Task A_wrong_password_on_an_unactivated_account_gets_the_generic_error_and_no_activation_journey()
    {
        var account = TestAccount.New("Garage Opale");
        using (var registration = new TestBrowser(factory))
            await Journeys.RegisterAsync(factory, registration, account);

        using var browser = new TestBrowser(factory);
        var login = await Journeys.LoginAsync(browser, account.Email, account.Password + "x");

        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.True(login.ContainsText(AuthMessages.LoginInvalidCredentials), login.ToString());

        // Aucun parcours d'activation n'a été ouvert : /activate renvoie vers la connexion.
        var activate = await browser.GetAsync("/activate");
        Assert.True(activate.RedirectsTo("/login"), activate.ToString());
    }

    [Fact]
    public async Task An_unknown_address_gets_the_same_generic_error()
    {
        using var browser = new TestBrowser(factory);

        var login = await Journeys.LoginAsync(browser, $"inconnu-{Guid.NewGuid():N}@example.test", TestAccount.ValidPassword);

        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.True(login.ContainsText(AuthMessages.LoginInvalidCredentials), login.ToString());
    }

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("http://evil.example")]
    [InlineData("//evil.example/phish")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    public async Task An_external_return_url_is_ignored_after_signing_in(string returnUrl)
    {
        var account = TestAccount.New("Atelier Corail");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        var login = await Journeys.LoginAsync(browser, account.Email, account.Password, returnUrl);

        Assert.True(login.IsRedirect, login.ToString());
        Assert.DoesNotContain("evil", login.RawLocation!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript", login.RawLocation!, StringComparison.OrdinalIgnoreCase);
        Assert.True(login.RedirectsTo("/"), login.ToString());
    }

    [Fact]
    public async Task A_local_return_url_is_honoured_after_signing_in()
    {
        var account = TestAccount.New("Marché Lagune");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        var login = await Journeys.LoginAsync(browser, account.Email, account.Password, "/settings");

        Assert.True(login.RedirectsTo("/settings"), login.ToString());
    }

    [Fact]
    public async Task An_anonymous_visitor_is_sent_to_login_with_a_local_return_url()
    {
        using var browser = new TestBrowser(factory);

        var home = await browser.GetAsync("/");

        Assert.True(home.IsRedirect, home.ToString());
        Assert.Equal("/login", home.Location!.AbsolutePath);
        Assert.Equal("/", System.Web.HttpUtility.ParseQueryString(home.Location.Query)["ReturnUrl"]);
    }
}
