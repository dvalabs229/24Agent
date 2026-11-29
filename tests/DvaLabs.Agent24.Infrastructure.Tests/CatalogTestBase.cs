using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Catalog;
using DvaLabs.Agent24.Infrastructure.Knowledge;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Outillage commun des tests du catalogue : un contexte et un service par appel, comme une requête réelle.</summary>
public abstract class CatalogTestBase : IDisposable
{
    protected readonly TestDb Database = new();

    public void Dispose() => Database.Dispose();

    protected (AppDbContext Db, TenantContext TenantContext) NewScope(Guid? tenantId)
    {
        var tenantContext = new TenantContext();
        if (tenantId is { } id) tenantContext.Set(id);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Database.Connection).Options;
        return (new AppDbContext(options, tenantContext), tenantContext);
    }

    protected static CatalogItemInput Input(
        string name = "Nike Air noire, 42",
        decimal price = 45000m,
        string? category = null,
        string? description = null,
        int? stock = null,
        bool available = true,
        CatalogItemKind kind = CatalogItemKind.Product,
        string currency = "XOF")
        => new(name, kind, price, currency, description, category, stock, available);

    protected async Task<T> WithCatalogAsync<T>(Guid? tenantId, Func<CatalogService, Task<T>> work)
    {
        var (db, tenantContext) = NewScope(tenantId);
        await using (db)
            return await work(new CatalogService(db, tenantContext));
    }

    protected async Task<T> WithReaderAsync<T>(Guid? tenantId, Func<KnowledgeReader, Task<T>> work)
    {
        var (db, _) = NewScope(tenantId);
        await using (db)
            return await work(new KnowledgeReader(db));
    }

    protected Task<CatalogItemView> AddAsync(Tenant tenant, CatalogItemInput input) =>
        WithCatalogAsync(tenant.Id, s => s.CreateAsync(input));
}
