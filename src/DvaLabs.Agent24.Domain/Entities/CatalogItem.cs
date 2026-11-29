using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Un produit ou un service de l'entreprise (une ligne par article, sans variantes : « Nike Air noire, 42 » est une ligne).
/// Source de vérité du prix et du stock, lue en direct par l'agent (ADR-012). Jamais supprimé physiquement : archivé.
/// Les messages d'erreur sont destinés à l'écran : ils sont en français et sans nom de paramètre.
/// </summary>
public sealed class CatalogItem : TenantEntity
{
    public const string DefaultCurrency = "XOF";
    public const int NameMaxLength = 200;
    public const int CategoryMaxLength = 100;
    public const int DescriptionMaxLength = 1000;
    public const int SearchKeyMaxLength = 1400;
    public const decimal MaxPrice = 1_000_000_000_000m;
    public const int MaxStock = 1_000_000;

    public string Name { get; private set; } = string.Empty;
    public CatalogItemKind Kind { get; private set; }
    public string? Category { get; private set; }
    public string? Description { get; private set; }
    public decimal Price { get; private set; }
    /// <summary>Code ISO 4217 en majuscules (XOF, EUR, USD...).</summary>
    public string Currency { get; private set; } = DefaultCurrency;
    public bool IsAvailable { get; private set; } = true;
    /// <summary>Quantité en stock ; null = stock non suivi (service, ou entreprise qui ne le suit pas).</summary>
    public int? StockQuantity { get; private set; }
    public bool IsArchived { get; private set; }

    /// <summary>
    /// Texte de recherche normalisé (nom, catégorie, description : minuscules, sans accents). Dérivé et tenu à jour
    /// uniquement par cette classe : il n'existe aucun autre chemin d'écriture, donc il ne peut pas se désynchroniser.
    /// </summary>
    public string SearchKey { get; private set; } = string.Empty;

    /// <summary>Peut être proposé à la vente maintenant : disponible, non archivé, et stock non épuisé s'il est suivi.</summary>
    public bool InStock => IsAvailable && !IsArchived && (StockQuantity is null || StockQuantity > 0);

    // Les paramètres portent le nom exact des propriétés : c'est ce qui permet à EF Core de construire l'entité.
    public CatalogItem(Guid tenantId, string name, CatalogItemKind kind, decimal price, string currency,
        string? description, string? category, int? stockQuantity) : base(tenantId)
    {
        Apply(name, kind, price, currency, description, category, stockQuantity);
    }

    public void Update(string name, CatalogItemKind kind, decimal price, string currency,
        string? description, string? category, int? stockQuantity)
        => Apply(name, kind, price, currency, description, category, stockQuantity);

    public void SetAvailable(bool isAvailable) => IsAvailable = isAvailable;

    public void Archive()
    {
        IsArchived = true;
        IsAvailable = false;
    }

    // Valide tout avant de modifier quoi que ce soit : un échec ne laisse jamais l'entité à moitié changée.
    private void Apply(string name, CatalogItemKind kind, decimal price, string currency,
        string? description, string? category, int? stockQuantity)
    {
        var cleanName = (name ?? string.Empty).Trim();
        if (cleanName.Length == 0)
            throw new ArgumentException("Le nom est obligatoire.");
        if (cleanName.Length > NameMaxLength)
            throw new ArgumentException($"Le nom ne doit pas dépasser {NameMaxLength} caractères.");

        if (!Enum.IsDefined(kind))
            throw new ArgumentException("Le type d'article est invalide.");

        if (price < 0 || price > MaxPrice)
            throw new ArgumentException("Le prix doit être un nombre positif ou nul.");

        var cleanCurrency = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (cleanCurrency.Length != 3 || !cleanCurrency.All(c => c is >= 'A' and <= 'Z'))
            throw new ArgumentException("La devise doit comporter 3 lettres (ex. XOF).");

        var cleanDescription = NullIfBlank(description);
        if (cleanDescription is { Length: > DescriptionMaxLength })
            throw new ArgumentException($"La description ne doit pas dépasser {DescriptionMaxLength} caractères.");

        var cleanCategory = NullIfBlank(category);
        if (cleanCategory is { Length: > CategoryMaxLength })
            throw new ArgumentException($"La catégorie ne doit pas dépasser {CategoryMaxLength} caractères.");

        if (stockQuantity is < 0 or > MaxStock)
            throw new ArgumentException($"Le stock doit être un entier entre 0 et {MaxStock}, ou vide s'il n'est pas suivi.");

        Name = cleanName;
        Kind = kind;
        Price = decimal.Round(price, 2, MidpointRounding.AwayFromZero);
        Currency = cleanCurrency;
        Description = cleanDescription;
        Category = cleanCategory;
        StockQuantity = stockQuantity;
        var key = SearchText.Normalize($"{cleanName} {cleanCategory} {cleanDescription}");
        // « œ » et « æ » s'écrivent sur deux lettres : on borne pour ne jamais dépasser la colonne.
        SearchKey = key.Length > SearchKeyMaxLength ? key[..SearchKeyMaxLength] : key;
    }

    private static string? NullIfBlank(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
