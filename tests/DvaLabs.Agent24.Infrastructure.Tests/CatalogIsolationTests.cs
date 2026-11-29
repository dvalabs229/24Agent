using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Isolation par tenant du catalogue (ADR-006, ADR-009) : lecture, modification et écriture.</summary>
public sealed class CatalogIsolationTests : CatalogTestBase
{
    [Fact]
    public async Task A_tenant_only_lists_its_own_items()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        await AddAsync(a, Input(name: "Article A"));
        await AddAsync(b, Input(name: "Article B"));

        var seenByA = await WithCatalogAsync(a.Id, s => s.ListAsync(null, 0, 10));
        var seenByB = await WithCatalogAsync(b.Id, s => s.ListAsync(null, 0, 10));

        Assert.Equal(["Article A"], seenByA.Items.Select(i => i.Name).ToList());
        Assert.Equal(["Article B"], seenByB.Items.Select(i => i.Name).ToList());
    }

    [Fact]
    public async Task Without_a_tenant_the_catalog_is_empty()
    {
        var a = await Database.SeedTenantAsync("A");
        await AddAsync(a, Input());

        Assert.Empty((await WithCatalogAsync(null, s => s.ListAsync(null, 0, 10))).Items);
    }

    [Fact]
    public async Task A_tenant_cannot_read_update_toggle_or_archive_another_tenants_item()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var itemOfA = await AddAsync(a, Input(name: "Article A", price: 1000m));

        Assert.Null(await WithCatalogAsync(b.Id, s => s.GetAsync(itemOfA.Id)));
        Assert.Null(await WithCatalogAsync(b.Id, s => s.UpdateAsync(itemOfA.Id, Input(name: "Piraté", price: 1m))));
        Assert.False(await WithCatalogAsync(b.Id, s => s.SetAvailableAsync(itemOfA.Id, false)));
        Assert.False(await WithCatalogAsync(b.Id, s => s.ArchiveAsync(itemOfA.Id)));

        var intact = await WithCatalogAsync(a.Id, s => s.GetAsync(itemOfA.Id));
        Assert.NotNull(intact);
        Assert.Equal("Article A", intact.Name);
        Assert.Equal(1000m, intact.Price);
        Assert.True(intact.IsAvailable);
    }

    [Fact]
    public async Task Writing_a_catalog_item_for_another_tenant_is_rejected()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");

        var (db, _) = NewScope(a.Id);
        await using (db)
        {
            db.CatalogItems.Add(new CatalogItem(b.Id, "Intrus", CatalogItemKind.Product, 1m, "XOF", null, null, null));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Writing_a_catalog_item_without_a_tenant_is_rejected()
    {
        var a = await Database.SeedTenantAsync("A");

        var (db, _) = NewScope(null);
        await using (db)
        {
            db.CatalogItems.Add(new CatalogItem(a.Id, "Orphelin", CatalogItemKind.Product, 1m, "XOF", null, null, null));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }
}
