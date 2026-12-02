using System.Net;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Web.Components.Auth;
using DvaLabs.Agent24.Web.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>
/// Réinitialisation et temps : lien périmé, sessions ouvertes avant le changement. Chaque scénario règle l'application à sa façon
/// (services surchargés avant le démarrage) : il a donc sa propre fabrique, au lieu de partager celle de la classe.
/// </summary>
public sealed class PasswordResetTimingTests
{
    private const string NewPassword = "Baobab-Fleuve-2027!";

    [Fact]
    public async Task An_expired_link_shows_the_expired_screen()
    {
        using var factory = new Agent24WebFactory();
        // La durée de vie du jeton est vérifiée par Data Protection avec l'heure SYSTÈME, que le TimeProvider de test ne pilote pas
        // (même constat que PasswordResetServiceTests) : on la rend négative, le lien naît donc déjà périmé.
        factory.ServiceOverrides.Add(services =>
            services.Configure<PasswordResetTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromSeconds(-1)));

        var account = TestAccount.New("Boutique Délai");
        using (await Journeys.SignedInAccountAsync(factory, account))
        {
        }

        using var browser = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, browser, account.Email);
        var link = Journeys.ResetLinkFor(factory, account.Email);

        var page = await browser.GetAsync(link);

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.True(page.ContainsText(AuthMessages.ResetExpiredTitle), page.ToString());
        Assert.True(page.ContainsText(AuthMessages.ResetExpiredText), page.ToString());
        Journeys.AssertTokenNotEchoed(link, page);

        // Et le formulaire n'existe pas : rien à envoyer avec un lien périmé.
        Assert.DoesNotContain(page.Page.Forms, f => f.Handler == "reset-password");
    }

    [Fact]
    public async Task A_session_opened_before_the_reset_is_rejected_afterwards()
    {
        using var factory = new Agent24WebFactory();
        // Contrôle du SecurityStamp à chaque requête, pour ne pas attendre : en production c'est au plus toutes les minutes
        // (voir le test sur AuthSetup.SecurityStampValidationInterval ci-dessous).
        factory.ServiceOverrides.Add(services =>
            services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero));

        var account = TestAccount.New("Atelier Session");
        using var session = await Journeys.SignedInAccountAsync(factory, account);
        var before = await session.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, before.Status);

        // Le mot de passe est changé depuis un autre appareil.
        using var other = new TestBrowser(factory);
        await Journeys.RequestResetAsync(factory, other, account.Email);
        var posted = await Journeys.ResetPasswordAsync(other, Journeys.ResetLinkFor(factory, account.Email), NewPassword);
        Assert.True(posted.RedirectsTo("/reset-password/done"), posted.ToString());

        // L'ancienne session ne vaut plus rien : retour à la connexion.
        var after = await session.GetAsync("/");
        Assert.True(after.IsRedirect, after.ToString());
        Assert.Equal("/login", after.Location!.AbsolutePath);
    }

    [Fact]
    public void In_production_the_security_stamp_is_checked_at_least_every_minute()
    {
        Assert.True(AuthSetup.SecurityStampValidationInterval <= TimeSpan.FromMinutes(1));
        Assert.True(AuthSetup.SecurityStampValidationInterval > TimeSpan.Zero);
    }
}
