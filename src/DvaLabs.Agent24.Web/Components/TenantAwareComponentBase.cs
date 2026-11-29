using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace DvaLabs.Agent24.Web.Components;

/// <summary>
/// Base des pages interactives (circuit Blazor Server). Le middleware HTTP ne tourne pas dans un circuit :
/// le tenant est donc relu depuis AuthenticationStateProvider avant tout accès aux données (ADR-009).
/// </summary>
public abstract class TenantAwareComponentBase : ComponentBase
{
    [Inject] protected AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] protected TenantContext Tenant { get; set; } = default!;
    [Inject] protected IServiceScopeFactory Scopes { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        var state = await AuthState.GetAuthenticationStateAsync();
        if (Guid.TryParse(state.User.FindFirst(TenantClaimTypes.TenantId)?.Value, out var tenantId))
            Tenant.Set(tenantId);

        await OnTenantReadyAsync();
    }

    /// <summary>Appelé une fois le tenant fixé. Sans tenant, les requêtes ne renvoient rien (voir AppDbContext).</summary>
    protected virtual Task OnTenantReadyAsync() => Task.CompletedTask;

    /// <summary>
    /// Exécute un appel à la boîte de réception dans son propre scope (propre DbContext, tenant fixé) :
    /// aucun accès concurrent au DbContext du circuit, même quand une notification temps réel
    /// arrive pendant une action de l'utilisateur ou après un changement de page.
    /// </summary>
    protected Task<T> InboxAsync<T>(Func<IInboxService, Task<T>> work) => ScopedAsync(work);

    /// <summary>Même principe que <see cref="InboxAsync{T}"/> pour n'importe quel service de l'application (catalogue, paramètres...).</summary>
    protected async Task<T> ScopedAsync<TService, T>(Func<TService, Task<T>> work) where TService : notnull
    {
        await using var scope = Scopes.CreateAsyncScope();
        if (Tenant.TenantId is { } tenantId)
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    protected Task InboxActionAsync(Func<IInboxService, Task> work) =>
        InboxAsync(async inbox =>
        {
            await work(inbox);
            return true;
        });
}
