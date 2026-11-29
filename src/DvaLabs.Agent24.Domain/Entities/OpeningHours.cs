using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Une plage d'ouverture (une ligne = une plage ; plusieurs plages par jour possibles, ex. 08:00–12:00 puis 14:00–18:00).
/// Un jour sans plage est un jour fermé. Les heures sont en minutes depuis minuit (0 à 1440, voir <see cref="TimeOfDayText"/>),
/// dans le fuseau de l'entreprise. Les règles entre plages (chevauchement, maximum par jour) sont dans <see cref="OpeningSchedule"/>.
/// </summary>
public sealed class OpeningHours : TenantEntity
{
    public DayOfWeek Day { get; private set; }
    public int OpensAtMinute { get; private set; }
    public int ClosesAtMinute { get; private set; }

    // Les paramètres portent le nom exact des propriétés : c'est ce qui permet à EF Core de construire l'entité.
    public OpeningHours(Guid tenantId, DayOfWeek day, int opensAtMinute, int closesAtMinute) : base(tenantId)
    {
        OpeningSchedule.ValidateRange(day, opensAtMinute, closesAtMinute);
        Day = day;
        OpensAtMinute = opensAtMinute;
        ClosesAtMinute = closesAtMinute;
    }

    public OpeningRange ToRange() => new(Day, OpensAtMinute, ClosesAtMinute);
}
