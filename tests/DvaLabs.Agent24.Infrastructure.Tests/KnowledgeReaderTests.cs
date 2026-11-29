using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class KnowledgeReaderTests : CatalogTestBase
{
    [Fact]
    public async Task Search_finds_items_without_regard_to_case_accents_or_plurals()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        await AddAsync(tenant, Input(name: "Nike Air noire, 42", category: "Chaussures", price: 45000m));
        await AddAsync(tenant, Input(name: "Crème hydratante", category: "Beauté"));

        var shoes = await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync("CHAUSSURES noires"));
        var cream = await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync("creme"));

        var shoe = Assert.Single(shoes);
        Assert.Equal("Nike Air noire, 42", shoe.Name);
        Assert.Equal(45000m, shoe.Price);
        Assert.Equal("XOF", shoe.Currency);
        Assert.Equal("Crème hydratante", Assert.Single(cream).Name);
    }

    [Fact]
    public async Task Search_requires_every_word_to_match()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        await AddAsync(tenant, Input(name: "Nike Air noire, 42"));

        Assert.Empty(await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync("nike rouge")));
    }

    [Fact]
    public async Task Unavailable_and_sold_out_items_are_returned_but_flagged_out_of_stock()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        await AddAsync(tenant, Input(name: "Sac A", available: true, stock: 4));
        await AddAsync(tenant, Input(name: "Sac B", available: false, stock: 4));
        await AddAsync(tenant, Input(name: "Sac C", available: true, stock: 0));
        await AddAsync(tenant, Input(name: "Sac D", available: true, stock: null));

        var results = await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync("sac", 10));

        var byName = results.ToDictionary(p => p.Name);
        Assert.Equal(4, byName.Count);
        Assert.True(byName["Sac A"].InStock);
        Assert.False(byName["Sac B"].InStock);   // désactivé par l'entreprise
        Assert.False(byName["Sac C"].InStock);   // rupture de stock
        Assert.True(byName["Sac D"].InStock);    // stock non suivi
        Assert.Equal(4, byName["Sac A"].StockQuantity);
        Assert.Null(byName["Sac D"].StockQuantity);
    }

    [Fact]
    public async Task Archived_items_are_never_returned()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var item = await AddAsync(tenant, Input(name: "Sac rouge"));
        await WithCatalogAsync(tenant.Id, s => s.ArchiveAsync(item.Id));

        Assert.Empty(await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync("sac")));
        Assert.Null(await WithReaderAsync(tenant.Id, r => r.GetProductAsync(item.Id)));
    }

    [Fact]
    public async Task Blank_query_gives_an_overview_and_take_is_bounded()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        for (var i = 0; i < 12; i++)
            await AddAsync(tenant, Input(name: $"Article {i:00}"));

        Assert.Equal(5, (await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync(null))).Count);
        Assert.Equal(10, (await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync("", 50))).Count);
        Assert.Single(await WithReaderAsync(tenant.Id, r => r.SearchProductsAsync("article", 0)));
    }

    [Fact]
    public async Task Price_and_stock_are_read_live_from_the_catalog()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var item = await AddAsync(tenant, Input(name: "Sac rouge", price: 10000m, stock: 5));

        await WithCatalogAsync(tenant.Id, s => s.UpdateAsync(item.Id, Input(name: "Sac rouge", price: 12500m, stock: 0)));

        var read = await WithReaderAsync(tenant.Id, r => r.GetProductAsync(item.Id));
        Assert.NotNull(read);
        Assert.Equal(12500m, read.Price);
        Assert.Equal(0, read.StockQuantity);
        Assert.False(read.InStock);
    }

    [Fact]
    public async Task GetProduct_returns_the_item_or_null()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        var item = await AddAsync(tenant, Input(name: "Coupe homme", kind: CatalogItemKind.Service, price: 5000m,
            description: "Shampoing inclus"));

        var read = await WithReaderAsync(tenant.Id, r => r.GetProductAsync(item.Id));

        Assert.NotNull(read);
        Assert.Equal(item.Id, read.Id);
        Assert.Equal(CatalogItemKind.Service, read.Kind);
        Assert.Equal("Shampoing inclus", read.Description);
        Assert.Null(await WithReaderAsync(tenant.Id, r => r.GetProductAsync(Guid.NewGuid())));
    }

    [Fact]
    public async Task One_tenants_agent_never_reads_another_tenants_catalog()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var itemOfA = await AddAsync(a, Input(name: "Secret de A"));
        await AddAsync(b, Input(name: "Article de B"));

        var seenByB = await WithReaderAsync(b.Id, r => r.SearchProductsAsync(null, 10));

        Assert.Equal(["Article de B"], seenByB.Select(p => p.Name).ToList());
        Assert.Empty(await WithReaderAsync(b.Id, r => r.SearchProductsAsync("secret")));
        Assert.Null(await WithReaderAsync(b.Id, r => r.GetProductAsync(itemOfA.Id)));
    }

    [Fact]
    public async Task Without_a_tenant_nothing_is_readable()
    {
        var a = await Database.SeedTenantAsync("A");
        var item = await AddAsync(a, Input(name: "Sac rouge"));

        Assert.Empty(await WithReaderAsync(null, r => r.SearchProductsAsync(null, 10)));
        Assert.Null(await WithReaderAsync(null, r => r.GetProductAsync(item.Id)));
    }
}
