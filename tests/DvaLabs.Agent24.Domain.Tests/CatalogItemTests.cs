using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class CatalogItemTests
{
    private static readonly Guid Tenant = Guid.NewGuid();

    private static CatalogItem NewItem(string name = "Nike Air noire, 42", decimal price = 45000m, string currency = "XOF",
        string? description = null, string? category = null, int? stock = null, CatalogItemKind kind = CatalogItemKind.Product)
        => new(Tenant, name, kind, price, currency, description, category, stock);

    [Fact]
    public void New_item_is_available_and_cleaned()
    {
        var item = new CatalogItem(Tenant, "  Coupe homme  ", CatalogItemKind.Service, 5000m, " xof ", "  Shampoing inclus ", " Coiffure ", null);

        Assert.Equal("Coupe homme", item.Name);
        Assert.Equal("XOF", item.Currency);
        Assert.Equal("Shampoing inclus", item.Description);
        Assert.Equal("Coiffure", item.Category);
        Assert.True(item.IsAvailable);
        Assert.False(item.IsArchived);
        Assert.Equal(Tenant, item.TenantId);
    }

    [Fact]
    public void Blank_description_and_category_become_null()
    {
        var item = NewItem(description: "   ", category: "");

        Assert.Null(item.Description);
        Assert.Null(item.Category);
    }

    [Fact]
    public void Price_is_rounded_to_two_decimals()
    {
        Assert.Equal(10.13m, NewItem(price: 10.125m).Price);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Name_is_required(string name)
    {
        var ex = Assert.Throws<ArgumentException>(() => NewItem(name: name));
        Assert.Equal("Le nom est obligatoire.", ex.Message);
    }

    [Fact]
    public void Name_has_a_maximum_length()
    {
        Assert.Throws<ArgumentException>(() => NewItem(name: new string('a', CatalogItem.NameMaxLength + 1)));
        Assert.Equal(CatalogItem.NameMaxLength, NewItem(name: new string('a', CatalogItem.NameMaxLength)).Name.Length);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-0.01)]
    public void Price_cannot_be_negative(double price)
    {
        Assert.Throws<ArgumentException>(() => NewItem(price: (decimal)price));
    }

    [Fact]
    public void Price_can_be_zero_but_not_absurdly_large()
    {
        Assert.Equal(0m, NewItem(price: 0m).Price);
        Assert.Throws<ArgumentException>(() => NewItem(price: CatalogItem.MaxPrice + 1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("XO")]
    [InlineData("XOFF")]
    [InlineData("X0F")]
    [InlineData("12€")]
    public void Currency_must_be_three_letters(string currency)
    {
        Assert.Throws<ArgumentException>(() => NewItem(currency: currency));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(CatalogItem.MaxStock + 1)]
    public void Stock_must_be_in_range(int stock)
    {
        Assert.Throws<ArgumentException>(() => NewItem(stock: stock));
    }

    [Fact]
    public void Stock_is_optional_and_can_be_zero()
    {
        Assert.Null(NewItem(stock: null).StockQuantity);
        Assert.Equal(0, NewItem(stock: 0).StockQuantity);
    }

    [Fact]
    public void Description_and_category_have_maximum_lengths()
    {
        Assert.Throws<ArgumentException>(() => NewItem(description: new string('d', CatalogItem.DescriptionMaxLength + 1)));
        Assert.Throws<ArgumentException>(() => NewItem(category: new string('c', CatalogItem.CategoryMaxLength + 1)));
    }

    [Fact]
    public void Unknown_kind_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => NewItem(kind: (CatalogItemKind)99));
    }

    [Fact]
    public void Tenant_is_required()
    {
        Assert.Throws<ArgumentException>(() =>
            new CatalogItem(Guid.Empty, "X", CatalogItemKind.Product, 1m, "XOF", null, null, null));
    }

    [Fact]
    public void Update_changes_everything_and_refreshes_the_search_key()
    {
        var item = NewItem(name: "Sac rouge", category: "Sacs");
        Assert.Contains("rouge", item.SearchKey);

        item.Update("Pantalon bleu", CatalogItemKind.Product, 12000m, "eur", "Coupe droite", "Vêtements", 3);

        Assert.Equal("Pantalon bleu", item.Name);
        Assert.Equal(12000m, item.Price);
        Assert.Equal("EUR", item.Currency);
        Assert.Equal(3, item.StockQuantity);
        Assert.Contains("pantalon bleu", item.SearchKey);
        Assert.Contains("vetements", item.SearchKey);
        Assert.DoesNotContain("rouge", item.SearchKey);
    }

    [Fact]
    public void Invalid_update_leaves_the_item_untouched()
    {
        var item = NewItem(name: "Sac rouge", price: 1000m, stock: 4);

        Assert.Throws<ArgumentException>(() =>
            item.Update("Nouveau nom", CatalogItemKind.Service, -5m, "XOF", null, null, 9));

        Assert.Equal("Sac rouge", item.Name);
        Assert.Equal(CatalogItemKind.Product, item.Kind);
        Assert.Equal(1000m, item.Price);
        Assert.Equal(4, item.StockQuantity);
    }

    [Fact]
    public void Search_key_ignores_case_and_accents()
    {
        var item = NewItem(name: "Crème Hydratante", description: "Pour peau sèche", category: "Beauté");

        Assert.Equal("creme hydratante beaute pour peau seche", item.SearchKey);
    }

    [Fact]
    public void Search_key_never_exceeds_its_column()
    {
        // « œ » s'écrit « oe » : 1000 caractères deviennent 2000 dans la clé.
        var item = NewItem(description: new string('œ', CatalogItem.DescriptionMaxLength));

        Assert.Equal(CatalogItem.SearchKeyMaxLength, item.SearchKey.Length);
    }

    [Fact]
    public void SetAvailable_toggles_availability()
    {
        var item = NewItem();

        item.SetAvailable(false);
        Assert.False(item.IsAvailable);

        item.SetAvailable(true);
        Assert.True(item.IsAvailable);
    }

    [Fact]
    public void Archive_hides_the_item_and_makes_it_unavailable()
    {
        var item = NewItem();

        item.Archive();

        Assert.True(item.IsArchived);
        Assert.False(item.IsAvailable);
        Assert.False(item.InStock);
    }

    [Theory]
    [InlineData(true, null, true)]   // stock non suivi
    [InlineData(true, 5, true)]
    [InlineData(true, 0, false)]     // rupture
    [InlineData(false, 5, false)]    // désactivé à la main
    [InlineData(false, null, false)]
    public void InStock_combines_availability_and_stock(bool available, int? stock, bool expected)
    {
        var item = NewItem(stock: stock);
        item.SetAvailable(available);

        Assert.Equal(expected, item.InStock);
    }
}
