using System.Net;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class AuthRateLimitingTests
{
    private static DefaultHttpContext Request(string path, string? ip)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        return context;
    }

    [Theory]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/activate")]
    [InlineData("/forgot-password")]
    [InlineData("/reset-password")]
    [InlineData("/LOGIN")]
    [InlineData("/reset-password/abc")]
    [InlineData("/reset-password/done")]
    public void Authentication_pages_are_recognized(string path)
    {
        Assert.True(AuthRoutes.IsAuthPath(path));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/inbox")]
    [InlineData("/loginx")]
    [InlineData("/account/logout")]
    [InlineData("/_blazor")]
    [InlineData("/webhooks/wuzapi")]
    [InlineData("/health")]
    public void Other_routes_are_not_authentication_pages(string path)
    {
        Assert.False(AuthRoutes.IsAuthPath(path));
    }

    [Fact]
    public void An_authentication_route_is_limited_per_client_ip()
    {
        var routes = new AuthRouteLimit { PermitLimit = 2, WindowSeconds = 60 };

        var partition = AuthRateLimiting.GetPartition(Request("/login", "203.0.113.9"), routes);
        var sameIp = AuthRateLimiting.GetPartition(Request("/register", "203.0.113.9"), routes);
        var otherIp = AuthRateLimiting.GetPartition(Request("/login", "203.0.113.8"), routes);

        // Même IP : même compteur pour toutes les routes d'authentification.
        Assert.Equal(partition.PartitionKey, sameIp.PartitionKey);
        Assert.NotEqual(partition.PartitionKey, otherIp.PartitionKey);

        using var limiter = partition.Factory(partition.PartitionKey);
        Assert.True(limiter.AttemptAcquire().IsAcquired);
        Assert.True(limiter.AttemptAcquire().IsAcquired);
        Assert.False(limiter.AttemptAcquire().IsAcquired);
    }

    [Fact]
    public void Other_routes_are_never_limited()
    {
        var routes = new AuthRouteLimit { PermitLimit = 1, WindowSeconds = 60 };

        var partition = AuthRateLimiting.GetPartition(Request("/inbox", "203.0.113.9"), routes);

        using var limiter = partition.Factory(partition.PartitionKey);
        for (var i = 0; i < 20; i++)
            Assert.True(limiter.AttemptAcquire().IsAcquired);
    }

    [Fact]
    public void Ipv6_clients_of_the_same_64_prefix_share_a_counter()
    {
        var routes = new AuthRouteLimit();

        var a = AuthRateLimiting.GetPartition(Request("/login", "2001:db8:1:2::1"), routes);
        var b = AuthRateLimiting.GetPartition(Request("/login", "2001:db8:1:2::ffff"), routes);

        Assert.Equal(a.PartitionKey, b.PartitionKey);
    }

    [Fact]
    public void A_request_without_remote_address_falls_in_the_strict_unknown_partition()
    {
        var partition = AuthRateLimiting.GetPartition(Request("/login", null), new AuthRouteLimit());

        Assert.Equal("auth:" + ClientAddress.Unknown, partition.PartitionKey);
    }

    [Fact]
    public void The_limiter_answers_429_with_the_configured_ceiling()
    {
        var services = new ServiceCollection();
        services.AddOptions<AuthLimitsOptions>().Configure(o => o.Routes = new AuthRouteLimit { PermitLimit = 2, WindowSeconds = 60 });
        services.AddAgent24RateLimiter();
        using var provider = services.BuildServiceProvider();

        var rate = provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value;

        Assert.Equal(StatusCodes.Status429TooManyRequests, rate.RejectionStatusCode);
        Assert.NotNull(rate.GlobalLimiter);
        Assert.NotNull(rate.OnRejected);

        var globalLimiter = rate.GlobalLimiter!;
        using (globalLimiter.AttemptAcquire(Request("/forgot-password", "203.0.113.50"))) { }
        using (globalLimiter.AttemptAcquire(Request("/forgot-password", "203.0.113.50"))) { }
        using var third = globalLimiter.AttemptAcquire(Request("/forgot-password", "203.0.113.50"));
        Assert.False(third.IsAcquired);

        // Une autre IP n'est pas touchée.
        using var other = globalLimiter.AttemptAcquire(Request("/forgot-password", "203.0.113.51"));
        Assert.True(other.IsAcquired);
    }

    [Fact]
    public async Task The_rejection_message_is_plain_text_without_personal_data()
    {
        var rate = new RateLimiterOptions();
        AuthRateLimiting.Configure(rate, new AuthLimitsOptions());
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var onRejected = rate.OnRejected!;

        await onRejected(new OnRejectedContext { HttpContext = context, Lease = new FailedLease() }, CancellationToken.None);

        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Equal(AuthRateLimiting.RejectionMessage, body);
        Assert.StartsWith("text/plain", context.Response.ContentType);
    }

    [Fact]
    public void An_invalid_ceiling_is_rejected_at_configuration_time()
    {
        var limits = new AuthLimitsOptions { Routes = new AuthRouteLimit { PermitLimit = 0, WindowSeconds = 60 } };

        var error = Assert.Throws<InvalidOperationException>(() => AuthRateLimiting.Configure(new RateLimiterOptions(), limits));

        Assert.Contains("AuthLimits:Routes:PermitLimit", error.Message);
    }

    /// <summary>Jeton refusé sans métadonnée (aucun Retry-After) : le message doit passer quand même.</summary>
    private sealed class FailedLease : System.Threading.RateLimiting.RateLimitLease
    {
        public override bool IsAcquired => false;
        public override IEnumerable<string> MetadataNames => [];
        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = null;
            return false;
        }
    }
}
