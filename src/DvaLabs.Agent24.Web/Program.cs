using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Security;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using DvaLabs.Agent24.Web.Components;
using DvaLabs.Agent24.Web.Endpoints;
using DvaLabs.Agent24.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHealthChecks();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddAgent24Auth();
builder.Services.AddAgent24RateLimiter(); // plafond par IP sur les routes d'authentification (429), A2.3
builder.Services.AddScoped<UiClock>(); // un par circuit : fuseau de l'entreprise (ADR-014)

// Development : permissif (Codespaces transmet l'adresse publique dans X-Forwarded-*). Production : seuls les proxys
// et réseaux de la section « ForwardedHeaders » sont crus (voir ForwardedHeadersSetup), sinon l'IP du client serait falsifiable.
var forwardedHeadersSection = builder.Configuration.GetSection(ForwardedHeadersSetup.SectionName);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    ForwardedHeadersSetup.Configure(options, forwardedHeadersSection, builder.Environment.IsDevelopment()));

var app = builder.Build();

if (!app.Environment.IsDevelopment() && !ForwardedHeadersSetup.HasTrustedProxies(forwardedHeadersSection))
{
    app.Logger.LogWarning(
        "Aucun proxy de confiance configuré (ForwardedHeaders:KnownProxies / KnownIPNetworks) : les en-têtes X-Forwarded-* " +
        "sont ignorés hors bouclage. Derrière un reverse proxy, le rate limiting verrait l'IP du proxy pour tous les clients.");
}

// En premier : l'IP et le schéma réels doivent être connus avant le rate limiting, les cookies et les redirections.
app.UseForwardedHeaders();
app.UseAgent24SecurityHeaders();

// Dev uniquement : applique les migrations au démarrage. En production, étape de déploiement dédiée.
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Renseigne le tenant courant depuis le cookie de connexion.
app.Use(async (context, next) =>
{
    if (Guid.TryParse(context.User.FindFirst(TenantClaimTypes.TenantId)?.Value, out var tenantId))
        context.RequestServices.GetRequiredService<TenantContext>().Set(tenantId);
    await next();
});

app.UseAntiforgery();
app.MapStaticAssets();
app.MapHealthChecks("/health");
app.MapWuzapiWebhook();
app.MapMedia();

app.MapPost("/account/logout", async ([FromForm] string? returnUrl, SignInManager<ApplicationUser> signInManager) =>
{
    await signInManager.SignOutAsync();
    return Results.LocalRedirect("/login");
});

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
