using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Knowledge;

/// <summary>
/// Lecture de la connaissance de l'entreprise pour l'agent. Lecture seule, filtrée par le tenant courant
/// (filtre global d'AppDbContext) : l'agent d'un tenant ne voit jamais le catalogue d'un autre.
/// </summary>
public sealed class KnowledgeReader(AppDbContext db) : IKnowledgeReader
{
    public const int MaxResults = 10;

    public async Task<IReadOnlyList<ProductInfo>> SearchProductsAsync(string? query, int take = 5, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, MaxResults);

        var items = await db.CatalogItems.AsNoTracking()
            .NotArchived()
            .Matching(query)
            .InDisplayOrder()
            .Take(take)
            .ToListAsync(ct);

        return items.Select(ToInfo).ToList();
    }

    public async Task<ProductInfo?> GetProductAsync(Guid id, CancellationToken ct = default)
    {
        var item = await db.CatalogItems.AsNoTracking()
            .NotArchived()
            .FirstOrDefaultAsync(i => i.Id == id, ct);

        return item is null ? null : ToInfo(item);
    }

    private static ProductInfo ToInfo(CatalogItem i) => new(
        i.Id, i.Name, i.Kind, i.Category, i.Description, i.Price, i.Currency, i.IsAvailable, i.StockQuantity, i.InStock);
}
