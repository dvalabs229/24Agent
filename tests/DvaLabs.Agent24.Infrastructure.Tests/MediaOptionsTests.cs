using DvaLabs.Agent24.Application.Media;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Section « Media » (LA-3b) : contrôle au démarrage et liste blanche.</summary>
public sealed class MediaOptionsTests
{
    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "DvaLabs.Agent24.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static MediaOptions Valid() => new()
    {
        RootPath = "/var/agent24/media",
        UrlSecret = "tests-only-media-secret-0123456789-abcdef",
    };

    private static bool Passes(string environment, MediaOptions options) =>
        new MediaOptionsValidator(new FakeHostEnvironment(environment)).Validate(null, options).Succeeded;

    [Fact]
    public void A_complete_configuration_is_accepted_everywhere()
    {
        Assert.True(Passes("Production", Valid()));
        Assert.True(Passes("Development", Valid()));
    }

    [Fact]
    public void Outside_development_a_missing_secret_stops_the_application()
    {
        var options = Valid();
        options.UrlSecret = "";

        Assert.False(Passes("Production", options));
        Assert.False(Passes("Testing", options));
    }

    [Fact]
    public void Outside_development_a_short_secret_stops_the_application()
    {
        var options = Valid();
        options.UrlSecret = new string('x', MediaOptions.UrlSecretMinLength - 1);

        Assert.False(Passes("Production", options));
    }

    [Fact]
    public void Outside_development_a_missing_root_stops_the_application()
    {
        var options = Valid();
        options.RootPath = " ";

        Assert.False(Passes("Production", options));
    }

    [Fact]
    public void In_development_missing_values_are_tolerated_but_a_short_secret_is_not()
    {
        var empty = new MediaOptions();
        var shortSecret = new MediaOptions { UrlSecret = "court" };

        Assert.True(Passes("Development", empty));
        Assert.False(Passes("Development", shortSecret));
    }

    [Fact]
    public void The_validation_messages_never_contain_the_secret()
    {
        var options = Valid();
        options.UrlSecret = "short-but-secret";

        var result = new MediaOptionsValidator(new FakeHostEnvironment("Production")).Validate(null, options);

        Assert.True(result.Failed);
        Assert.DoesNotContain("short-but-secret", string.Join(' ', result.Failures!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(29)]
    [InlineData(3601)]
    public void The_link_lifetime_must_stay_short(int seconds)
    {
        var options = Valid();
        options.UrlLifetimeSeconds = seconds;

        Assert.False(Passes("Production", options));
    }

    [Fact]
    public void Size_limits_must_be_positive_and_bounded()
    {
        var zero = Valid();
        zero.MaxImageBytes = 0;
        var huge = Valid();
        huge.MaxDocumentBytes = MediaOptions.MaxAllowedBytes + 1;

        Assert.False(Passes("Production", zero));
        Assert.False(Passes("Production", huge));
    }

    [Fact]
    public void An_unknown_mime_in_the_configured_list_stops_the_application()
    {
        var options = Valid();
        options.AllowedMimeTypes = ["image/png", "text/html"];

        Assert.False(Passes("Production", options));
    }

    [Fact]
    public void An_empty_list_allows_every_known_type_and_a_configured_list_narrows_it()
    {
        var open = Valid();
        var narrow = Valid();
        narrow.AllowedMimeTypes = ["IMAGE/PNG"];

        Assert.All(MediaTypes.Known, known => Assert.NotNull(open.Resolve(known.Mime)));
        Assert.NotNull(narrow.Resolve("image/png; charset=binary"));
        Assert.Null(narrow.Resolve("image/jpeg"));
        Assert.Null(narrow.Resolve("text/html"));
        Assert.Null(narrow.Resolve(null));
    }

    [Fact]
    public void The_known_types_have_unique_mimes_and_extensions()
    {
        Assert.Equal(MediaTypes.Known.Count, MediaTypes.Known.Select(t => t.Mime).Distinct().Count());
        Assert.Equal(MediaTypes.Known.Count, MediaTypes.Known.Select(t => t.Extension).Distinct().Count());
        Assert.DoesNotContain(MediaTypes.Known, t => t.Mime.Contains("html") || t.Mime.Contains("svg") || t.Mime.Contains("javascript"));
    }

    [Fact]
    public void Each_category_has_its_own_size_limit()
    {
        var options = Valid();

        Assert.Equal(options.MaxImageBytes, options.MaxBytesFor(MediaCategory.Image));
        Assert.Equal(options.MaxAudioBytes, options.MaxBytesFor(MediaCategory.Audio));
        Assert.Equal(options.MaxDocumentBytes, options.MaxBytesFor(MediaCategory.Document));
    }
}
