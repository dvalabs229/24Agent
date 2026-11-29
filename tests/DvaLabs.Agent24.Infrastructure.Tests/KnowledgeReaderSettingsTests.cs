using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Lecture des paramètres par l'agent : sections, horaires, « ouvert maintenant » (étape 4b).</summary>
public sealed class KnowledgeReaderSettingsTests : SettingsTestBase
{
    // Lundi 30/11/2026 à 07:30 UTC : 08:30 à Lagos (UTC+1), 10:30 à Nairobi (UTC+3).
    private static readonly DateTimeOffset MondayMorning = new(2026, 11, 30, 7, 30, 0, TimeSpan.Zero);

    // ---- Sections --------------------------------------------------------------------------------------

    [Fact]
    public void Section_names_round_trip_and_are_case_insensitive()
    {
        foreach (var section in KnowledgeSections.All)
        {
            var key = KnowledgeSections.KeyOf(section);
            Assert.True(KnowledgeSections.TryParse(key, out var parsed));
            Assert.Equal(section, parsed);
            Assert.True(KnowledgeSections.TryParse("  " + key.ToUpperInvariant() + " ", out var upper));
            Assert.Equal(section, upper);
        }

        Assert.False(KnowledgeSections.TryParse("prix", out _));
        Assert.False(KnowledgeSections.TryParse(null, out _));
        Assert.Equal(8, KnowledgeSections.All.Count);
    }

    [Fact]
    public async Task A_fresh_company_has_every_section_listed_but_empty()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");

        var sections = await ReaderAsync(tenant.Id, r => r.ListSectionsAsync());

        Assert.Equal(KnowledgeSections.All.ToList(), sections.Select(s => s.Section).ToList());
        Assert.All(sections, s => Assert.False(s.HasContent));
    }

    [Fact]
    public async Task Listed_sections_flag_what_the_company_has_filled()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Boutique Awa", null, "XOF", "Africa/Lagos"));
        await SettingsActionAsync(tenant.Id, s => s.SaveToneAndRulesAsync("Chaleureux", null));
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")]));
        await SettingsActionAsync(tenant.Id, s => s.AddFaqAsync("Q ?", "R"));

        var filled = (await ReaderAsync(tenant.Id, r => r.ListSectionsAsync()))
            .Where(s => s.HasContent).Select(s => s.Section).ToList();

        Assert.Equal(
            [KnowledgeSection.About, KnowledgeSection.Tone, KnowledgeSection.Hours, KnowledgeSection.Faq],
            filled);
    }

    [Fact]
    public async Task An_empty_section_says_so_instead_of_returning_text()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");

        foreach (var section in KnowledgeSections.All)
        {
            var content = await ReaderAsync(tenant.Id, r => r.GetSectionAsync(section));

            Assert.Equal(section, content.Section);
            Assert.False(content.HasContent);
            Assert.Null(content.Text);
        }
    }

    [Fact]
    public async Task Profile_sections_return_their_own_text()
    {
        var tenant = await Database.SeedTenantAsync("Compte");
        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Boutique Awa", "Vêtements pour femmes.", "XOF", "Africa/Lagos"));
        await SettingsActionAsync(tenant.Id, s => s.SaveToneAndRulesAsync("Chaleureux, vouvoiement", "Jamais de remise"));
        await SettingsActionAsync(tenant.Id, s => s.SaveDeliveryAsync("Livraison à Cotonou en 24 h"));
        await SettingsActionAsync(tenant.Id, s => s.SavePaymentAsync("MoMo ou espèces"));
        await SettingsActionAsync(tenant.Id, s => s.SavePoliciesAsync("Retour sous 7 jours"));

        async Task<SectionContent> Get(KnowledgeSection section) => await ReaderAsync(tenant.Id, r => r.GetSectionAsync(section));

        Assert.Equal("Nom : Boutique Awa\nPrésentation : Vêtements pour femmes.", (await Get(KnowledgeSection.About)).Text);
        Assert.Equal("Chaleureux, vouvoiement", (await Get(KnowledgeSection.Tone)).Text);
        Assert.Equal("Jamais de remise", (await Get(KnowledgeSection.Rules)).Text);
        Assert.Equal("Livraison à Cotonou en 24 h", (await Get(KnowledgeSection.Delivery)).Text);
        Assert.Equal("MoMo ou espèces", (await Get(KnowledgeSection.Payment)).Text);
        Assert.Equal("Retour sous 7 jours", (await Get(KnowledgeSection.Policies)).Text);
        Assert.True((await Get(KnowledgeSection.Policies)).HasContent);
    }

    [Fact]
    public async Task The_about_section_works_with_only_a_name_or_only_a_presentation()
    {
        var onlyName = await Database.SeedTenantAsync("A");
        var onlyAbout = await Database.SeedTenantAsync("B");
        await SettingsActionAsync(onlyName.Id, s => s.SaveGeneralAsync("Boutique Awa", null, "XOF", "Africa/Lagos"));
        await SettingsActionAsync(onlyAbout.Id, s => s.SaveGeneralAsync(null, "Vêtements.", "XOF", "Africa/Lagos"));

        var name = await ReaderAsync(onlyName.Id, r => r.GetSectionAsync(KnowledgeSection.About));
        var about = await ReaderAsync(onlyAbout.Id, r => r.GetSectionAsync(KnowledgeSection.About));

        Assert.Equal("Nom : Boutique Awa", name.Text);
        Assert.Equal("Présentation : Vêtements.", about.Text);
    }

    [Fact]
    public async Task The_hours_section_lists_every_day_monday_first()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync(
        [
            Range(DayOfWeek.Saturday, "09:00", "13:00"),
            Range(DayOfWeek.Monday, "14:00", "18:00"),
            Range(DayOfWeek.Monday, "08:00", "12:00")
        ]));

        var content = await ReaderAsync(tenant.Id, r => r.GetSectionAsync(KnowledgeSection.Hours));

        Assert.True(content.HasContent);
        Assert.Equal(
            "Horaires d'ouverture (heure locale de l'entreprise) :\n" +
            "Lundi : 08:00–12:00, 14:00–18:00\n" +
            "Mardi : fermé\n" +
            "Mercredi : fermé\n" +
            "Jeudi : fermé\n" +
            "Vendredi : fermé\n" +
            "Samedi : 09:00–13:00\n" +
            "Dimanche : fermé",
            content.Text);
    }

    [Fact]
    public async Task The_faq_section_lists_questions_in_the_chosen_order()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        await SettingsActionAsync(tenant.Id, s => s.AddFaqAsync("Livrez-vous le dimanche ?", "Non."));
        var second = await SettingsAsync(tenant.Id, s => s.AddFaqAsync("Acceptez-vous MoMo ?", "Oui."));
        await SettingsActionAsync(tenant.Id, s => s.MoveFaqAsync(second.Id, up: true));

        var content = await ReaderAsync(tenant.Id, r => r.GetSectionAsync(KnowledgeSection.Faq));

        Assert.True(content.HasContent);
        Assert.Equal(
            "Question : Acceptez-vous MoMo ?\nRéponse : Oui.\n\n" +
            "Question : Livrez-vous le dimanche ?\nRéponse : Non.",
            content.Text);
    }

    // ---- Ouvert maintenant -----------------------------------------------------------------------------

    [Fact]
    public async Task Without_hours_the_agent_does_not_know_whether_the_company_is_open()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");

        var status = await ReaderAsync(tenant.Id, r => r.GetOpeningStatusAsync(MondayMorning));

        Assert.Equal(OpeningState.Unknown, status.State);
        Assert.Null(status.NextChangeAt);
    }

    [Fact]
    public async Task Open_status_uses_the_default_time_zone_when_none_was_chosen()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")]));

        // Aucun profil : fuseau par défaut (Africa/Lagos, UTC+1) : 08:30 le lundi, ouvert.
        var status = await ReaderAsync(tenant.Id, r => r.GetOpeningStatusAsync(MondayMorning));

        Assert.Equal(OpeningState.Open, status.State);
        Assert.Equal(8, status.LocalTime.Hour);
        Assert.Equal<DateTimeOffset?>(new DateTimeOffset(2026, 11, 30, 11, 0, 0, TimeSpan.Zero), status.NextChangeAt); // 12:00 à Lagos
    }

    [Fact]
    public async Task The_companys_time_zone_changes_the_answer()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "09:00")]));

        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Salon", null, "XOF", "Africa/Lagos"));
        var inLagos = await ReaderAsync(tenant.Id, r => r.GetOpeningStatusAsync(MondayMorning));

        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Salon", null, "XOF", "Africa/Nairobi"));
        var inNairobi = await ReaderAsync(tenant.Id, r => r.GetOpeningStatusAsync(MondayMorning));

        Assert.Equal(OpeningState.Open, inLagos.State);      // 08:30
        Assert.Equal(OpeningState.Closed, inNairobi.State);  // 10:30
        Assert.Equal(10, inNairobi.LocalTime.Hour);
    }

    [Fact]
    public async Task Without_an_explicit_instant_the_reader_uses_its_clock()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")]));

        var open = await ReaderAsync(tenant.Id, r => r.GetOpeningStatusAsync(), now: MondayMorning);
        var closed = await ReaderAsync(tenant.Id, r => r.GetOpeningStatusAsync(), now: MondayMorning.AddHours(6)); // 14:30 à Lagos

        Assert.Equal(OpeningState.Open, open.State);
        Assert.Equal(OpeningState.Closed, closed.State);
    }

    // ---- Isolation -------------------------------------------------------------------------------------

    [Fact]
    public async Task One_tenants_agent_never_reads_another_tenants_settings()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        await SettingsActionAsync(a.Id, s => s.SaveGeneralAsync("Secret de A", "Texte de A", "XOF", "Africa/Lagos"));
        await SettingsActionAsync(a.Id, s => s.SavePoliciesAsync("Politique de A"));
        await SettingsActionAsync(a.Id, s => s.SaveOpeningHoursAsync(
            [Range(DayOfWeek.Monday, "00:00", "24:00")]));
        await SettingsActionAsync(a.Id, s => s.AddFaqAsync("Question de A ?", "Réponse de A"));

        var sections = await ReaderAsync(b.Id, r => r.ListSectionsAsync());
        var policies = await ReaderAsync(b.Id, r => r.GetSectionAsync(KnowledgeSection.Policies));
        var faq = await ReaderAsync(b.Id, r => r.GetSectionAsync(KnowledgeSection.Faq));
        var status = await ReaderAsync(b.Id, r => r.GetOpeningStatusAsync(MondayMorning));

        Assert.All(sections, s => Assert.False(s.HasContent));
        Assert.Null(policies.Text);
        Assert.Null(faq.Text);
        Assert.Equal(OpeningState.Unknown, status.State);
    }

    [Fact]
    public async Task Without_a_tenant_nothing_is_readable()
    {
        var a = await Database.SeedTenantAsync("A");
        await SettingsActionAsync(a.Id, s => s.SaveGeneralAsync("Boutique A", "Texte", "XOF", "Africa/Lagos"));
        await SettingsActionAsync(a.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")]));
        await SettingsActionAsync(a.Id, s => s.AddFaqAsync("Q ?", "R"));

        var sections = await ReaderAsync(null, r => r.ListSectionsAsync());
        var about = await ReaderAsync(null, r => r.GetSectionAsync(KnowledgeSection.About));
        var status = await ReaderAsync(null, r => r.GetOpeningStatusAsync(MondayMorning));

        Assert.All(sections, s => Assert.False(s.HasContent));
        Assert.Null(about.Text);
        Assert.Equal(OpeningState.Unknown, status.State);
    }
}
