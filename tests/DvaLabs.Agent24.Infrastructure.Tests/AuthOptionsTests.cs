using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class AuthOptionsTests
{
    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "DvaLabs.Agent24.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ValidateOptionsResult Validate(string environment, AuthOptions options) =>
        new AuthOptionsValidator(new FakeEnvironment(environment)).Validate(null, options);

    private static readonly string GoodPepper = new('p', AuthOptions.CodePepperMinLength);
    private const string GoodUrl = "https://app.example.com";

    [Fact]
    public void Defaults_keep_unactivated_accounts_for_seven_days()
    {
        Assert.Equal(7, new AuthOptions().UnactivatedAccountRetentionDays);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Outside_development_a_missing_pepper_is_an_error(string environment)
    {
        var result = Validate(environment, new AuthOptions());

        Assert.True(result.Failed);
        Assert.Contains("Auth:CodePepper", result.FailureMessage);
    }

    [Fact]
    public void Outside_development_a_short_pepper_is_an_error_and_its_value_is_never_printed()
    {
        var result = Validate("Production", new AuthOptions { CodePepper = "secret-court" });

        Assert.True(result.Failed);
        Assert.DoesNotContain("secret-court", result.FailureMessage);
    }

    [Fact]
    public void Outside_development_a_pepper_of_32_characters_passes()
    {
        Assert.True(Validate("Production", new AuthOptions { CodePepper = GoodPepper, PublicBaseUrl = GoodUrl }).Succeeded);
    }

    [Fact]
    public void In_development_a_missing_pepper_does_not_stop_startup()
    {
        Assert.True(Validate("Development", new AuthOptions()).Succeeded);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(366)]
    public void The_retention_must_be_between_1_and_365_days(int days)
    {
        var result = Validate("Development", new AuthOptions { CodePepper = GoodPepper, UnactivatedAccountRetentionDays = days });

        Assert.True(result.Failed);
        Assert.Contains("UnactivatedAccountRetentionDays", result.FailureMessage);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(365)]
    public void A_retention_in_range_passes(int days)
    {
        Assert.True(Validate("Production", new AuthOptions { CodePepper = GoodPepper, PublicBaseUrl = GoodUrl, UnactivatedAccountRetentionDays = days }).Succeeded);
    }

    [Fact]
    public void Reading_the_options_in_production_without_a_pepper_throws()
    {
        // Ce que ValidateOnStart déclenche au démarrage : la lecture des options échoue tant que le secret manque.
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new FakeEnvironment("Production"));
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();
        services.AddOptions<AuthOptions>();
        using var provider = services.BuildServiceProvider();

        var ex = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<AuthOptions>>().Value);

        Assert.Contains("Auth:CodePepper", string.Join(" ", ex.Failures));
    }

    [Fact]
    public void Reading_the_options_in_production_with_a_pepper_works()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new FakeEnvironment("Production"));
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();
        services.AddOptions<AuthOptions>().Configure(o =>
        {
            o.CodePepper = GoodPepper;
            o.PublicBaseUrl = GoodUrl;
        });
        using var provider = services.BuildServiceProvider();

        Assert.Equal(GoodPepper, provider.GetRequiredService<IOptions<AuthOptions>>().Value.CodePepper);
    }

    // --- Adresse publique (A4.1) : racine des liens de réinitialisation ---

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Outside_development_a_missing_public_url_is_an_error(string environment)
    {
        var result = Validate(environment, new AuthOptions { CodePepper = GoodPepper });

        Assert.True(result.Failed);
        Assert.Contains("Auth:PublicBaseUrl", result.FailureMessage);
    }

    [Theory]
    [InlineData("http://app.example.com")]
    [InlineData("app.example.com")]
    [InlineData("/reset")]
    [InlineData("ftp://app.example.com")]
    [InlineData("https://user:secret@app.example.com")]
    [InlineData("https://app.example.com/?a=1")]
    [InlineData("https://app.example.com/#ancre")]
    [InlineData("https://app .example.com")]
    public void Outside_development_the_public_url_must_be_a_plain_https_address(string url)
    {
        var result = Validate("Production", new AuthOptions { CodePepper = GoodPepper, PublicBaseUrl = url });

        Assert.True(result.Failed);
        Assert.Contains("Auth:PublicBaseUrl", result.FailureMessage);
        Assert.DoesNotContain("secret", result.FailureMessage); // la valeur n'est jamais recopiée
    }

    [Theory]
    [InlineData("https://app.example.com")]
    [InlineData("https://app.example.com/")]
    [InlineData("https://app.example.com/console")]
    [InlineData("  https://app.example.com  ")]
    public void Outside_development_a_clean_https_address_passes(string url)
    {
        Assert.True(Validate("Production", new AuthOptions { CodePepper = GoodPepper, PublicBaseUrl = url }).Succeeded);
    }

    [Theory]
    [InlineData("http://localhost:5080")]
    [InlineData("https://localhost:5080")]
    [InlineData("")]
    public void In_development_http_or_no_public_url_is_accepted(string url)
    {
        Assert.True(Validate("Development", new AuthOptions { PublicBaseUrl = url }).Succeeded);
    }

    [Theory]
    [InlineData("localhost:5080")]
    [InlineData("ftp://localhost")]
    [InlineData("http://localhost/?a=1")]
    public void In_development_a_present_public_url_must_still_be_valid(string url)
    {
        var result = Validate("Development", new AuthOptions { PublicBaseUrl = url });

        Assert.True(result.Failed);
        Assert.Contains("Auth:PublicBaseUrl", result.FailureMessage);
    }

    [Fact]
    public void The_public_url_defaults_to_empty()
    {
        Assert.Equal(string.Empty, new AuthOptions().PublicBaseUrl);
    }
}
