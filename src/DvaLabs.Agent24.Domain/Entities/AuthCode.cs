using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Code à usage unique envoyé par e-mail (activation du compte, ADR-015). Volontairement NON tenant : il sert avant
/// toute connexion, donc ni filtre ni clé de tenant. Seul le HACHAGE du code est conservé, jamais le code.
/// Un seul code actif par utilisateur et par usage : un renvoi remplace la ligne (<see cref="Reissue"/>), ce qui
/// invalide l'ancien code. <see cref="ConsumedAt"/> est un jeton de concurrence : deux requêtes parallèles ne peuvent
/// pas consommer le même code.
/// </summary>
public sealed class AuthCode : Entity
{
    /// <summary>HMAC-SHA256 en hexadécimal : 64 caractères.</summary>
    public const int CodeHashLength = 64;

    public Guid UserId { get; private set; }
    public AuthCodePurpose Purpose { get; private set; }
    public string CodeHash { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    /// <summary>Essais comptés (réservés avant la comparaison, voir le service d'activation).</summary>
    public int Attempts { get; private set; }
    public DateTimeOffset? ConsumedAt { get; private set; }
    /// <summary>Dernier envoi : sert au délai minimal entre deux envois.</summary>
    public DateTimeOffset LastSentAt { get; private set; }

    // Réservé à EF Core.
    private AuthCode()
    {
        CodeHash = string.Empty;
    }

    public AuthCode(Guid userId, AuthCodePurpose purpose, string codeHash, DateTimeOffset now, TimeSpan validity)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("L'utilisateur est obligatoire.", nameof(userId));
        if (!Enum.IsDefined(purpose))
            throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Usage de code inconnu.");

        UserId = userId;
        Purpose = purpose;
        CodeHash = RequireHash(codeHash);
        Apply(now, validity);
    }

    /// <summary>Un code utilisé ne sert plus.</summary>
    public bool IsConsumed => ConsumedAt is not null;

    /// <summary>Périmé à l'instant exact de l'échéance (un code de 15 minutes vit de 0:00 à 14:59).</summary>
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    /// <summary>Essais épuisés : le code est invalidé, même si l'on saisit ensuite le bon.</summary>
    public bool IsLocked(int maxAttempts) => Attempts >= maxAttempts;

    /// <summary>Remplace le code : nouveau hachage, nouvelle échéance, essais remis à zéro. L'ancien code ne vaut plus rien.</summary>
    public void Reissue(string codeHash, DateTimeOffset now, TimeSpan validity)
    {
        var hash = RequireHash(codeHash); // valider avant de modifier : un échec ne doit rien laisser à moitié changé
        if (validity <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(validity), "La durée de validité doit être positive.");

        CodeHash = hash;
        Attempts = 0;
        ConsumedAt = null;
        Apply(now, validity);
    }

    /// <summary>Marque le code utilisé. Usage unique : consommer deux fois est une erreur de programmation.</summary>
    public void MarkConsumed(DateTimeOffset at)
    {
        if (IsConsumed)
            throw new InvalidOperationException("Ce code a déjà été utilisé.");
        ConsumedAt = at.ToUniversalTime();
    }

    private void Apply(DateTimeOffset now, TimeSpan validity)
    {
        if (validity <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(validity), "La durée de validité doit être positive.");

        // Npgsql n'accepte que des DateTimeOffset en UTC pour timestamptz.
        var utcNow = now.ToUniversalTime();
        LastSentAt = utcNow;
        ExpiresAt = utcNow + validity;
    }

    private static string RequireHash(string codeHash)
    {
        if (string.IsNullOrWhiteSpace(codeHash) || codeHash.Length != CodeHashLength)
            throw new ArgumentException($"Le hachage du code doit faire {CodeHashLength} caractères.", nameof(codeHash));
        return codeHash;
    }
}
