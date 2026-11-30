using System.Net;
using DvaLabs.Agent24.Infrastructure.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class ForwardedHeadersSetupTests
{
    private static IConfigurationSection Section(params (string Key, string Value)[] entries)
    {
        var data = entries.ToDictionary(e => $"{ForwardedHeadersSetup.SectionName}:{e.Key}", e => (string?)e.Value);
        return new ConfigurationBuilder().AddInMemoryCollection(data).Build().GetSection(ForwardedHeadersSetup.SectionName);
    }

    [Fact]
    public void Development_trusts_any_proxy()
    {
        var options = new ForwardedHeadersOptions();
        options.KnownProxies.Add(IPAddress.Parse("10.1.1.1"));

        ForwardedHeadersSetup.Configure(options, Section(), isDevelopment: true);

        Assert.Empty(options.KnownProxies);
        Assert.Empty(options.KnownIPNetworks);
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedProto));
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedHost));
    }

    [Fact]
    public void Development_ignores_the_configured_proxies()
    {
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersSetup.Configure(options, Section(("KnownProxies:0", "10.0.0.5")), isDevelopment: true);

        Assert.Empty(options.KnownProxies);
    }

    [Fact]
    public void Production_without_configuration_keeps_the_restrictive_defaults()
    {
        var options = new ForwardedHeadersOptions();
        var proxiesBefore = options.KnownProxies.Count;
        var networksBefore = options.KnownIPNetworks.Count;

        ForwardedHeadersSetup.Configure(options, Section(), isDevelopment: false);

        // Rien n'est vidé ni ajouté : seuls les proxys de bouclage par défaut restent crus.
        Assert.Equal(proxiesBefore, options.KnownProxies.Count);
        Assert.Equal(networksBefore, options.KnownIPNetworks.Count);
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedProto));
        Assert.False(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedHost));
    }

    [Fact]
    public void Production_trusts_the_configured_proxies_and_networks()
    {
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersSetup.Configure(options, Section(
            ("KnownProxies:0", "10.0.0.5"),
            ("KnownProxies:1", "2001:db8::1"),
            ("KnownIPNetworks:0", "172.16.0.0/12")), isDevelopment: false);

        Assert.Contains(IPAddress.Parse("10.0.0.5"), options.KnownProxies);
        Assert.Contains(IPAddress.Parse("2001:db8::1"), options.KnownProxies);
        Assert.Contains(options.KnownIPNetworks, n => n.ToString() == "172.16.0.0/12");
    }

    [Fact]
    public void A_comma_separated_text_is_accepted_for_environment_variables()
    {
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersSetup.Configure(options, Section(
            ("KnownProxies", "10.0.0.5, 10.0.0.6"),
            ("KnownIPNetworks", "10.1.0.0/16;10.2.0.0/16")), isDevelopment: false);

        Assert.Contains(IPAddress.Parse("10.0.0.5"), options.KnownProxies);
        Assert.Contains(IPAddress.Parse("10.0.0.6"), options.KnownProxies);
        Assert.Contains(options.KnownIPNetworks, n => n.ToString() == "10.1.0.0/16");
        Assert.Contains(options.KnownIPNetworks, n => n.ToString() == "10.2.0.0/16");
    }

    [Fact]
    public void An_invalid_proxy_stops_the_startup_without_echoing_the_value()
    {
        var options = new ForwardedHeadersOptions();

        var error = Assert.Throws<InvalidOperationException>(() => ForwardedHeadersSetup.Configure(
            options, Section(("KnownProxies:0", "pas-une-ip")), isDevelopment: false));

        Assert.Contains("ForwardedHeaders:KnownProxies", error.Message);
        Assert.DoesNotContain("pas-une-ip", error.Message);
    }

    [Theory]
    [InlineData("10.0.0.0")]        // sans préfixe
    [InlineData("10.0.0.0/99")]     // préfixe hors limites
    [InlineData("réseau")]
    public void An_invalid_network_stops_the_startup(string value)
    {
        var options = new ForwardedHeadersOptions();

        var error = Assert.Throws<InvalidOperationException>(() => ForwardedHeadersSetup.Configure(
            options, Section(("KnownIPNetworks:0", value)), isDevelopment: false));

        Assert.Contains("ForwardedHeaders:KnownIPNetworks", error.Message);
    }

    [Fact]
    public void Trusted_proxies_are_detected_in_the_configuration()
    {
        Assert.False(ForwardedHeadersSetup.HasTrustedProxies(Section()));
        Assert.False(ForwardedHeadersSetup.HasTrustedProxies(Section(("KnownProxies", "  "))));
        Assert.True(ForwardedHeadersSetup.HasTrustedProxies(Section(("KnownProxies:0", "10.0.0.5"))));
        Assert.True(ForwardedHeadersSetup.HasTrustedProxies(Section(("KnownIPNetworks", "10.0.0.0/8"))));
    }
}
