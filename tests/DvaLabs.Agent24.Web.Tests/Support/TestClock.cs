namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>
/// Horloge des tests d'intégration : part de l'heure réelle (les jetons Data Protection et les cookies du framework
/// lisent l'horloge système, les deux restent ainsi cohérents) puis n'avance que sur demande. Sûre entre threads :
/// le serveur de test traite les requêtes sur ses propres threads.
/// </summary>
public sealed class TestClock : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset _now;

    public TestClock() : this(DateTimeOffset.UtcNow)
    {
    }

    public TestClock(DateTimeOffset start) => _now = start;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
            return _now;
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate)
            _now += by;
    }
}
