using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using DvaLabs.Agent24.Web.Components;
using DvaLabs.Agent24.Web.Endpoints;
using DvaLabs.Agent24.Web.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHealthChecks();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddAgent24Auth();
builder.Services.AddScoped<UiClock>(); // un par circuit : fuseau de l'entreprise (ADR-014)

if (builder.Environment.IsDevelopment())
{
    // Codespaces : le proxy transmet l'adresse publique dans X-Forwarded-*. Dev uniquement :
    // en production, ne faire confiance qu'au vrai proxy (KnownProxies / KnownIPNetworks).
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
            | ForwardedHeaders.XForwardedProto
            | ForwardedHeaders.XForwardedHost;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseForwardedHeaders();
}

// Dev uniquement : applique les migrations au démarrage. En production, étape de déploiement dédiée.
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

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

app.MapPost("/account/logout", async ([FromForm] string? returnUrl, SignInManager<ApplicationUser> signInManager) =>
{
    await signInManager.SignOutAsync();
    return Results.LocalRedirect("/login");
});

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
