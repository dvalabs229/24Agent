using System.Net;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Web.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Deux inscriptions : deux entreprises étanches, de la base jusqu'à la page vue par chacun (ADR-006, ADR-009).</summary>
public sealed class TenantIsolationFlowTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    [Fact]
    public async Task Two_registrations_create_two_separate_workspaces_each_seen_only_by_its_owner()
    {
        var alpha = TestAccount.New("Alpha");
        var bravo = TestAccount.New("Bravo");
        using var alphaBrowser = await Journeys.SignedInAccountAsync(factory, alpha);
        using var bravoBrowser = await Journeys.SignedInAccountAsync(factory, bravo);

        // Chaque visiteur voit son entreprise, et jamais celle de l'autre.
        var alphaHome = await alphaBrowser.GetAsync("/");
        var bravoHome = await bravoBrowser.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, alphaHome.Status);
        Assert.Equal(HttpStatusCode.OK, bravoHome.Status);
        Assert.True(alphaHome.ContainsText("Espace de travail : " + alpha.Company), alphaHome.ToString());
        Assert.True(bravoHome.ContainsText("Espace de travail : " + bravo.Company), bravoHome.ToString());
        Assert.DoesNotContain(bravo.Company, alphaHome.Text);
        Assert.DoesNotContain(alpha.Company, bravoHome.Text);

        // Côté base : une entreprise par compte, rattachée à lui seul.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var alphaUser = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == alpha.Email);
        var bravoUser = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == bravo.Email);
        Assert.NotEqual(alphaUser.TenantId, bravoUser.TenantId);

        var alphaTenant = await db.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == alphaUser.TenantId);
        var bravoTenant = await db.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == bravoUser.TenantId);
        Assert.Equal(alpha.Company, alphaTenant.Name);
        Assert.Equal(bravo.Company, bravoTenant.Name);
        Assert.Equal(1, await db.Users.IgnoreQueryFilters().CountAsync(u => u.TenantId == alphaUser.TenantId));
        Assert.Equal(1, await db.Users.IgnoreQueryFilters().CountAsync(u => u.TenantId == bravoUser.TenantId));
    }

    [Fact]
    public async Task A_second_sign_in_of_the_same_account_still_lands_in_its_own_workspace()
    {
        var alpha = TestAccount.New("Alpha");
        var bravo = TestAccount.New("Bravo");
        using (await Journeys.SignedInAccountAsync(factory, alpha))
        {
        }

        using (await Journeys.SignedInAccountAsync(factory, bravo))
        {
        }

        // Nouvelle connexion de Bravo, après celle d'Alpha : le tenant vient de son cookie, pas de l'état de l'application.
        using var browser = new TestBrowser(factory);
        var login = await Journeys.LoginAsync(browser, bravo.Email, bravo.Password);
        Assert.True(login.RedirectsTo("/"), login.ToString());

        var home = await browser.FollowAsync(login);
        Assert.True(home.ContainsText("Espace de travail : " + bravo.Company), home.ToString());
        Assert.DoesNotContain(alpha.Company, home.Text);
    }
}
