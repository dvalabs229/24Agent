using DvaLabs.Agent24.Domain;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class CatalogServiceTests : CatalogTestBase
{
    [Fact]
    public async Task Created_item_can_be_read_back()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");

        var created = await AddAsync(tenant, Input(name: "  Nike Air noire, 42 ", price: 45000m, category: "Chaussures", stock: 3));
        var read = await WithCatalogAsync(tenant.Id, s => s.GetAsync(created.Id));

        Assert.NotNull(read);
        Assert.Equal("Nike Air noire, 42", read.Name);
        Assert.Equal(45000m, read.Price);
        Assert.Equal("XOF", read.Currency);
        Assert.Equal("Chaussures", read.Category);
        Assert.Equal(3, read.StockQuantity);
        Assert.Equal(CatalogItemKind.Product, read.Kind);
        Assert.True(read.IsAvailable);
    }

    [Fact]
    public async Task Item_can_be_created_unavailable_and_as_a_service()
    {
        var tenant = await Database.SeedTenantAsync("Salon");

        var created = await AddAsync(tenant, Input(name: "Coupe homme", kind: CatalogItemKind.Service, available: false));

        Assert.Equal(CatalogItemKind.Service, created.Kind);
        Assert.False(created.IsAvailable);
        Assert.Null(created.StockQuantity);
    }

    [Fact]
    public async Task Invalid_input_is_rejected_with_a_screen_ready_message_and_nothing_is_saved()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => AddAsync(tenant, Input(name: "  ")));

        Assert.Equal("Le nom est obligatoire.", ex.Message);
        Assert.Empty((await WithCatalogAsync(tenant.Id, s => s.ListAsync(null, 0, 10))).Items);
    }

    [Fact]
    public async Task Creating_without_a_tenant_is_refused()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            WithCatalogAsync(null, s => s.CreateAsync(Input())));
    }

    [Fact]
    public async Task Update_changes_the_item()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var created = await AddAsync(tenant, Input(name: "Sac rouge", price: 10000m, stock: 5));

        var updated = await WithCatalogAsync(tenant.Id, s => s.UpdateAsync(created.Id,
            Input(name: "Sac bleu", price: 12000m, category: "Sacs", stock: null, available: false)));

        Assert.NotNull(updated);
        var read = await WithCatalogAsync(tenant.Id, s => s.GetAsync(created.Id));
        Assert.NotNull(read);
        Assert.Equal("Sac bleu", read.Name);
        Assert.Equal(12000m, read.Price);
        Assert.Equal("Sacs", read.Category);
        Assert.Null(read.StockQuantity);
        Assert.False(read.IsAvailable);

        // La recherche suit la modification : l'ancien nom n'est plus trouvé, le nouveau l'est.
        Assert.Empty((await WithCatalogAsync(tenant.Id, s => s.ListAsync("rouge", 0, 10))).Items);
        Assert.Single((await WithCatalogAsync(tenant.Id, s => s.ListAsync("bleu", 0, 10))).Items);
    }

    [Fact]
    public async Task Invalid_update_is_rejected_and_the_item_keeps_its_values()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var created = await AddAsync(tenant, Input(name: "Sac rouge", price: 10000m));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            WithCatalogAsync(tenant.Id, s => s.UpdateAsync(created.Id, Input(name: "Sac bleu", price: -1m))));

        var read = await WithCatalogAsync(tenant.Id, s => s.GetAsync(created.Id));
        Assert.NotNull(read);
        Assert.Equal("Sac rouge", read.Name);
        Assert.Equal(10000m, read.Price);
    }

    [Fact]
    public async Task Update_of_an_unknown_item_returns_null()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");

        Assert.Null(await WithCatalogAsync(tenant.Id, s => s.UpdateAsync(Guid.NewGuid(), Input())));
    }

    [Fact]
    public async Task SetAvailable_toggles_and_reports_unknown_items()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var created = await AddAsync(tenant, Input());

        Assert.True(await WithCatalogAsync(tenant.Id, s => s.SetAvailableAsync(created.Id, false)));
        Assert.False((await WithCatalogAsync(tenant.Id, s => s.GetAsync(created.Id)))!.IsAvailable);

        Assert.True(await WithCatalogAsync(tenant.Id, s => s.SetAvailableAsync(created.Id, true)));
        Assert.True((await WithCatalogAsync(tenant.Id, s => s.GetAsync(created.Id)))!.IsAvailable);

        Assert.False(await WithCatalogAsync(tenant.Id, s => s.SetAvailableAsync(Guid.NewGuid(), true)));
    }

    [Fact]
    public async Task Archived_item_disappears_but_is_kept_in_the_database()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var created = await AddAsync(tenant, Input(name: "Sac rouge"));

        Assert.True(await WithCatalogAsync(tenant.Id, s => s.ArchiveAsync(created.Id)));

        Assert.Null(await WithCatalogAsync(tenant.Id, s => s.GetAsync(created.Id)));
        Assert.Empty((await WithCatalogAsync(tenant.Id, s => s.ListAsync(null, 0, 10))).Items);
        Assert.False(await WithCatalogAsync(tenant.Id, s => s.ArchiveAsync(created.Id)));
        Assert.Null(await WithCatalogAsync(tenant.Id, s => s.UpdateAsync(created.Id, Input())));

        // Les futurs devis et commandes référenceront l'article : la ligne existe toujours.
        var (db, _) = NewScope(tenant.Id);
        await using (db)
            Assert.Equal(1, await db.CatalogItems.CountAsync());
    }

    [Fact]
    public async Task List_shows_available_items_first_then_by_name()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        await AddAsync(tenant, Input(name: "Banane"));
        await AddAsync(tenant, Input(name: "Citron", available: false));
        await AddAsync(tenant, Input(name: "Ananas"));

        var page = await WithCatalogAsync(tenant.Id, s => s.ListAsync(null, 0, 10));

        Assert.Equal(["Ananas", "Banane", "Citron"], page.Items.Select(i => i.Name).ToList());
        Assert.False(page.HasMore);
    }

    [Fact]
    public async Task List_is_paged_and_tells_whether_more_remain()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        foreach (var name in new[] { "Ananas", "Banane", "Cerise", "Datte", "Figue" })
            await AddAsync(tenant, Input(name: name));

        var first = await WithCatalogAsync(tenant.Id, s => s.ListAsync(null, 0, 2));
        var second = await WithCatalogAsync(tenant.Id, s => s.ListAsync(null, 2, 2));
        var last = await WithCatalogAsync(tenant.Id, s => s.ListAsync(null, 4, 2));

        Assert.Equal(["Ananas", "Banane"], first.Items.Select(i => i.Name).ToList());
        Assert.True(first.HasMore);
        Assert.Equal(["Cerise", "Datte"], second.Items.Select(i => i.Name).ToList());
        Assert.True(second.HasMore);
        Assert.Equal(["Figue"], last.Items.Select(i => i.Name).ToList());
        Assert.False(last.HasMore);
    }

    [Fact]
    public async Task List_search_ignores_case_accents_and_plurals_and_requires_every_word()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        await AddAsync(tenant, Input(name: "Crème hydratante", category: "Beauté", description: "Pour peau sèche"));
        await AddAsync(tenant, Input(name: "Nike Air noire, 42", category: "Chaussures"));
        await AddAsync(tenant, Input(name: "Nike Air blanche, 40", category: "Chaussures"));

        async Task<List<string>> Search(string q) =>
            (await WithCatalogAsync(tenant.Id, s => s.ListAsync(q, 0, 10))).Items.Select(i => i.Name).ToList();

        Assert.Equal(["Crème hydratante"], await Search("CREME"));
        Assert.Equal(["Crème hydratante"], await Search("peau seche beaute"));
        Assert.Equal(["Nike Air noire, 42"], await Search("chaussures noires"));
        Assert.Equal(2, (await Search("nike")).Count);
        Assert.Empty(await Search("nike rouge"));
        Assert.Equal(3, (await Search("   ")).Count);
    }
}
