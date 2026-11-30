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
        // Même configuration Identity qu'en production : politique de mot de passe, validateurs, messages français.
        services.AddAgent24IdentityCore();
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

    [Theory]
    [InlineData("a1!xxxx")]                    // 7 caractères
    [InlineData("40291!73")]                   // pas de lettre
    [InlineData("kolopaxu!")]                  // pas de chiffre
    [InlineData("kolopaxu7")]                  // pas de caractère spécial
    [InlineData("Password1!")]                 // mot de passe courant
    [InlineData("P@ssw0rd2024!")]              // variante d'un mot de passe courant
    public async Task Register_refuses_every_password_that_breaks_a_rule_and_creates_nothing(string password)
    {
        var result = await RegisterAsync("Boutique Awa", "awa@example.com", password);

        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await db.Tenants.CountAsync());
        Assert.Equal(0, await db.Users.CountAsync());
    }

    [Fact]
    public async Task Register_refuses_a_password_of_129_characters_but_accepts_128()
    {
        var tooLong = await RegisterAsync("Boutique Awa", "awa@example.com", "a1!" + new string('x', 126));
        var longest = await RegisterAsync("Boutique Awa", "awa@example.com", "a1!" + new string('x', 125));

        Assert.False(tooLong.Succeeded);
        Assert.Equal("Le mot de passe ne doit pas dépasser 128 caractères.", Assert.Single(tooLong.Errors));
        Assert.True(longest.Succeeded, string.Join(" | ", longest.Errors));
    }

    [Fact]
    public async Task Register_accepts_a_password_of_8_characters()
    {
        // La règle passe de 10 à 8 caractères (ADR-015).
        var result = await RegisterAsync("Boutique Awa", "awa@example.com", "k9#Vq2!m");

        Assert.True(result.Succeeded, string.Join(" | ", result.Errors));
    }

    [Fact]
    public async Task Register_reports_password_errors_in_french()
    {
        var result = await RegisterAsync("Boutique Awa", "awa@example.com", "court");

        Assert.Contains("Le mot de passe doit contenir au moins 8 caractères.", result.Errors);
        Assert.Contains("Le mot de passe doit contenir au moins un chiffre.", result.Errors);
        Assert.Contains("Le mot de passe doit contenir au moins un caractère spécial (par exemple ! ou @).", result.Errors);
        Assert.All(result.Errors, e => Assert.DoesNotContain("Passwords must", e));
    }

    [Fact]
    public async Task Register_leaves_the_new_account_unconfirmed()
    {
        // RequireConfirmedAccount = true : la confirmation vient de l'activation par code (A3.2), pas de l'inscription.
        var result = await RegisterAsync("Boutique Awa", "awa@example.com", StrongPassword);

        Assert.True(result.Succeeded);

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync();
        Assert.False(user.EmailConfirmed);
    }

    [Fact]
    public async Task Register_with_a_duplicate_email_is_rolled_back()
    {
        await RegisterAsync("Boutique Awa", "awa@example.com", StrongPassword);

        var second = await RegisterAsync("Autre boutique", "awa@example.com", StrongPassword);

        Assert.False(second.Succeeded);
        // Nom d'utilisateur et e-mail identiques : un seul message, en français.
        Assert.Equal("Cette adresse e-mail est déjà utilisée.", Assert.Single(second.Errors));

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Tenants.CountAsync());
        Assert.Equal(1, await db.Users.CountAsync());
    }
}
