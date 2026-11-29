using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// Un article tel que l'agent le lit. Prix et stock viennent toujours de la base, en direct : ils ne sont
/// jamais recopiés dans un texte. <paramref name="InStock"/> est calculé par le code (disponible et stock non épuisé).
/// </summary>
public sealed record ProductInfo(
    Guid Id,
    string Name,
    CatalogItemKind Kind,
    string? Category,
    string? Description,
    decimal Price,
    string Currency,
    bool IsAvailable,
    int? StockQuantity,
    bool InStock);

/// <summary>
/// Lecture de la connaissance de l'entreprise courante, utilisée par les outils de l'agent (étape 5).
/// Étape 4a : catalogue. L'étape 4b y ajoutera les sections de paramètres, les horaires et « ouvert maintenant ».
/// </summary>
public interface IKnowledgeReader
{
    /// <summary>
    /// Recherche par mots-clés (tous les mots doivent être présents ; casse et accents ignorés ; « noires » retrouve « noire »).
    /// Les articles indisponibles sont renvoyés avec <c>InStock = false</c> : l'agent doit pouvoir dire « plus disponible ».
    /// Une requête vide renvoie les premiers articles (vue d'ensemble). <paramref name="take"/> est borné entre 1 et 10.
    /// </summary>
    Task<IReadOnlyList<ProductInfo>> SearchProductsAsync(string? query, int take = 5, CancellationToken ct = default);

    /// <summary>Null si l'identifiant est inconnu, archivé, ou d'un autre tenant.</summary>
    Task<ProductInfo?> GetProductAsync(Guid id, CancellationToken ct = default);
}
