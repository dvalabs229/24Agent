using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class CompanySettingsServiceTests : SettingsTestBase
{
    // ---- Profil ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Without_a_profile_defaults_are_returned_and_the_account_name_prefills_the_display_name()
    {
        var tenant = await Database.SeedTenantAsync("Boutique Awa");

        var view = await SettingsAsync(tenant.Id, s => s.GetAsync());

        Assert.Equal("Boutique Awa", view.DisplayName);
        Assert.Equal("XOF", view.Currency);
        Assert.Equal(CompanyTimeZones.Default, view.TimeZoneId);
        Assert.Null(view.About);
        Assert.Null(view.Tone);
        Assert.Null(view.NeverPromise);
        Assert.Null(view.Delivery);
        Assert.Null(view.Payment);
        Assert.Null(view.Policies);
        Assert.Equal(0, await CountProfilesAsync()); // lire ne crée rien
    }

    [Fact]
    public async Task Without_a_tenant_reading_gives_defaults_and_does_not_fail()
    {
        var view = await SettingsAsync(null, s => s.GetAsync());

        Assert.Null(view.DisplayName);
        Assert.Equal("XOF", view.Currency);
    }

    [Fact]
    public async Task Saving_the_general_section_creates_the_profile_once()
    {
        var tenant = await Database.SeedTenantAsync("Compte");

        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Boutique Awa", "Vêtements à Cotonou.", "eur", "Europe/Paris"));
        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Boutique Awa 2", "Vêtements à Cotonou.", "XOF", "Africa/Lagos"));

        var view = await SettingsAsync(tenant.Id, s => s.GetAsync());
        Assert.Equal(1, await CountProfilesAsync());
        Assert.Equal("Boutique Awa 2", view.DisplayName); // le nom enregistré remplace le nom du compte
        Assert.Equal("Vêtements à Cotonou.", view.About);
        Assert.Equal("XOF", view.Currency);
        Assert.Equal("Africa/Lagos", view.TimeZoneId);
    }

    [Fact]
    public async Task Each_section_saves_without_touching_the_others()
    {
        var tenant = await Database.SeedTenantAsync("Compte");

        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Boutique", "Présentation", "XOF", "Africa/Abidjan"));
        await SettingsActionAsync(tenant.Id, s => s.SaveToneAndRulesAsync("Chaleureux", "Jamais de remise"));
        await SettingsActionAsync(tenant.Id, s => s.SaveDeliveryAsync("Livraison à Cotonou"));
        await SettingsActionAsync(tenant.Id, s => s.SavePaymentAsync("MoMo ou espèces"));
        await SettingsActionAsync(tenant.Id, s => s.SavePoliciesAsync("Retour sous 7 jours"));
        await SettingsActionAsync(tenant.Id, s => s.SaveDeliveryAsync("   ")); // vider une section

        var view = await SettingsAsync(tenant.Id, s => s.GetAsync());
        Assert.Equal("Boutique", view.DisplayName);
        Assert.Equal("Africa/Abidjan", view.TimeZoneId);
        Assert.Equal("Chaleureux", view.Tone);
        Assert.Equal("Jamais de remise", view.NeverPromise);
        Assert.Null(view.Delivery);
        Assert.Equal("MoMo ou espèces", view.Payment);
        Assert.Equal("Retour sous 7 jours", view.Policies);
        Assert.Equal(1, await CountProfilesAsync());
    }

    [Fact]
    public async Task An_invalid_first_save_creates_nothing()
    {
        var tenant = await Database.SeedTenantAsync("Compte");

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Boutique", null, "FR", "Africa/Lagos")));

        Assert.Contains("devise", ex.Message);
        Assert.Equal(0, await CountProfilesAsync());
    }

    [Fact]
    public async Task An_invalid_later_save_keeps_the_previous_values()
    {
        var tenant = await Database.SeedTenantAsync("Compte");
        await SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Boutique", "Présentation", "XOF", "Africa/Lagos"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            SettingsActionAsync(tenant.Id, s => s.SaveGeneralAsync("Nouveau nom", "Autre", "XOF", "Mars/Olympus")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            SettingsActionAsync(tenant.Id, s => s.SavePoliciesAsync(new string('x', 3001))));

        var view = await SettingsAsync(tenant.Id, s => s.GetAsync());
        Assert.Equal("Boutique", view.DisplayName);
        Assert.Equal("Présentation", view.About);
        Assert.Null(view.Policies);
    }

    [Fact]
    public async Task Writing_without_a_tenant_is_refused()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SettingsActionAsync(null, s => s.SaveGeneralAsync("Boutique", null, "XOF", "Africa/Lagos")));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SettingsActionAsync(null, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")])));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SettingsAsync(null, s => s.AddFaqAsync("Question ?", "Réponse.")));

        Assert.Equal(0, await CountProfilesAsync());
    }

    [Fact]
    public async Task One_tenants_settings_are_invisible_to_another()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        await SettingsActionAsync(a.Id, s => s.SaveGeneralAsync("Secret de A", "Texte de A", "EUR", "Europe/Paris"));
        await SettingsActionAsync(a.Id, s => s.SavePoliciesAsync("Politique de A"));

        var seenByB = await SettingsAsync(b.Id, s => s.GetAsync());
        await SettingsActionAsync(b.Id, s => s.SaveGeneralAsync("Nom de B", null, "XOF", "Africa/Lagos"));

        Assert.Equal("B", seenByB.DisplayName); // pas de profil : nom du compte de B, rien de A
        Assert.Null(seenByB.Policies);
        Assert.Equal("EUR", (await SettingsAsync(a.Id, s => s.GetAsync())).Currency);
        Assert.Equal("Secret de A", (await SettingsAsync(a.Id, s => s.GetAsync())).DisplayName);
        Assert.Equal(2, await CountProfilesAsync());
    }

    // ---- Horaires --------------------------------------------------------------------------------------

    [Fact]
    public async Task Opening_hours_round_trip_monday_first()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync(
        [
            Range(DayOfWeek.Sunday, "10:00", "12:00"),
            Range(DayOfWeek.Monday, "14:00", "18:00"),
            Range(DayOfWeek.Monday, "08:00", "12:00"),
            Range(DayOfWeek.Friday, "18:00", "24:00")
        ]));

        var hours = await SettingsAsync(tenant.Id, s => s.GetOpeningHoursAsync());

        Assert.Equal(
            [DayOfWeek.Monday, DayOfWeek.Monday, DayOfWeek.Friday, DayOfWeek.Sunday],
            hours.Select(r => r.Day).ToList());
        Assert.Equal(Range(DayOfWeek.Monday, "08:00", "12:00"), hours[0]);
        Assert.Equal(Range(DayOfWeek.Monday, "14:00", "18:00"), hours[1]);
        Assert.Equal(Range(DayOfWeek.Friday, "18:00", "24:00"), hours[2]);
    }

    [Fact]
    public async Task Saving_the_week_again_replaces_everything()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync(
            [Range(DayOfWeek.Monday, "08:00", "12:00"), Range(DayOfWeek.Tuesday, "08:00", "12:00")]));

        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Wednesday, "09:00", "17:00")]));

        var hours = await SettingsAsync(tenant.Id, s => s.GetOpeningHoursAsync());
        Assert.Equal([Range(DayOfWeek.Wednesday, "09:00", "17:00")], hours.ToList());
        Assert.Equal(1, await CountOpeningHoursAsync());
    }

    [Fact]
    public async Task An_invalid_week_changes_nothing()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")]));

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync(
            [
                Range(DayOfWeek.Tuesday, "08:00", "12:00"),
                Range(DayOfWeek.Tuesday, "11:00", "14:00")
            ])));

        Assert.Contains("Mardi", ex.Message);
        var hours = await SettingsAsync(tenant.Id, s => s.GetOpeningHoursAsync());
        Assert.Equal([Range(DayOfWeek.Monday, "08:00", "12:00")], hours.ToList());
    }

    [Fact]
    public async Task An_empty_list_clears_the_hours()
    {
        var tenant = await Database.SeedTenantAsync("Salon");
        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")]));

        await SettingsActionAsync(tenant.Id, s => s.SaveOpeningHoursAsync([]));

        Assert.Empty(await SettingsAsync(tenant.Id, s => s.GetOpeningHoursAsync()));
        Assert.Equal(0, await CountOpeningHoursAsync());
    }

    [Fact]
    public async Task Opening_hours_are_isolated_between_tenants()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        await SettingsActionAsync(a.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Monday, "08:00", "12:00")]));

        Assert.Empty(await SettingsAsync(b.Id, s => s.GetOpeningHoursAsync()));

        // Enregistrer ou vider les horaires de B ne touche jamais ceux de A.
        await SettingsActionAsync(b.Id, s => s.SaveOpeningHoursAsync([Range(DayOfWeek.Friday, "10:00", "16:00")]));
        await SettingsActionAsync(b.Id, s => s.SaveOpeningHoursAsync([]));

        Assert.Equal([Range(DayOfWeek.Monday, "08:00", "12:00")], (await SettingsAsync(a.Id, s => s.GetOpeningHoursAsync())).ToList());
        Assert.Empty(await SettingsAsync(null, s => s.GetOpeningHoursAsync()));
    }

    // ---- Questions fréquentes --------------------------------------------------------------------------

    private async Task<Guid[]> AddThreeAsync(Guid tenantId)
    {
        var first = await SettingsAsync(tenantId, s => s.AddFaqAsync("Q1 ?", "R1"));
        var second = await SettingsAsync(tenantId, s => s.AddFaqAsync("Q2 ?", "R2"));
        var third = await SettingsAsync(tenantId, s => s.AddFaqAsync("Q3 ?", "R3"));
        return [first.Id, second.Id, third.Id];
    }

    private async Task<List<string>> QuestionsAsync(Guid tenantId) =>
        (await SettingsAsync(tenantId, s => s.ListFaqAsync())).Select(f => f.Question).ToList();

    [Fact]
    public async Task New_questions_are_added_at_the_end_in_order()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");

        await AddThreeAsync(tenant.Id);

        var list = await SettingsAsync(tenant.Id, s => s.ListFaqAsync());
        Assert.Equal(["Q1 ?", "Q2 ?", "Q3 ?"], list.Select(f => f.Question).ToList());
        Assert.Equal([0, 1, 2], list.Select(f => f.SortOrder).ToList());
        Assert.Equal("R2", list[1].Answer);
    }

    [Fact]
    public async Task A_question_can_be_edited_and_deleted()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var ids = await AddThreeAsync(tenant.Id);

        var updated = await SettingsAsync(tenant.Id, s => s.UpdateFaqAsync(ids[1], " Q2 bis ? ", " R2 bis "));
        var deleted = await SettingsAsync(tenant.Id, s => s.DeleteFaqAsync(ids[0]));

        Assert.NotNull(updated);
        Assert.Equal("Q2 bis ?", updated.Question);
        Assert.True(deleted);
        Assert.Equal(["Q2 bis ?", "Q3 ?"], await QuestionsAsync(tenant.Id));
    }

    [Fact]
    public async Task An_invalid_edit_changes_nothing()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var ids = await AddThreeAsync(tenant.Id);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            SettingsAsync(tenant.Id, s => s.UpdateFaqAsync(ids[0], "Nouvelle question ?", "")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            SettingsAsync(tenant.Id, s => s.AddFaqAsync("   ", "Réponse")));

        Assert.Equal(["Q1 ?", "Q2 ?", "Q3 ?"], await QuestionsAsync(tenant.Id));
    }

    [Fact]
    public async Task Questions_move_up_and_down_one_step()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var ids = await AddThreeAsync(tenant.Id);

        Assert.True(await SettingsAsync(tenant.Id, s => s.MoveFaqAsync(ids[2], up: true)));
        Assert.Equal(["Q1 ?", "Q3 ?", "Q2 ?"], await QuestionsAsync(tenant.Id));

        Assert.True(await SettingsAsync(tenant.Id, s => s.MoveFaqAsync(ids[0], up: false)));
        Assert.Equal(["Q3 ?", "Q1 ?", "Q2 ?"], await QuestionsAsync(tenant.Id));

        var orders = (await SettingsAsync(tenant.Id, s => s.ListFaqAsync())).Select(f => f.SortOrder).ToList();
        Assert.Equal([0, 1, 2], orders);
    }

    [Fact]
    public async Task Moving_past_either_end_does_nothing()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var ids = await AddThreeAsync(tenant.Id);

        Assert.True(await SettingsAsync(tenant.Id, s => s.MoveFaqAsync(ids[0], up: true)));
        Assert.True(await SettingsAsync(tenant.Id, s => s.MoveFaqAsync(ids[2], up: false)));

        Assert.Equal(["Q1 ?", "Q2 ?", "Q3 ?"], await QuestionsAsync(tenant.Id));
    }

    [Fact]
    public async Task Order_stays_clean_after_a_deletion()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var ids = await AddThreeAsync(tenant.Id);
        await SettingsAsync(tenant.Id, s => s.DeleteFaqAsync(ids[1]));

        var added = await SettingsAsync(tenant.Id, s => s.AddFaqAsync("Q4 ?", "R4"));
        await SettingsAsync(tenant.Id, s => s.MoveFaqAsync(added.Id, up: true));

        Assert.Equal(["Q1 ?", "Q4 ?", "Q3 ?"], await QuestionsAsync(tenant.Id));
        Assert.Equal([0, 1, 2], (await SettingsAsync(tenant.Id, s => s.ListFaqAsync())).Select(f => f.SortOrder).ToList());
    }

    [Fact]
    public async Task Unknown_questions_are_reported_not_thrown()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        var unknown = Guid.NewGuid();

        Assert.Null(await SettingsAsync(tenant.Id, s => s.UpdateFaqAsync(unknown, "Q ?", "R")));
        Assert.False(await SettingsAsync(tenant.Id, s => s.DeleteFaqAsync(unknown)));
        Assert.False(await SettingsAsync(tenant.Id, s => s.MoveFaqAsync(unknown, up: true)));
    }

    [Fact]
    public async Task The_number_of_questions_is_capped()
    {
        var tenant = await Database.SeedTenantAsync("Boutique");
        for (var i = 0; i < FaqEntry.MaxPerTenant; i++)
        {
            var n = i;
            await SettingsAsync(tenant.Id, s => s.AddFaqAsync($"Question {n} ?", "Réponse"));
        }

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            SettingsAsync(tenant.Id, s => s.AddFaqAsync("Une de trop ?", "Réponse")));

        Assert.Contains(FaqEntry.MaxPerTenant.ToString(), ex.Message);
        Assert.Equal(FaqEntry.MaxPerTenant, (await SettingsAsync(tenant.Id, s => s.ListFaqAsync())).Count);
    }

    [Fact]
    public async Task Questions_are_isolated_between_tenants()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var idsOfA = await AddThreeAsync(a.Id);

        Assert.Empty(await SettingsAsync(b.Id, s => s.ListFaqAsync()));
        Assert.Null(await SettingsAsync(b.Id, s => s.UpdateFaqAsync(idsOfA[0], "Piraté ?", "Oui")));
        Assert.False(await SettingsAsync(b.Id, s => s.DeleteFaqAsync(idsOfA[0])));
        Assert.False(await SettingsAsync(b.Id, s => s.MoveFaqAsync(idsOfA[1], up: true)));
        Assert.Empty(await SettingsAsync(null, s => s.ListFaqAsync()));

        // Les 50 du plafond sont comptés par entreprise : B peut ajouter pendant que A a déjà des questions.
        await SettingsAsync(b.Id, s => s.AddFaqAsync("Q de B ?", "R"));

        Assert.Equal(["Q1 ?", "Q2 ?", "Q3 ?"], await QuestionsAsync(a.Id));
        Assert.Equal(["Q de B ?"], await QuestionsAsync(b.Id));
    }
}
