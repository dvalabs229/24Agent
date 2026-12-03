using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class ChannelIdentityTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid ChannelId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();

    [Fact]
    public void An_identity_links_a_channel_a_customer_and_an_external_id()
    {
        var i = new ChannelIdentity(TenantId, ChannelId, CustomerId, "22961000000@s.whatsapp.net", " Awa ");

        Assert.Equal(TenantId, i.TenantId);
        Assert.Equal(ChannelId, i.ChannelId);
        Assert.Equal(CustomerId, i.CustomerId);
        Assert.Equal("22961000000@s.whatsapp.net", i.ExternalId);
        Assert.Equal("Awa", i.DisplayName);
    }

    [Fact]
    public void The_display_name_is_optional()
    {
        Assert.Null(new ChannelIdentity(TenantId, ChannelId, CustomerId, "x").DisplayName);
        Assert.Null(new ChannelIdentity(TenantId, ChannelId, CustomerId, "x", "   ").DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void The_external_id_is_required(string externalId)
    {
        Assert.Throws<ArgumentException>(() => new ChannelIdentity(TenantId, ChannelId, CustomerId, externalId));
    }

    [Fact]
    public void The_external_id_is_limited_in_length()
    {
        Assert.Throws<ArgumentException>(() =>
            new ChannelIdentity(TenantId, ChannelId, CustomerId, new string('x', ChannelIdentity.ExternalIdMaxLength + 1)));

        var ok = new ChannelIdentity(TenantId, ChannelId, CustomerId, new string('x', ChannelIdentity.ExternalIdMaxLength));
        Assert.Equal(ChannelIdentity.ExternalIdMaxLength, ok.ExternalId.Length);
    }

    [Fact]
    public void Tenant_channel_and_customer_are_required()
    {
        Assert.Throws<ArgumentException>(() => new ChannelIdentity(Guid.Empty, ChannelId, CustomerId, "x"));
        Assert.Throws<ArgumentException>(() => new ChannelIdentity(TenantId, Guid.Empty, CustomerId, "x"));
        Assert.Throws<ArgumentException>(() => new ChannelIdentity(TenantId, ChannelId, Guid.Empty, "x"));
    }

    [Fact]
    public void Rename_updates_and_clears_the_display_name()
    {
        var i = new ChannelIdentity(TenantId, ChannelId, CustomerId, "x", "Awa");

        i.Rename(" Awa K. ");
        Assert.Equal("Awa K.", i.DisplayName);

        i.Rename(null);
        Assert.Null(i.DisplayName);
    }

    [Fact]
    public void Rename_rejects_a_name_that_is_too_long_and_keeps_the_old_one()
    {
        var i = new ChannelIdentity(TenantId, ChannelId, CustomerId, "x", "Awa");

        Assert.Throws<ArgumentException>(() => i.Rename(new string('a', ChannelIdentity.DisplayNameMaxLength + 1)));

        Assert.Equal("Awa", i.DisplayName);
    }
}
