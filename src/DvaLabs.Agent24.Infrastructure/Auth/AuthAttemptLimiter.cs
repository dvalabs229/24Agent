using System.Security.Cryptography;
using System.Text;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Auth;

/// <summary>
/// Limiteur de tentatives d'authentification en mémoire (singleton, fenêtre glissante, comme SendRateLimiter).
/// Deux clés par tentative : action + IP, et action + e-mail normalisé haché (l'adresse ne reste jamais en mémoire en clair).
/// Limite : l'état est propre à l'instance et perdu au redémarrage ; en multi-instances, chaque instance compte de son côté
/// (le verrouillage Identity et l'état en base des codes restent la référence).
/// </summary>
public sealed class AuthAttemptLimiter : IAuthAttemptLimiter
{
    private static readonly long SweepIntervalTicks = TimeSpan.FromMinutes(1).Ticks;

    private sealed class Bucket(long windowTicks)
    {
        public long WindowTicks { get; } = windowTicks;
        public Queue<long> Hits { get; } = new();
    }

    private readonly AuthLimitsOptions _options;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, Bucket> _buckets = new();
    // Verrou unique : le trafic d'authentification est faible, et l'atomicité IP + e-mail doit être exacte.
    private readonly object _gate = new();
    private long _nextSweep;

    public AuthAttemptLimiter(IOptions<AuthLimitsOptions> options, TimeProvider clock)
    {
        _options = options.Value;
        _clock = clock;

        var errors = _options.Validate();
        if (errors.Count > 0)
            throw new InvalidOperationException("Configuration AuthLimits invalide : " + string.Join(" ", errors));
    }

    public AuthLimitResult TryAcquire(AuthAction action, string? ipAddress, string? email)
    {
        var policy = _options.For(action);
        var windowTicks = TimeSpan.FromSeconds(policy.WindowSeconds).Ticks;
        var now = _clock.GetUtcNow().UtcTicks;

        var ipKey = $"{action}|ip|{ClientAddress.Key(ipAddress)}";
        var emailHash = HashEmail(email);
        var emailKey = emailHash is null ? null : $"{action}|email|{emailHash}";

        lock (_gate)
        {
            Sweep(now);

            var ip = GetBucket(ipKey, windowTicks, now);
            var mail = emailKey is null ? null : GetBucket(emailKey, windowTicks, now);

            var retryTicks = 0L;
            var allowed = true;
            if (ip.Hits.Count >= policy.MaxPerIp)
            {
                allowed = false;
                retryTicks = Math.Max(retryTicks, ip.Hits.Peek() + windowTicks - now);
            }
            if (mail is not null && mail.Hits.Count >= policy.MaxPerEmail)
            {
                allowed = false;
                retryTicks = Math.Max(retryTicks, mail.Hits.Peek() + windowTicks - now);
            }

            // Refus : rien n'est consommé, le blocage se termine exactement une fenêtre après la plus ancienne tentative.
            if (!allowed)
                return new AuthLimitResult(false, TimeSpan.FromTicks(Math.Max(0, retryTicks)));

            ip.Hits.Enqueue(now);
            mail?.Hits.Enqueue(now);
            return AuthLimitResult.Permitted;
        }
    }

    /// <summary>Retourne le seau (créé au besoin) débarrassé de ses tentatives sorties de la fenêtre. Sous verrou.</summary>
    private Bucket GetBucket(string key, long windowTicks, long now)
    {
        if (!_buckets.TryGetValue(key, out var bucket))
        {
            bucket = new Bucket(windowTicks);
            _buckets[key] = bucket;
        }

        Prune(bucket, now);
        return bucket;
    }

    private static void Prune(Bucket bucket, long now)
    {
        while (bucket.Hits.Count > 0 && now - bucket.Hits.Peek() >= bucket.WindowTicks)
            bucket.Hits.Dequeue();
    }

    /// <summary>Retire les seaux vides au plus une fois par minute : sans cela, des adresses aléatoires feraient grossir la mémoire. Sous verrou.</summary>
    private void Sweep(long now)
    {
        if (now < _nextSweep) return;
        _nextSweep = now + SweepIntervalTicks;

        List<string>? expired = null;
        foreach (var (key, bucket) in _buckets)
        {
            Prune(bucket, now);
            if (bucket.Hits.Count == 0)
                (expired ??= new List<string>()).Add(key);
        }

        if (expired is null) return;
        foreach (var key in expired)
            _buckets.Remove(key);
    }

    /// <summary>SHA-256 de l'e-mail normalisé comme Identity (espaces retirés, majuscules invariantes). Null si vide.</summary>
    private static string? HashEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var normalized = email.Trim().ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }
}
