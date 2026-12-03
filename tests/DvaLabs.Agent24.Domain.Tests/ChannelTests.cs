using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class ChannelTests
{
    private static readonly Guid Tenant = Guid.NewGuid();

    [Fact]
    public void A_channel_carries_its_kind_and_provider()
    {
        var channel = new Channel(Tenant, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "  Boutique  ");

        Assert.Equal(ChannelKind.WhatsApp, channel.Kind);
        Assert.Equal(ChannelProvider.Wuzapi, channel.Provider);
        Assert.Equal("Boutique", channel.DisplayName);
        Assert.Equal(Tenant, channel.TenantId);
        Assert.Equal(ChannelStatus.Disconnected, channel.Status);
        Assert.False(channel.AgentEnabled);
    }

    [Fact]
    public void Several_providers_can_serve_the_same_kind()
    {
        var unofficial = new Channel(Tenant, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "A");
        var official = new Channel(Tenant, ChannelKind.WhatsApp, ChannelProvider.WhatsAppCloud, "B");

        Assert.Equal(unofficial.Kind, official.Kind);
        Assert.NotEqual(unofficial.Provider, official.Provider);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_name_is_refused(string name)
    {
        Assert.Throws<ArgumentException>(() => new Channel(Tenant, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void An_undefined_kind_is_refused(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new Channel(Tenant, (ChannelKind)value, ChannelProvider.Wuzapi, "Canal"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void An_undefined_provider_is_refused(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new Channel(Tenant, ChannelKind.WhatsApp, (ChannelProvider)value, "Canal"));
    }

    [Fact]
    public void Persisted_enum_values_are_stable()
    {
        // Ces valeurs sont écrites en base : les renuméroter corromprait les canaux existants.
        Assert.Equal(1, (int)ChannelKind.WhatsApp);
        Assert.Equal(5, (int)ChannelKind.Email);
        Assert.Equal(1, (int)ChannelProvider.Wuzapi);
        Assert.Equal(2, (int)ChannelProvider.WhatsAppCloud);
        Assert.Equal(5, (int)ChannelProvider.Smtp);
    }
}
