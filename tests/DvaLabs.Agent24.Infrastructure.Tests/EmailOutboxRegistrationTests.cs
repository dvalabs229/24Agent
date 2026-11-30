using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Mailing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Vérifie le câblage (DependencyInjection) : un oubli d'enregistrement ne se verrait qu'au démarrage.</summary>
public class EmailOutboxRegistrationTests
{
    private static ServiceProvider BuildProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Database=test;Username=test;Password=test",
                ["Email:LogoUrl"] = "https://app.example.com/brand/email/24agent-logo-email_3x.png",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void The_outbox_the_templates_and_the_worker_are_registered()
    {
        using var provider = BuildProvider();

        Assert.IsType<EmailTemplates>(provider.GetRequiredService<IEmailTemplates>());
        Assert.Contains(provider.GetServices<IHostedService>(), s => s is OutboundEmailWorker);

        using var scope = provider.CreateScope();
        Assert.IsType<EmailOutbox>(scope.ServiceProvider.GetRequiredService<IEmailOutbox>());
    }

    [Fact]
    public void The_templates_read_the_logo_url_from_the_email_section()
    {
        using var provider = BuildProvider();

        var mail = provider.GetRequiredService<IEmailTemplates>().PasswordChanged("awa@example.com");

        Assert.Contains("24agent-logo-email_3x.png", mail.HtmlBody);
    }
}
