namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Dernière demande de réinitialisation pour une ADRESSE (jamais pour un compte) : le délai de renvoi doit s'appliquer
/// de la même façon que l'adresse ait un compte ou non, sinon il révélerait quelles adresses existent (ADR-015).
/// Seul le HMAC de l'adresse normalisée est conservé, jamais l'adresse. Non tenant (utilisé avant toute connexion).
/// <see cref="LastRequestedAt"/> est un jeton de concurrence : de deux demandes simultanées, une seule obtient le créneau.
/// </summary>
public sealed class PasswordResetThrottle
{
    /// <summary>HMAC-SHA256 en hexadécimal : 64 caractères.</summary>
    public const int AddressHashLength = 64;

    public string AddressHash { get; private set; }
    public DateTimeOffset LastRequestedAt { get; private set; }

    // Réservé à EF Core.
    private PasswordResetThrottle()
    {
        AddressHash = string.Empty;
    }

    public PasswordResetThrottle(string addressHash, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(addressHash) || addressHash.Length != AddressHashLength)
            throw new ArgumentException($"Le hachage de l'adresse doit faire {AddressHashLength} caractères.", nameof(addressHash));

        AddressHash = addressHash;
        LastRequestedAt = now.ToUniversalTime(); // Npgsql n'accepte que des DateTimeOffset en UTC pour timestamptz.
    }

    /// <summary>Temps restant avant la prochaine demande permise ; <see cref="TimeSpan.Zero"/> si le délai est écoulé.</summary>
    public TimeSpan RemainingCooldown(DateTimeOffset now, TimeSpan cooldown)
    {
        var wait = LastRequestedAt + cooldown - now;
        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }

    /// <summary>Enregistre une nouvelle demande (le délai repart de zéro).</summary>
    public void MarkRequested(DateTimeOffset now) => LastRequestedAt = now.ToUniversalTime();
}
