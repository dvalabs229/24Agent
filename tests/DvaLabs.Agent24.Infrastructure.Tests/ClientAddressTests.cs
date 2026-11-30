using System.Net;
using DvaLabs.Agent24.Infrastructure.Auth;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class ClientAddressTests
{
    [Fact]
    public void An_ipv4_address_is_its_own_key()
    {
        Assert.Equal("203.0.113.10", ClientAddress.Key(IPAddress.Parse("203.0.113.10")));
        Assert.Equal("203.0.113.10", ClientAddress.Key("203.0.113.10"));
    }

    [Fact]
    public void An_ipv4_mapped_ipv6_address_gives_the_ipv4_key()
    {
        Assert.Equal("203.0.113.10", ClientAddress.Key(IPAddress.Parse("::ffff:203.0.113.10")));
    }

    [Fact]
    public void Ipv6_addresses_are_grouped_by_64_prefix()
    {
        var a = ClientAddress.Key(IPAddress.Parse("2001:db8:1:2::1"));
        var b = ClientAddress.Key(IPAddress.Parse("2001:db8:1:2:aaaa:bbbb:cccc:dddd"));
        var other = ClientAddress.Key(IPAddress.Parse("2001:db8:1:3::1"));

        Assert.Equal(a, b);
        Assert.NotEqual(a, other);
        Assert.EndsWith("/64", a);
    }

    [Fact]
    public void A_missing_address_gives_the_unknown_key()
    {
        Assert.Equal(ClientAddress.Unknown, ClientAddress.Key((IPAddress?)null));
        Assert.Equal(ClientAddress.Unknown, ClientAddress.Key((string?)null));
        Assert.Equal(ClientAddress.Unknown, ClientAddress.Key("  "));
    }

    [Fact]
    public void An_unparsable_text_is_kept_bounded_and_never_confused_with_unknown()
    {
        var key = ClientAddress.Key(new string('X', 500));

        Assert.NotEqual(ClientAddress.Unknown, key);
        Assert.True(key.Length <= 80);
    }
}
