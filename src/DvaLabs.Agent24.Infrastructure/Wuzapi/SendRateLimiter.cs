using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

/// <summary>Plafond d'envois par canal sur une minute glissante (garde-fou anti-bannissement). Singleton, en mémoire.</summary>
public sealed class SendRateLimiter(IOptions<WuzapiOptions> options, TimeProvider clock)
{
    private static readonly long WindowTicks = TimeSpan.FromMinutes(1).Ticks;
    private readonly ConcurrentDictionary<string, Queue<long>> _windows = new();

    /// <summary>Réserve un envoi. False si le plafond de la minute est atteint.</summary>
    public bool TryAcquire(string channelKey)
    {
        var max = Math.Max(1, options.Value.MaxSendsPerMinute);
        var now = clock.GetUtcNow().UtcTicks;
        var queue = _windows.GetOrAdd(channelKey, _ => new Queue<long>());

        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= WindowTicks) queue.Dequeue();
            if (queue.Count >= max) return false;
            queue.Enqueue(now);
            return true;
        }
    }
}
