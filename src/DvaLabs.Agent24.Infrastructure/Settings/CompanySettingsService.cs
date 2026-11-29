using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Settings;

/// <summary>
/// Paramètres de l'entreprise du tenant courant (ADR-014). Le filtre global d'AppDbContext isole les tenants ;
/// les écritures sans tenant courant échouent. Les erreurs de saisie viennent du domaine (ArgumentException, message pour l'écran).
/// </summary>
public sealed class CompanySettingsService(AppDbContext db, ITenantContext tenant) : ICompanySettingsService
{
    public async Task<CompanySettingsView> GetAsync(CancellationToken ct = default)
    {
        var profile = await db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(ct);
        if (profile is not null)
            return ToView(profile, profile.DisplayName);

        // Pas encore de profil : valeurs par défaut, et le nom du compte pré-remplit le nom affiché (rien n'est enregistré ici).
        var accountName = tenant.TenantId is { } id
            ? await db.Tenants.AsNoTracking().Where(t => t.Id == id).Select(t => t.Name).FirstOrDefaultAsync(ct)
            : null;

        return new CompanySettingsView(accountName, null, CompanyProfile.DefaultCurrency, CompanyTimeZones.Default,
            null, null, null, null, null);
    }

    public Task SaveGeneralAsync(string? displayName, string? about, string currency, string timeZoneId, CancellationToken ct = default) =>
        SaveProfileAsync(p => p.UpdateGeneral(displayName, about, currency, timeZoneId), ct);

    public Task SaveToneAndRulesAsync(string? tone, string? neverPromise, CancellationToken ct = default) =>
        SaveProfileAsync(p => p.UpdateToneAndRules(tone, neverPromise), ct);

    public Task SaveDeliveryAsync(string? text, CancellationToken ct = default) =>
        SaveProfileAsync(p => p.UpdateDelivery(text), ct);

    public Task SavePaymentAsync(string? text, CancellationToken ct = default) =>
        SaveProfileAsync(p => p.UpdatePayment(text), ct);

    public Task SavePoliciesAsync(string? text, CancellationToken ct = default) =>
        SaveProfileAsync(p => p.UpdatePolicies(text), ct);

    public async Task<IReadOnlyList<OpeningRange>> GetOpeningHoursAsync(CancellationToken ct = default)
    {
        var rows = await db.OpeningHours.AsNoTracking().ToListAsync(ct);
        return new OpeningSchedule(rows.Select(r => r.ToRange())).Ranges;
    }

    public async Task SaveOpeningHoursAsync(IReadOnlyList<OpeningRange> ranges, CancellationToken ct = default)
    {
        var tenantId = RequireTenant();

        // Validation de la semaine entière avant de toucher à la base : une plage invalide ne change rien.
        var schedule = new OpeningSchedule(ranges);

        var existing = await db.OpeningHours.ToListAsync(ct);
        db.OpeningHours.RemoveRange(existing);
        db.OpeningHours.AddRange(schedule.Ranges.Select(r => new OpeningHours(tenantId, r.Day, r.StartMinute, r.EndMinute)));

        // Un seul SaveChanges : suppression et ajouts dans la même transaction.
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<FaqEntryView>> ListFaqAsync(CancellationToken ct = default)
    {
        var rows = await db.FaqEntries.AsNoTracking().InOrder().ToListAsync(ct);
        return rows.Select(f => ToView(f)).ToList();
    }

    public async Task<FaqEntryView> AddFaqAsync(string question, string answer, CancellationToken ct = default)
    {
        var tenantId = RequireTenant();

        var count = await db.FaqEntries.CountAsync(ct);
        if (count >= FaqEntry.MaxPerTenant)
            throw new ArgumentException($"Vous avez atteint la limite de {FaqEntry.MaxPerTenant} questions fréquentes.");

        var last = await db.FaqEntries.MaxAsync(f => (int?)f.SortOrder, ct);
        var entry = new FaqEntry(tenantId, question, answer, (last ?? -1) + 1);

        db.FaqEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        return ToView(entry);
    }

    public async Task<FaqEntryView?> UpdateFaqAsync(Guid id, string question, string answer, CancellationToken ct = default)
    {
        var entry = await db.FaqEntries.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (entry is null) return null;

        entry.Update(question, answer);
        await db.SaveChangesAsync(ct);
        return ToView(entry);
    }

    public async Task<bool> DeleteFaqAsync(Guid id, CancellationToken ct = default)
    {
        var entry = await db.FaqEntries.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (entry is null) return false;

        db.FaqEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> MoveFaqAsync(Guid id, bool up, CancellationToken ct = default)
    {
        var entries = await db.FaqEntries.InOrder().ToListAsync(ct);
        var index = entries.FindIndex(f => f.Id == id);
        if (index < 0) return false;

        var target = up ? index - 1 : index + 1;
        if (target < 0 || target >= entries.Count) return true; // déjà en bout de liste

        (entries[index], entries[target]) = (entries[target], entries[index]);

        // On renumérote de 0 à n-1 : l'ordre reste net même après des suppressions.
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].SortOrder != i)
                entries[i].SetSortOrder(i);
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Applique une modification au profil, en le créant à la première sauvegarde. La modification est appliquée (donc validée)
    /// avant tout ajout au contexte : une saisie invalide ne laisse rien derrière elle. Si deux premières sauvegardes se
    /// croisent, l'index unique en refuse une : on relit le profil créé par l'autre et on réessaie une fois.
    /// </summary>
    private async Task SaveProfileAsync(Action<CompanyProfile> change, CancellationToken ct)
    {
        var tenantId = RequireTenant();

        for (var attempt = 0; ; attempt++)
        {
            var profile = await db.CompanyProfiles.FirstOrDefaultAsync(ct);
            var isNew = profile is null;
            profile ??= new CompanyProfile(tenantId);

            change(profile);
            if (isNew)
                db.CompanyProfiles.Add(profile);

            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException) when (isNew && attempt == 0)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private Guid RequireTenant() =>
        tenant.TenantId ?? throw new InvalidOperationException("Aucun tenant courant.");

    private static CompanySettingsView ToView(CompanyProfile p, string? displayName) => new(
        displayName, p.About, p.Currency, p.TimeZoneId, p.Tone, p.NeverPromise, p.Delivery, p.Payment, p.Policies);

    private static FaqEntryView ToView(FaqEntry f) => new(f.Id, f.Question, f.Answer, f.SortOrder);
}

internal static class FaqQueries
{
    /// <summary>Ordre choisi par l'entreprise ; la date de création puis l'identifiant départagent les égalités.</summary>
    public static IQueryable<FaqEntry> InOrder(this IQueryable<FaqEntry> entries) =>
        entries.OrderBy(f => f.SortOrder).ThenBy(f => f.CreatedAt).ThenBy(f => f.Id);
}
