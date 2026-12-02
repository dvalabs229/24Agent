using System.Net;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Web.Components.Auth;
using DvaLabs.Agent24.Web.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Inscription, code reçu par e-mail, activation et connexion, par le vrai pipeline HTTP (A5.1a).</summary>
public sealed class RegistrationAndActivationTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    [Fact]
    public async Task Registering_then_entering_the_emailed_code_signs_the_user_in()
    {
        var account = TestAccount.New("Boutique Aube");
        using var browser = new TestBrowser(factory);

        var registered = await Journeys.RegisterAsync(factory, browser, account);

        // L'écran du code nomme l'adresse, et un seul e-mail est parti, sans le code dans l'objet.
        var activatePage = await browser.FollowAsync(registered);
        Assert.Equal(HttpStatusCode.OK, activatePage.Status);
        Assert.True(activatePage.ContainsText(AuthMessages.ActivateTitle), activatePage.ToString());
        Assert.True(activatePage.ContainsText(AuthMessages.ActivateIntroBefore + account.Email + AuthMessages.ActivateIntroAfter));
        var email = Assert.Single(factory.Emails.SentTo(account.Email));
        var code = factory.Emails.LastActivationCodeFor(account.Email);
        Assert.NotNull(code);
        Assert.DoesNotContain(code!, email.Subject);

        // Pas de connexion automatique : tant que le code n'est pas saisi, l'espace de travail renvoie vers /login.
        var beforeActivation = await browser.GetAsync("/");
        Assert.True(beforeActivation.IsRedirect, beforeActivation.ToString());
        Assert.Equal("/login", beforeActivation.Location!.AbsolutePath);

        var home = await Journeys.ActivateAsync(factory, browser, account);

        Assert.Equal(HttpStatusCode.OK, home.Status);
        Assert.True(home.ContainsText("Espace de travail : " + account.Company), home.ToString());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == account.Email);
        Assert.True(user.EmailConfirmed);
    }

    [Fact]
    public async Task Five_wrong_codes_lock_the_code_even_for_the_right_one()
    {
        var account = TestAccount.New("Garage Brume");
        using var browser = new TestBrowser(factory);
        var registered = await Journeys.RegisterAsync(factory, browser, account);
        var page = await browser.FollowAsync(registered);
        var realCode = factory.Emails.LastActivationCodeFor(account.Email)!;
        var wrong = Journeys.WrongCodeFor(realCode);

        // Essais 1 à 4 : « Code incorrect », avec le nombre d'essais restants.
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            page = await browser.SubmitAsync(page, "activate", f => f.Set("Code", wrong));

            Assert.Equal(HttpStatusCode.OK, page.Status);
            Assert.True(
                page.ContainsText(AuthMessages.CodeWrong(ActivationCodePolicy.MaxAttempts - attempt)),
                $"Essai {attempt} : {page}");
        }

        // Cinquième échec : le code est bloqué.
        page = await browser.SubmitAsync(page, "activate", f => f.Set("Code", wrong));
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.True(page.ContainsText(AuthMessages.CodeBlocked), page.ToString());

        // Le bon code n'ouvre plus rien : bloqué, et toujours aucune session.
        page = await browser.SubmitAsync(page, "activate", f => f.Set("Code", realCode));
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.True(page.ContainsText(AuthMessages.CodeBlocked), page.ToString());
        var home = await browser.GetAsync("/");
        Assert.True(home.IsRedirect, home.ToString());
        Assert.Equal("/login", home.Location!.AbsolutePath);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False((await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == account.Email)).EmailConfirmed);
    }

    [Fact]
    public async Task A_malformed_code_costs_no_attempt()
    {
        var account = TestAccount.New("Atelier Dune");
        using var browser = new TestBrowser(factory);
        var page = await browser.FollowAsync(await Journeys.RegisterAsync(factory, browser, account));

        // Cinq saisies mal formées (plus que le nombre d'essais permis) : aucune n'est comptée.
        for (var i = 0; i < ActivationCodePolicy.MaxAttempts + 1; i++)
        {
            page = await browser.SubmitAsync(page, "activate", f => f.Set("Code", "12ab"));
            Assert.True(page.ContainsText(AuthMessages.CodeMalformed), page.ToString());
        }

        var home = await Journeys.ActivateAsync(factory, browser, account);
        Assert.Equal(HttpStatusCode.OK, home.Status);
    }

    [Fact]
    public async Task A_resend_requested_too_early_is_refused_then_accepted_after_the_cooldown()
    {
        var account = TestAccount.New("Marché Soleil");
        using var browser = new TestBrowser(factory);
        var page = await browser.FollowAsync(await Journeys.RegisterAsync(factory, browser, account));
        Assert.Single(factory.Emails.SentTo(account.Email));

        // Tout de suite : refusé, avec le délai complet, et aucun e-mail de plus.
        var tooSoon = await browser.SubmitAsync(page, "resend");
        Assert.Equal(HttpStatusCode.OK, tooSoon.Status);
        Assert.True(tooSoon.ContainsText(AuthMessages.ResendTooSoon(ActivationCodePolicy.ResendCooldown)), tooSoon.ToString());
        await factory.FlushEmailsAsync();
        Assert.Single(factory.Emails.SentTo(account.Email));

        // Trente secondes plus tard : toujours refusé, le délai restant a diminué.
        factory.Clock.Advance(TimeSpan.FromSeconds(30));
        tooSoon = await browser.SubmitAsync(tooSoon, "resend");
        Assert.True(tooSoon.ContainsText(AuthMessages.ResendTooSoon(ActivationCodePolicy.ResendCooldown - TimeSpan.FromSeconds(30))), tooSoon.ToString());
        await factory.FlushEmailsAsync();
        Assert.Single(factory.Emails.SentTo(account.Email));

        // Le délai écoulé : un deuxième e-mail part, et son code active le compte.
        factory.Clock.Advance(TimeSpan.FromSeconds(31));
        var resent = await browser.SubmitAsync(tooSoon, "resend");
        Assert.True(resent.RedirectsTo("/activate?notice=resent"), resent.ToString());
        await factory.FlushEmailsAsync();
        Assert.Equal(2, factory.Emails.SentTo(account.Email).Count);

        var home = await Journeys.ActivateAsync(factory, browser, account);
        Assert.Equal(HttpStatusCode.OK, home.Status);
    }

    [Fact]
    public async Task Without_a_registration_journey_the_activation_screen_leads_back_to_login()
    {
        using var browser = new TestBrowser(factory);

        var page = await browser.GetAsync("/activate");

        Assert.True(page.RedirectsTo("/login"), page.ToString());
    }
}
