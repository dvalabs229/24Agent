using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Knowledge;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Catalog;

public sealed class CatalogService(AppDbContext db, ITenantContext tenant) : ICatalogService
{
    public const int MaxPageSize = 100;

    public async Task<CatalogPage> ListAsync(string? search, int skip, int take, CancellationToken ct = default)
    {
        skip = Math.Max(skip, 0);
        take = Math.Clamp(take, 1, MaxPageSize);

        // Un élément de plus que demandé : sait s'il reste une page sans requête de comptage.
        var rows = await db.CatalogItems.AsNoTracking()
            .NotArchived()
            .Matching(search)
            .InDisplayOrder()
            .Skip(skip)
            .Take(take + 1)
            .ToListAsync(ct);

        return new CatalogPage(rows.Take(take).Select(ToView).ToList(), rows.Count > take);
    }

    public async Task<CatalogItemView?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var item = await db.CatalogItems.AsNoTracking()
            .NotArchived()
            .FirstOrDefaultAsync(i => i.Id == id, ct);
        return item is null ? null : ToView(item);
    }

    public async Task<CatalogItemView> CreateAsync(CatalogItemInput input, CancellationToken ct = default)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("Aucun tenant courant.");

        var item = new CatalogItem(tenantId, input.Name, input.Kind, input.Price, input.Currency,
            input.Description, input.Category, input.StockQuantity);
        item.SetAvailable(input.IsAvailable);

        db.CatalogItems.Add(item);
        await db.SaveChangesAsync(ct);
        return ToView(item);
    }

    public async Task<CatalogItemView?> UpdateAsync(Guid id, CatalogItemInput input, CancellationToken ct = default)
    {
        var item = await FindAsync(id, ct);
        if (item is null) return null;

        item.Update(input.Name, input.Kind, input.Price, input.Currency, input.Description, input.Category, input.StockQuantity);
        item.SetAvailable(input.IsAvailable);

        await db.SaveChangesAsync(ct);
        return ToView(item);
    }

    public async Task<bool> SetAvailableAsync(Guid id, bool isAvailable, CancellationToken ct = default)
    {
        var item = await FindAsync(id, ct);
        if (item is null) return false;

        item.SetAvailable(isAvailable);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        var item = await FindAsync(id, ct);
        if (item is null) return false;

        item.Archive();
        await db.SaveChangesAsync(ct);
        return true;
    }

    // Le filtre global de tenant garantit qu'un identifiant d'un autre tenant n'est jamais trouvé.
    private Task<CatalogItem?> FindAsync(Guid id, CancellationToken ct) =>
        db.CatalogItems.NotArchived().FirstOrDefaultAsync(i => i.Id == id, ct);

    private static CatalogItemView ToView(CatalogItem i) => new(
        i.Id, i.Name, i.Kind, i.Category, i.Description, i.Price, i.Currency, i.IsAvailable, i.StockQuantity);
}
