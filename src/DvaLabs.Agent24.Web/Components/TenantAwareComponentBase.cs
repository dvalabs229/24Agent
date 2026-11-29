using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace DvaLabs.Agent24.Web.Components;

/// <summary>
/// Base des pages interactives (circuit Blazor Server). Le middleware HTTP ne tourne pas dans un circuit :
/// le tenant est donc relu depuis AuthenticationStateProvider avant tout accès aux données (ADR-009).
/// </summary>
public abstract class TenantAwareComponentBase : ComponentBase
{
    [Inject] protected AuthenticationStateProvider AuthState { get; set; } = default!;
    [Inject] protected TenantContext Tenant { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        var state = await AuthState.GetAuthenticationStateAsync();
        if (Guid.TryParse(state.User.FindFirst(TenantClaimTypes.TenantId)?.Value, out var tenantId))
            Tenant.Set(tenantId);

        await OnTenantReadyAsync();
    }

    /// <summary>Appelé une fois le tenant fixé. Sans tenant, les requêtes ne renvoient rien (voir AppDbContext).</summary>
    protected virtual Task OnTenantReadyAsync() => Task.CompletedTask;
}
