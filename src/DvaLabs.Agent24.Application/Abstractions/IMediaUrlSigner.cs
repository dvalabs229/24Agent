namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>Contenu d'un jeton valide : le tenant propriétaire, la clé de stockage et l'instant d'expiration.</summary>
public readonly record struct MediaTokenClaims(Guid TenantId, string Key, DateTimeOffset ExpiresAt);

/// <summary>
/// Jetons expirants qui donnent accès à UN fichier (ADR-019) : l'interface lit via des URL signées de courte durée,
/// jamais en accès public. Le jeton lie le tenant et la clé ; il n'est ni modifiable ni transférable à un autre fichier.
/// </summary>
public interface IMediaUrlSigner
{
    /// <summary>
    /// Crée un jeton pour la clé. <paramref name="lifetime"/> : durée de validité (défaut de la configuration, plafonnée à 1 h).
    /// Lève <see cref="ArgumentException"/> si la clé n'appartient pas au tenant : un tenant ne signe jamais le fichier d'un autre.
    /// </summary>
    string CreateToken(Guid tenantId, string key, TimeSpan? lifetime = null);

    /// <summary>Vérifie signature, forme et expiration. Aucune exception : tout jeton invalide renvoie false.</summary>
    bool TryValidate(string? token, out MediaTokenClaims claims);
}
