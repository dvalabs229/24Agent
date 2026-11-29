using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Infrastructure.Knowledge;

/// <summary>Requêtes communes au service du catalogue (écrans) et au lecteur de l'agent : mêmes règles de recherche et de tri.</summary>
internal static class CatalogQueries
{
    public static IQueryable<CatalogItem> NotArchived(this IQueryable<CatalogItem> items) =>
        items.Where(i => !i.IsArchived);

    /// <summary>Chaque mot de la requête doit apparaître dans la clé de recherche (nom, catégorie, description normalisés).</summary>
    public static IQueryable<CatalogItem> Matching(this IQueryable<CatalogItem> items, string? search)
    {
        foreach (var word in SearchText.QueryWords(search))
        {
            var w = word; // copie locale : EF en fait un paramètre de la requête
            items = items.Where(i => i.SearchKey.Contains(w));
        }

        return items;
    }

    /// <summary>Disponibles d'abord, puis par nom ; l'identifiant départage pour que la pagination reste stable.</summary>
    public static IQueryable<CatalogItem> InDisplayOrder(this IQueryable<CatalogItem> items) =>
        items.OrderByDescending(i => i.IsAvailable).ThenBy(i => i.Name).ThenBy(i => i.Id);
}
