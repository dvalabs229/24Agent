using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Application.Abstractions;

public sealed record CatalogItemView(
    Guid Id,
    string Name,
    CatalogItemKind Kind,
    string? Category,
    string? Description,
    decimal Price,
    string Currency,
    bool IsAvailable,
    int? StockQuantity);

/// <summary>Saisie d'un article (création ou modification). Les champs sont validés par le domaine.</summary>
public sealed record CatalogItemInput(
    string Name,
    CatalogItemKind Kind,
    decimal Price,
    string Currency,
    string? Description,
    string? Category,
    int? StockQuantity,
    bool IsAvailable);

public sealed record CatalogPage(IReadOnlyList<CatalogItemView> Items, bool HasMore);

/// <summary>Gestion du catalogue du tenant courant (écrans de l'application). Les articles archivés n'apparaissent jamais.</summary>
public interface ICatalogService
{
    /// <summary>Articles dont le nom, la catégorie ou la description contiennent tous les mots de <paramref name="search"/> (sans casse ni accents). Disponibles d'abord, puis par nom.</summary>
    Task<CatalogPage> ListAsync(string? search, int skip, int take, CancellationToken ct = default);

    /// <summary>Null si l'article n'existe pas, est archivé, ou appartient à un autre tenant.</summary>
    Task<CatalogItemView?> GetAsync(Guid id, CancellationToken ct = default);

    /// <exception cref="ArgumentException">Saisie invalide ; le message est destiné à l'écran.</exception>
    Task<CatalogItemView> CreateAsync(CatalogItemInput input, CancellationToken ct = default);

    /// <returns>Null si l'article est introuvable.</returns>
    /// <exception cref="ArgumentException">Saisie invalide ; le message est destiné à l'écran.</exception>
    Task<CatalogItemView?> UpdateAsync(Guid id, CatalogItemInput input, CancellationToken ct = default);

    /// <returns>False si l'article est introuvable.</returns>
    Task<bool> SetAvailableAsync(Guid id, bool isAvailable, CancellationToken ct = default);

    /// <summary>Retire l'article du catalogue sans le supprimer (les futurs devis et commandes le référenceront). False si introuvable.</summary>
    Task<bool> ArchiveAsync(Guid id, CancellationToken ct = default);
}
