using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// Les paramètres de l'entreprise tels que les écrans les affichent. Sans profil enregistré : valeurs par défaut
/// (devise XOF, fuseau par défaut), et le nom affiché reprend le nom du compte pour pré-remplir le formulaire.
/// </summary>
public sealed record CompanySettingsView(
    string? DisplayName,
    string? About,
    string Currency,
    string TimeZoneId,
    string? Tone,
    string? NeverPromise,
    string? Delivery,
    string? Payment,
    string? Policies);

public sealed record FaqEntryView(Guid Id, string Question, string Answer, int SortOrder);

/// <summary>
/// Gestion des paramètres de l'entreprise courante (écrans de l'application). Chaque enregistrement ne touche que sa
/// section. Les erreurs de saisie lèvent <see cref="ArgumentException"/> avec un message destiné à l'écran.
/// </summary>
public interface ICompanySettingsService
{
    Task<CompanySettingsView> GetAsync(CancellationToken ct = default);

    /// <summary>Nom affiché, présentation, devise par défaut, fuseau horaire (de <see cref="CompanyTimeZones"/>).</summary>
    Task SaveGeneralAsync(string? displayName, string? about, string currency, string timeZoneId, CancellationToken ct = default);

    Task SaveToneAndRulesAsync(string? tone, string? neverPromise, CancellationToken ct = default);

    Task SaveDeliveryAsync(string? text, CancellationToken ct = default);

    Task SavePaymentAsync(string? text, CancellationToken ct = default);

    Task SavePoliciesAsync(string? text, CancellationToken ct = default);

    /// <summary>Les plages d'ouverture, du lundi au dimanche. Aucune plage pour un jour = fermé.</summary>
    Task<IReadOnlyList<OpeningRange>> GetOpeningHoursAsync(CancellationToken ct = default);

    /// <summary>
    /// Remplace tous les horaires d'un coup (la semaine entière est enregistrée ou rien : une plage invalide ne change rien).
    /// Une liste vide efface les horaires (l'agent ne saura plus dire si c'est ouvert).
    /// </summary>
    Task SaveOpeningHoursAsync(IReadOnlyList<OpeningRange> ranges, CancellationToken ct = default);

    /// <summary>Questions fréquentes dans l'ordre choisi par l'entreprise.</summary>
    Task<IReadOnlyList<FaqEntryView>> ListFaqAsync(CancellationToken ct = default);

    /// <summary>Ajoute en fin de liste. Refuse au-delà de <c>FaqEntry.MaxPerTenant</c>.</summary>
    Task<FaqEntryView> AddFaqAsync(string question, string answer, CancellationToken ct = default);

    /// <returns>Null si la question est introuvable.</returns>
    Task<FaqEntryView?> UpdateFaqAsync(Guid id, string question, string answer, CancellationToken ct = default);

    /// <returns>False si la question est introuvable.</returns>
    Task<bool> DeleteFaqAsync(Guid id, CancellationToken ct = default);

    /// <summary>Monte ou descend d'un cran (sans effet en bout de liste). False si la question est introuvable.</summary>
    Task<bool> MoveFaqAsync(Guid id, bool up, CancellationToken ct = default);
}
