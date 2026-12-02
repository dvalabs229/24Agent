using System.Net;
using DvaLabs.Agent24.Application.Auth;
using DvaLabs.Agent24.Web.Components.Auth;
using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Mot de passe oublié, de la demande au nouveau mot de passe, par le vrai pipeline HTTP (A5.1b, ADR-015).</summary>
public sealed class PasswordResetFlowTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    private const string NewPassword = "Baobab-Fleuve-2027!";

    [Fact]
    public async Task A_known_and_an_unknown_address_get_identical_responses()
    {
        var known = TestAccount.New("Boutique Reset");
        using (await Journeys.SignedInAccountAsync(factory, known))
        {
        }

        var unknownEmail = $"inconnu-{Guid.NewGuid():N}@example.test";
        using var knownBrowser = new TestBrowser(factory);
        using var unknownBrowser = new TestBrowser(factory);

        var postedKnown = await Journeys.RequestResetAsync(factory, knownBrowser, known.Email);
        var postedUnknown = await Journeys.RequestResetAsync(factory, unknownBrowser, unknownEmail);

        // La réponse au POST : même statut, même redirection, mêmes cookies, mêmes en-têtes.
        Assert.True(postedKnown.RedirectsTo("/forgot-password/sent"), postedKnown.ToString());
        Assert.Equal(postedKnown.Status, postedUnknown.Status);
        Assert.Equal(postedKnown.RawLocation, postedUnknown.RawLocation);
        Assert.Contains("agent24.reset", postedKnown.CookieNames);
        Assert.Equal(postedKnown.CookieNames, postedUnknown.CookieNames);
        Assert.Equal(HeaderNames(postedKnown), HeaderNames(postedUnknown));

        // La page « E-mail envoyé » : même contenu, à l'adresse saisie près.
        var sentKnown = await knownBrowser.FollowAsync(postedKnown);
        var sentUnknown = await unknownBrowser.FollowAsync(postedUnknown);
        Assert.Equal(HttpStatusCode.OK, sentKnown.Status);
        Assert.Equal(sentKnown.Status, sentUnknown.Status);
        Assert.Equal(sentKnown.Text.Replace(known.Email, "{adresse}"), sentUnknown.Text.Replace(unknownEmail, "{adresse}"));
        Assert.Equal(StructureOf(sentKnown), StructureOf(sentUnknown));
    }

    [Fact]
    public async Task An_email_is_sent_only_for_an_activated_account()
    {
        var activated = TestAccount.New("Atelier Actif");
        using (await Journeys.SignedInAccountAsync(factory, activated))
        {
        }

        var pending = TestAccount.New("Atelier Attente");
        using (var registration = new TestBrowser(factory))
            await Journeys.RegisterAsync(factory, registration, pending);

        var unknown = $"inconnu-{Guid.NewGuid():N}@example.test";
        foreach (var address in new[] { activated.Email, pending.Email, unknown })
        {
            using var browser = new TestBrowser(factory);
            var posted = await Journeys.RequestResetAsync(factory, browser, address);
            Assert.True(posted.RedirectsTo("/forgot-password/sent"), posted.ToString());
        }

        Assert.Equal(1, factory.Emails.CountResetLinksFor(activated.Email));
        Assert.Equal(0, factory.Emails.CountResetLinksFor(pending.Email));
        Assert.Empty(factory.Emails.SentTo(unknown));
    }

    [Fact]
    public async Task The_emailed_link_leads_to_a_new_password_and_a_working_sign_in()
    {
        var account = TestAccount.New("Boutique Retour");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, browser, account.Email);
        var link = Journeys.ResetLinkFor(factory, account.Email);
        var mailsBefore = factory.Emails.SentTo(account.Email).Count;

        // Le formulaire nomme le compte, et ne réécrit pas le jeton.
        var form = await browser.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, form.Status);
        Assert.True(form.ContainsText(AuthMessages.ResetIntroBefore + account.Email + AuthMessages.ResetIntroAfter), form.ToString());
        Journeys.AssertTokenNotEchoed(link, form);

        var posted = await browser.SubmitAsync(form, "reset-password", f => f.Set("Password", NewPassword).Set("Confirmation", NewPassword));
        Assert.True(posted.RedirectsTo("/reset-password/done"), posted.ToString());
        var done = await browser.FollowAsync(posted);
        Assert.Equal(HttpStatusCode.OK, done.Status);
        Assert.True(done.ContainsText(AuthMessages.ResetDoneTitle), done.ToString());

        // Pas de connexion automatique.
        var home = await browser.GetAsync("/");
        Assert.True(home.IsRedirect, home.ToString());
        Assert.Equal("/login", home.Location!.AbsolutePath);

        // Un e-mail de notification part, sans lien de réinitialisation.
        await factory.FlushEmailsAsync();
        Assert.Equal(mailsBefore + 1, factory.Emails.SentTo(account.Email).Count);
        Assert.Equal(1, factory.Emails.CountResetLinksFor(account.Email));

        // L'ancien mot de passe est refusé, le nouveau ouvre la session.
        using var signIn = new TestBrowser(factory);
        var old = await Journeys.LoginAsync(signIn, account.Email, account.Password);
        Assert.Equal(HttpStatusCode.OK, old.Status);
        Assert.True(old.ContainsText(AuthMessages.LoginInvalidCredentials), old.ToString());

        var fresh = await Journeys.LoginAsync(signIn, account.Email, NewPassword);
        Assert.True(fresh.RedirectsTo("/"), fresh.ToString());
    }

    [Fact]
    public async Task A_link_already_used_shows_the_expired_screen_without_echoing_the_token()
    {
        var account = TestAccount.New("Garage Unique");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var first = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, first, account.Email);
        var link = Journeys.ResetLinkFor(factory, account.Email);
        var posted = await Journeys.ResetPasswordAsync(first, link, NewPassword);
        Assert.True(posted.RedirectsTo("/reset-password/done"), posted.ToString());

        using var second = new TestBrowser(factory);
        var reused = await second.GetAsync(link);

        Assert.Equal(HttpStatusCode.OK, reused.Status);
        Assert.True(reused.ContainsText(AuthMessages.ResetExpiredTitle), reused.ToString());
        Assert.True(reused.ContainsText(AuthMessages.ResetExpiredText), reused.ToString());
        Assert.Contains("href=\"/forgot-password\"", reused.Body);
        Assert.Contains("href=\"/login\"", reused.Body);
        Journeys.AssertTokenNotEchoed(link, reused);
    }

    [Fact]
    public async Task A_link_that_becomes_invalid_while_typing_shows_the_expired_screen_and_changes_nothing()
    {
        var account = TestAccount.New("Atelier Course");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var requester = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, requester, account.Email);
        var link = Journeys.ResetLinkFor(factory, account.Email);

        // Le formulaire est chargé dans un premier navigateur…
        using var typing = new TestBrowser(factory);
        var form = await typing.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, form.Status);

        // …pendant qu'un autre utilise le même lien.
        using var other = new TestBrowser(factory);
        var winner = await Journeys.ResetPasswordAsync(other, link, NewPassword);
        Assert.True(winner.RedirectsTo("/reset-password/done"), winner.ToString());

        // L'envoi du premier tombe sur « Lien expiré », sans redirection ni réécriture du jeton.
        const string LatePassword = "Retard-Pirogue-2028!";
        var late = await typing.SubmitAsync(form, "reset-password", f => f.Set("Password", LatePassword).Set("Confirmation", LatePassword));
        Assert.Equal(HttpStatusCode.OK, late.Status);
        Assert.False(late.IsRedirect, late.ToString());
        Assert.True(late.ContainsText(AuthMessages.ResetExpiredTitle), late.ToString());
        Journeys.AssertTokenNotEchoed(link, late);

        // Seul le mot de passe du premier utilisateur du lien vaut.
        using var signIn = new TestBrowser(factory);
        var lateLogin = await Journeys.LoginAsync(signIn, account.Email, LatePassword);
        Assert.True(lateLogin.ContainsText(AuthMessages.LoginInvalidCredentials), lateLogin.ToString());
        var winnerLogin = await Journeys.LoginAsync(signIn, account.Email, NewPassword);
        Assert.True(winnerLogin.RedirectsTo("/"), winnerLogin.ToString());
    }

    [Fact]
    public async Task Weak_passwords_list_every_broken_rule_and_the_link_stays_usable()
    {
        var account = TestAccount.New("Boutique Règles");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, browser, account.Email);
        var link = Journeys.ResetLinkFor(factory, account.Email);
        var form = await browser.GetAsync(link);

        var rejected = await browser.SubmitAsync(form, "reset-password", f => f.Set("Password", "abc").Set("Confirmation", "abc"));

        Assert.Equal(HttpStatusCode.OK, rejected.Status);
        Assert.False(rejected.IsRedirect, rejected.ToString());
        foreach (var violation in PasswordRules.Validate("abc"))
            Assert.True(rejected.ContainsText(PasswordRules.Describe(violation)), rejected.ToString());
        Journeys.AssertTokenNotEchoed(link, rejected);

        // Le jeton n'a pas été consommé : un mot de passe conforme passe avec le même formulaire.
        var accepted = await browser.SubmitAsync(rejected, "reset-password", f => f.Set("Password", NewPassword).Set("Confirmation", NewPassword));
        Assert.True(accepted.RedirectsTo("/reset-password/done"), accepted.ToString());
    }

    [Fact]
    public async Task A_confirmation_that_differs_is_reported_and_nothing_changes()
    {
        var account = TestAccount.New("Atelier Confirmation");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, browser, account.Email);
        var link = Journeys.ResetLinkFor(factory, account.Email);
        var form = await browser.GetAsync(link);

        var mismatch = await browser.SubmitAsync(form, "reset-password", f => f.Set("Password", NewPassword).Set("Confirmation", NewPassword + "x"));

        Assert.Equal(HttpStatusCode.OK, mismatch.Status);
        Assert.True(mismatch.ContainsText(AuthMessages.PasswordsDoNotMatch), mismatch.ToString());

        using var signIn = new TestBrowser(factory);
        var login = await Journeys.LoginAsync(signIn, account.Email, NewPassword);
        Assert.True(login.ContainsText(AuthMessages.LoginInvalidCredentials), login.ToString());
    }

    [Fact]
    public async Task Empty_fields_are_reported_under_their_inputs()
    {
        var account = TestAccount.New("Garage Vide");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, browser, account.Email);
        var form = await browser.GetAsync(Journeys.ResetLinkFor(factory, account.Email));

        var empty = await browser.SubmitAsync(form, "reset-password", f => f.Set("Password", "").Set("Confirmation", ""));

        Assert.Equal(HttpStatusCode.OK, empty.Status);
        Assert.True(empty.ContainsText(AuthMessages.PasswordRequired), empty.ToString());
        Assert.True(empty.ContainsText(AuthMessages.PasswordConfirmationRequired), empty.ToString());
    }

    [Theory]
    [InlineData("/reset-password")]
    [InlineData("/reset-password?uid=pas-un-guid&token=abc")]
    [InlineData("/reset-password?uid=00000000000000000000000000000000&token=abc")]
    public async Task A_missing_or_malformed_link_shows_the_expired_screen(string url)
    {
        using var browser = new TestBrowser(factory);

        var page = await browser.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.True(page.ContainsText(AuthMessages.ResetExpiredTitle), page.ToString());
    }

    [Fact]
    public async Task A_genuine_account_with_a_wrong_token_shows_the_same_expired_screen()
    {
        var account = TestAccount.New("Boutique Faux");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, browser, account.Email);
        var uid = Journeys.UidOf(Journeys.ResetLinkFor(factory, account.Email));

        var page = await browser.GetAsync($"/reset-password?uid={uid}&token=jeton-invente");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.True(page.ContainsText(AuthMessages.ResetExpiredTitle), page.ToString());
        Assert.DoesNotContain(account.Email, page.Text);
    }

    private static string[] HeaderNames(PageResponse response) =>
        response.Headers.Keys
            .Where(k => !k.Equals("Date", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>Formulaires de la page et leurs champs : la forme de la page, indépendamment des valeurs.</summary>
    private static string StructureOf(PageResponse response) =>
        string.Join("|", response.Page.Forms.Select(f => f.Handler + ":" + string.Join(",", f.Fields.Select(x => x.Key))));
}
