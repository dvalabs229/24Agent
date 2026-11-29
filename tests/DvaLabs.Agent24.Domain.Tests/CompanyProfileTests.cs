using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public sealed class CompanyProfileTests
{
    private static readonly Guid Tenant = Guid.NewGuid();

    private static CompanyProfile NewProfile() => new(Tenant);

    [Fact]
    public void New_profile_has_defaults_and_no_texts()
    {
        var profile = NewProfile();

        Assert.Equal(Tenant, profile.TenantId);
        Assert.Equal("XOF", profile.Currency);
        Assert.Equal(CompanyTimeZones.Default, profile.TimeZoneId);
        Assert.Null(profile.DisplayName);
        Assert.Null(profile.About);
        Assert.Null(profile.Tone);
        Assert.Null(profile.NeverPromise);
        Assert.Null(profile.Delivery);
        Assert.Null(profile.Payment);
        Assert.Null(profile.Policies);
    }

    [Fact]
    public void A_profile_needs_a_tenant()
    {
        Assert.Throws<ArgumentException>(() => new CompanyProfile(Guid.Empty));
    }

    [Fact]
    public void UpdateGeneral_cleans_the_input()
    {
        var profile = NewProfile();

        profile.UpdateGeneral("  Boutique Awa ", "  Vêtements pour femmes à Cotonou.  ", " eur ", "Europe/Paris");

        Assert.Equal("Boutique Awa", profile.DisplayName);
        Assert.Equal("Vêtements pour femmes à Cotonou.", profile.About);
        Assert.Equal("EUR", profile.Currency);
        Assert.Equal("Europe/Paris", profile.TimeZoneId);
    }

    [Fact]
    public void Blank_texts_become_null()
    {
        var profile = NewProfile();
        profile.UpdateGeneral("Boutique", "Présentation", "XOF", "Africa/Lagos");
        profile.UpdateToneAndRules("Chaleureux", "Jamais de remise");
        profile.UpdateDelivery("Livraison à Cotonou");

        profile.UpdateGeneral("   ", "", "XOF", "Africa/Lagos");
        profile.UpdateToneAndRules(null, "  ");
        profile.UpdateDelivery("   ");

        Assert.Null(profile.DisplayName);
        Assert.Null(profile.About);
        Assert.Null(profile.Tone);
        Assert.Null(profile.NeverPromise);
        Assert.Null(profile.Delivery);
    }

    [Theory]
    [InlineData("FR")]
    [InlineData("EURO")]
    [InlineData("12A")]
    [InlineData("")]
    public void An_invalid_currency_is_refused_and_nothing_changes(string currency)
    {
        var profile = NewProfile();
        profile.UpdateGeneral("Boutique", "Présentation", "EUR", "Europe/Paris");

        var ex = Assert.Throws<ArgumentException>(() => profile.UpdateGeneral("Autre nom", "Autre texte", currency, "Africa/Lagos"));

        Assert.Contains("devise", ex.Message);
        Assert.Equal("Boutique", profile.DisplayName);
        Assert.Equal("Présentation", profile.About);
        Assert.Equal("EUR", profile.Currency);
        Assert.Equal("Europe/Paris", profile.TimeZoneId);
    }

    [Theory]
    [InlineData("Mars/Olympus")]
    [InlineData("africa/lagos")]
    [InlineData("")]
    [InlineData(null)]
    public void A_time_zone_outside_the_proposed_list_is_refused_and_nothing_changes(string? zone)
    {
        var profile = NewProfile();
        profile.UpdateGeneral("Boutique", null, "XOF", "Africa/Abidjan");

        var ex = Assert.Throws<ArgumentException>(() => profile.UpdateGeneral("Autre nom", null, "XOF", zone!));

        Assert.Contains("fuseau", ex.Message);
        Assert.Equal("Boutique", profile.DisplayName);
        Assert.Equal("Africa/Abidjan", profile.TimeZoneId);
    }

    [Fact]
    public void Texts_that_are_too_long_are_refused_with_the_limit_in_the_message()
    {
        var profile = NewProfile();

        Assert.Contains("200", Assert.Throws<ArgumentException>(() =>
            profile.UpdateGeneral(new string('a', 201), null, "XOF", "Africa/Lagos")).Message);
        Assert.Contains("600", Assert.Throws<ArgumentException>(() =>
            profile.UpdateGeneral(null, new string('a', 601), "XOF", "Africa/Lagos")).Message);
        Assert.Contains("400", Assert.Throws<ArgumentException>(() =>
            profile.UpdateToneAndRules(new string('a', 401), null)).Message);
        Assert.Contains("1000", Assert.Throws<ArgumentException>(() =>
            profile.UpdateToneAndRules(null, new string('a', 1001))).Message);
        Assert.Contains("1500", Assert.Throws<ArgumentException>(() =>
            profile.UpdateDelivery(new string('a', 1501))).Message);
        Assert.Contains("1500", Assert.Throws<ArgumentException>(() =>
            profile.UpdatePayment(new string('a', 1501))).Message);
        Assert.Contains("3000", Assert.Throws<ArgumentException>(() =>
            profile.UpdatePolicies(new string('a', 3001))).Message);
    }

    [Fact]
    public void Texts_at_the_limit_are_accepted()
    {
        var profile = NewProfile();

        profile.UpdateGeneral(new string('a', 200), new string('b', 600), "XOF", "Africa/Lagos");
        profile.UpdateToneAndRules(new string('c', 400), new string('d', 1000));
        profile.UpdatePolicies(new string('e', 3000));

        Assert.Equal(200, profile.DisplayName!.Length);
        Assert.Equal(1000, profile.NeverPromise!.Length);
        Assert.Equal(3000, profile.Policies!.Length);
    }

    [Fact]
    public void A_failed_tone_update_changes_neither_the_tone_nor_the_rules()
    {
        var profile = NewProfile();
        profile.UpdateToneAndRules("Chaleureux", "Jamais de remise");

        Assert.Throws<ArgumentException>(() => profile.UpdateToneAndRules("Nouveau ton", new string('x', 1001)));

        Assert.Equal("Chaleureux", profile.Tone);
        Assert.Equal("Jamais de remise", profile.NeverPromise);
    }

    [Fact]
    public void Each_update_touches_only_its_own_section()
    {
        var profile = NewProfile();
        profile.UpdateGeneral("Boutique", "Présentation", "XOF", "Africa/Lagos");
        profile.UpdateToneAndRules("Chaleureux", "Jamais de remise");

        profile.UpdateDelivery("Livraison à Cotonou");
        profile.UpdatePayment("MoMo ou espèces");
        profile.UpdatePolicies("Retour sous 7 jours");

        Assert.Equal("Boutique", profile.DisplayName);
        Assert.Equal("Chaleureux", profile.Tone);
        Assert.Equal("Jamais de remise", profile.NeverPromise);
        Assert.Equal("Livraison à Cotonou", profile.Delivery);
        Assert.Equal("MoMo ou espèces", profile.Payment);
        Assert.Equal("Retour sous 7 jours", profile.Policies);
    }
}
