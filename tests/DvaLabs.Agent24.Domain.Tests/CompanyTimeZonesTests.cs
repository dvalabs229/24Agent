using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class CompanyTimeZonesTests
{
    [Fact]
    public void Every_proposed_zone_exists_on_this_machine()
    {
        // Si ce test échoue, la base de fuseaux (tzdata) du serveur ne connaît pas un identifiant proposé.
        foreach (var zone in CompanyTimeZones.All)
            TimeZoneInfo.FindSystemTimeZoneById(zone.Id);
    }

    [Fact]
    public void Ids_are_unique_and_labels_filled()
    {
        var ids = CompanyTimeZones.All.Select(z => z.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(CompanyTimeZones.All, z => Assert.False(string.IsNullOrWhiteSpace(z.Label)));
    }

    [Fact]
    public void Default_is_one_of_the_proposed_zones()
    {
        Assert.True(CompanyTimeZones.IsSupported(CompanyTimeZones.Default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mars/Olympus")]
    [InlineData("africa/lagos")] // la casse compte : on enregistre toujours l'identifiant exact de la liste
    public void Unknown_zones_are_not_supported(string? id) => Assert.False(CompanyTimeZones.IsSupported(id));

    [Fact]
    public void Resolve_gives_the_matching_system_zone()
    {
        Assert.Equal(TimeSpan.FromHours(1), CompanyTimeZones.Resolve("Europe/Paris").BaseUtcOffset);
        Assert.Equal(TimeSpan.FromHours(3), CompanyTimeZones.Resolve("Africa/Nairobi").BaseUtcOffset);
        Assert.Equal(TimeSpan.Zero, CompanyTimeZones.Resolve("UTC").BaseUtcOffset);
    }

    [Fact]
    public void Resolve_falls_back_to_the_default_zone_for_an_unsupported_id()
    {
        var fallback = CompanyTimeZones.Resolve("Mars/Olympus");

        Assert.Equal(CompanyTimeZones.Resolve(CompanyTimeZones.Default).BaseUtcOffset, fallback.BaseUtcOffset);
        Assert.Equal(CompanyTimeZones.Resolve(CompanyTimeZones.Default).BaseUtcOffset, CompanyTimeZones.Resolve(null).BaseUtcOffset);
    }
}
