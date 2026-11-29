using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Common;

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

/// <summary>Les sections de paramètres que l'agent peut lire (outil <c>get_section</c>).</summary>
public enum KnowledgeSection
{
    /// <summary>Nom affiché et présentation de l'entreprise.</summary>
    About = 0,
    Tone = 1,
    /// <summary>Ce que l'agent ne doit jamais promettre.</summary>
    Rules = 2,
    Delivery = 3,
    Payment = 4,
    Policies = 5,
    /// <summary>Horaires d'ouverture, jour par jour.</summary>
    Hours = 6,
    Faq = 7
}

/// <summary>Noms stables des sections, tels que le modèle les demande (« about », « hours »...).</summary>
public static class KnowledgeSections
{
    private static readonly (KnowledgeSection Section, string Key)[] Map =
    [
        (KnowledgeSection.About, "about"),
        (KnowledgeSection.Tone, "tone"),
        (KnowledgeSection.Rules, "rules"),
        (KnowledgeSection.Delivery, "delivery"),
        (KnowledgeSection.Payment, "payment"),
        (KnowledgeSection.Policies, "policies"),
        (KnowledgeSection.Hours, "hours"),
        (KnowledgeSection.Faq, "faq")
    ];

    public static IReadOnlyList<KnowledgeSection> All { get; } = Map.Select(m => m.Section).ToList();

    public static string KeyOf(KnowledgeSection section) => Map.First(m => m.Section == section).Key;

    /// <summary>Casse et espaces ignorés. False si le nom est inconnu : l'outil répond alors avec la liste des sections.</summary>
    public static bool TryParse(string? key, out KnowledgeSection section)
    {
        var wanted = key?.Trim();
        foreach (var (s, k) in Map)
        {
            if (string.Equals(k, wanted, StringComparison.OrdinalIgnoreCase))
            {
                section = s;
                return true;
            }
        }

        section = default;
        return false;
    }
}

/// <summary>Une section et son état : <paramref name="HasContent"/> = false si l'entreprise ne l'a pas remplie.</summary>
public sealed record SectionSummary(KnowledgeSection Section, bool HasContent);

/// <summary>
/// Le contenu d'une section, en texte prêt à lire (mis en forme par le code). <paramref name="Text"/> est null quand
/// <paramref name="HasContent"/> est false : l'agent ne doit alors rien inventer et escalade en enregistrant la question.
/// </summary>
public sealed record SectionContent(KnowledgeSection Section, bool HasContent, string? Text);

/// <summary>
/// Lecture de la connaissance de l'entreprise courante, utilisée par les outils de l'agent (étape 5).
/// Catalogue (4a) puis paramètres : sections, horaires et « ouvert maintenant » (4b).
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

    /// <summary>Toutes les sections, dans un ordre fixe, avec leur état (remplie ou non). Sert au prompt fixe : le modèle sait quoi demander.</summary>
    Task<IReadOnlyList<SectionSummary>> ListSectionsAsync(CancellationToken ct = default);

    /// <summary>Le contenu d'une section. Une section jamais remplie renvoie <c>HasContent = false</c>, pas une erreur.</summary>
    Task<SectionContent> GetSectionAsync(KnowledgeSection section, CancellationToken ct = default);

    /// <summary>
    /// Ouvert, fermé ou inconnu (aucun horaire saisi), calculé par le code dans le fuseau de l'entreprise.
    /// <paramref name="at"/> : instant à évaluer, maintenant par défaut (utile pour les tests).
    /// </summary>
    Task<OpeningStatus> GetOpeningStatusAsync(DateTimeOffset? at = null, CancellationToken ct = default);
}
