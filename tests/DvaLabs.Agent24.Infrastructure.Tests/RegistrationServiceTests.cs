using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class RegistrationServiceTests : IDisposable
{
    private const string StrongPassword = "Str0ng!Passw0rd";

    private readonly TestDb _db = new();
    private readonly ServiceProvider _provider;

    public RegistrationServiceTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_db.Connection));
        services.AddIdentityCore<ApplicationUser>(AuthSetup.ConfigureIdentity)
            .AddEntityFrameworkStores<AppDbContext>();
        services.AddScoped<IRegistrationService, RegistrationService>();
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _db.Dispose();
    }

    private async Task<RegistrationResult> RegisterAsync(string company, string email, string password)
    {
        using var scope = _provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IRegistrationService>();
        return await service.RegisterAsync(new RegisterRequest(company, email, password));
    }

    [Fact]
    public async Task Register_creates_tenant_and_owner_user()
    {
        var result = await RegisterAsync("Boutique Awa", "awa@example.com", StrongPassword);

        Assert.True(result.Succeeded, string.Join(" | ", result.Errors));

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.SingleAsync();
        var user = await db.Users.SingleAsync();
        Assert.Equal("Boutique Awa", tenant.Name);
        Assert.Equal(tenant.Id, user.TenantId);
    }

    [Fact]
    public async Task Register_with_a_weak_password_creates_nothing()
    {
        var result = await RegisterAsync("Boutique Awa", "awa@example.com", "court");

        Assert.False(result.Succeeded);

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await db.Tenants.CountAsync());
        Assert.Equal(0, await db.Users.CountAsync());
    }

    [Fact]
    public async Task Register_with_a_duplicate_email_is_rolled_back()
    {
        await RegisterAsync("Boutique Awa", "awa@example.com", StrongPassword);

        var second = await RegisterAsync("Autre boutique", "awa@example.com", StrongPassword);

        Assert.False(second.Succeeded);

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Tenants.CountAsync());
        Assert.Equal(1, await db.Users.CountAsync());
    }
}
