using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using DvaLabs.Agent24.Web.Tests.Support;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Le socle lui-même : les quatre substitutions sont en place et l'application sert ses pages.</summary>
public sealed class TestHostTests(Agent24WebFactory factory) : IClassFixture<Agent24WebFactory>
{
    [Fact]
    public void The_database_is_sqlite_and_not_postgresql()
    {
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ProviderName;

        Assert.Contains("Sqlite", provider, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Emails_go_to_the_fake_sender_and_time_comes_from_the_test_clock()
    {
        Assert.Same(factory.Emails, factory.Services.GetRequiredService<IEmailSender>());
        Assert.Same(factory.Clock, factory.Services.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void No_application_background_service_runs()
    {
        var applicationWorkers = factory.Services.GetServices<IHostedService>()
            .Where(s => s.GetType().Namespace?.StartsWith("DvaLabs.Agent24", StringComparison.Ordinal) == true)
            .ToList();

        Assert.Empty(applicationWorkers);
    }

    [Fact]
    public async Task The_application_answers_health_and_serves_the_sign_up_form_with_an_antiforgery_token()
    {
        using var browser = new TestBrowser(factory);

        var health = await browser.GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, health.Status);

        var register = await browser.GetAsync("/register");
        Assert.Equal(System.Net.HttpStatusCode.OK, register.Status);
        Assert.False(string.IsNullOrEmpty(register.Page.Form("register").AntiforgeryToken));
        Assert.False(string.IsNullOrEmpty(register.Page.AntiforgeryToken));
    }

    [Fact]
    public async Task Flushing_with_nothing_queued_sends_nothing()
    {
        var result = await factory.FlushEmailsAsync();

        Assert.Equal(0, result.Total);
    }
}
