using DvaLabs.Agent24.Application.Common;
using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Web.Services;

/// <summary>
/// Affiche les dates dans le fuseau de l'entreprise, pas celui du serveur (ADR-014). Un exemplaire par circuit Blazor
/// (service « scoped ») : le fuseau est lu une fois par <c>TenantAwareComponentBase</c> à la première page,
/// puis mis à jour par l'écran Paramètres quand l'entreprise le change. Avant le chargement, le fuseau par défaut s'applique.
/// </summary>
public sealed class UiClock
{
    private TimeZoneInfo _zone = CompanyTimeZones.Resolve(null);

    /// <summary>Vrai une fois le fuseau de l'entreprise connu ; sinon le chargement est retenté à la page suivante.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Applique le fuseau de l'entreprise (identifiant de <see cref="CompanyTimeZones"/>).</summary>
    public void Use(string? timeZoneId)
    {
        _zone = CompanyTimeZones.Resolve(timeZoneId);
        IsLoaded = true;
    }

    /// <summary>« 14:05 » pour aujourd'hui, « 28/11 14:05 » sinon.</summary>
    public string Format(DateTimeOffset value) => LocalTimeFormat.Format(value, _zone, DateTimeOffset.UtcNow);
}
