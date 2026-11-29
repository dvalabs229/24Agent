using System.Text;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain.Common;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Knowledge;

/// <summary>
/// Lecture de la connaissance de l'entreprise pour l'agent. Lecture seule, filtrée par le tenant courant
/// (filtre global d'AppDbContext) : l'agent d'un tenant ne voit jamais les données d'un autre.
/// Les textes des sections sont mis en forme ici, par le code ; les horaires et les dates sont calculés ici,
/// jamais par le modèle. <paramref name="clock"/> est facultatif (horloge système par défaut).
/// </summary>
public sealed class KnowledgeReader(AppDbContext db, TimeProvider? clock = null) : IKnowledgeReader
{
    public const int MaxResults = 10;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<IReadOnlyList<ProductInfo>> SearchProductsAsync(string? query, int take = 5, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, MaxResults);

        var items = await db.CatalogItems.AsNoTracking()
            .NotArchived()
            .Matching(query)
            .InDisplayOrder()
            .Take(take)
            .ToListAsync(ct);

        return items.Select(ToInfo).ToList();
    }

    public async Task<ProductInfo?> GetProductAsync(Guid id, CancellationToken ct = default)
    {
        var item = await db.CatalogItems.AsNoTracking()
            .NotArchived()
            .FirstOrDefaultAsync(i => i.Id == id, ct);

        return item is null ? null : ToInfo(item);
    }

    public async Task<IReadOnlyList<SectionSummary>> ListSectionsAsync(CancellationToken ct = default)
    {
        var profile = await LoadProfileAsync(ct);
        var hasHours = await db.OpeningHours.AsNoTracking().AnyAsync(ct);
        var hasFaq = await db.FaqEntries.AsNoTracking().AnyAsync(ct);

        return KnowledgeSections.All
            .Select(s => new SectionSummary(s, s switch
            {
                KnowledgeSection.Hours => hasHours,
                KnowledgeSection.Faq => hasFaq,
                _ => ProfileText(profile, s) is not null
            }))
            .ToList();
    }

    public async Task<SectionContent> GetSectionAsync(KnowledgeSection section, CancellationToken ct = default)
    {
        string? text;
        switch (section)
        {
            case KnowledgeSection.Hours:
                var ranges = await LoadRangesAsync(ct);
                text = ranges.Count == 0 ? null : FormatHours(new OpeningSchedule(ranges));
                break;

            case KnowledgeSection.Faq:
                var entries = await db.FaqEntries.AsNoTracking()
                    .OrderBy(f => f.SortOrder).ThenBy(f => f.CreatedAt).ThenBy(f => f.Id)
                    .ToListAsync(ct);
                text = entries.Count == 0 ? null : FormatFaq(entries);
                break;

            default:
                text = ProfileText(await LoadProfileAsync(ct), section);
                break;
        }

        return new SectionContent(section, text is not null, text);
    }

    public async Task<OpeningStatus> GetOpeningStatusAsync(DateTimeOffset? at = null, CancellationToken ct = default)
    {
        var timeZoneId = await db.CompanyProfiles.AsNoTracking()
            .Select(p => p.TimeZoneId)
            .FirstOrDefaultAsync(ct);
        var ranges = await LoadRangesAsync(ct);

        var zone = CompanyTimeZones.Resolve(timeZoneId);
        return new OpeningSchedule(ranges).GetStatus(at ?? _clock.GetUtcNow(), zone);
    }

    private Task<CompanyProfile?> LoadProfileAsync(CancellationToken ct) =>
        db.CompanyProfiles.AsNoTracking().FirstOrDefaultAsync(ct);

    private async Task<List<OpeningRange>> LoadRangesAsync(CancellationToken ct)
    {
        var rows = await db.OpeningHours.AsNoTracking().ToListAsync(ct);
        return rows.Select(r => r.ToRange()).ToList();
    }

    /// <summary>Texte d'une section stockée dans le profil ; null si elle est vide (ou s'il n'y a pas de profil).</summary>
    private static string? ProfileText(CompanyProfile? profile, KnowledgeSection section)
    {
        if (profile is null) return null;

        return section switch
        {
            KnowledgeSection.About => FormatAbout(profile),
            KnowledgeSection.Tone => profile.Tone,
            KnowledgeSection.Rules => profile.NeverPromise,
            KnowledgeSection.Delivery => profile.Delivery,
            KnowledgeSection.Payment => profile.Payment,
            KnowledgeSection.Policies => profile.Policies,
            _ => null
        };
    }

    private static string? FormatAbout(CompanyProfile profile)
    {
        var lines = new List<string>();
        if (profile.DisplayName is not null) lines.Add($"Nom : {profile.DisplayName}");
        if (profile.About is not null) lines.Add($"Présentation : {profile.About}");
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    private static string FormatHours(OpeningSchedule schedule)
    {
        var sb = new StringBuilder("Horaires d'ouverture (heure locale de l'entreprise) :");
        foreach (var day in OpeningSchedule.MondayFirst())
        {
            var ranges = schedule.RangesOn(day);
            sb.Append('\n').Append(OpeningSchedule.DayName(day)).Append(" : ");
            sb.Append(ranges.Count == 0
                ? "fermé"
                : string.Join(", ", ranges.Select(OpeningSchedule.Describe)));
        }

        return sb.ToString();
    }

    private static string FormatFaq(IReadOnlyList<FaqEntry> entries) =>
        string.Join("\n\n", entries.Select(e => $"Question : {e.Question}\nRéponse : {e.Answer}"));

    private static ProductInfo ToInfo(CatalogItem i) => new(
        i.Id, i.Name, i.Kind, i.Category, i.Description, i.Price, i.Currency, i.IsAvailable, i.StockQuantity, i.InStock);
}
