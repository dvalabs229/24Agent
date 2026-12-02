using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Security;
using Microsoft.AspNetCore.Http;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class SecurityHeadersTests
{
    private static async Task<(DefaultHttpContext Context, bool NextCalled)> RunAsync(string path)
    {
        var nextCalled = false;
        var middleware = new SecurityHeadersMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Path = path;

        await middleware.InvokeAsync(context);
        return (context, nextCalled);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/inbox")]
    public async Task Base_headers_are_set_on_every_response(string path)
    {
        var (context, nextCalled) = await RunAsync(path);
        var headers = context.Response.Headers;

        Assert.True(nextCalled);
        Assert.Equal("nosniff", headers["X-Content-Type-Options"].ToString());
        Assert.Equal("DENY", headers["X-Frame-Options"].ToString());
        Assert.Equal("frame-ancestors 'none'", headers["Content-Security-Policy"].ToString());
    }

    [Theory]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/activate")]
    [InlineData("/forgot-password")]
    [InlineData("/reset-password")]
    [InlineData("/reset-password/done")]
    public async Task Authentication_pages_send_no_referrer(string path)
    {
        var (context, _) = await RunAsync(path);

        Assert.Equal("no-referrer", context.Response.Headers["Referrer-Policy"].ToString());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/inbox")]
    [InlineData("/settings/company")]
    public async Task Other_pages_do_not_get_the_referrer_policy(string path)
    {
        var (context, _) = await RunAsync(path);

        Assert.False(context.Response.Headers.ContainsKey("Referrer-Policy"));
    }

    [Fact]
    public void Every_authentication_route_is_covered_by_the_referrer_policy()
    {
        // Garde-fou : une page ajoutée à AuthRoutes reçoit automatiquement l'en-tête.
        Assert.All(AuthRoutes.Paths, path => Assert.True(AuthRoutes.IsAuthPath(path)));
        Assert.Contains("/reset-password", AuthRoutes.Paths);
        Assert.Contains("/forgot-password", AuthRoutes.Paths);
    }
}
