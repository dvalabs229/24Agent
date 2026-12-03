namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// Stockage des fichiers (photos, vocaux, documents) derrière une abstraction (ADR-019) : système de fichiers en
/// développement, stockage compatible S3 en production. La clé renvoyée est la seule référence à conserver (en base) ;
/// elle ne contient jamais de nom fourni par l'utilisateur.
/// </summary>
public interface IMediaStorage
{
    /// <summary>
    /// Enregistre le flux sous le tenant donné et renvoie la clé. Refuse (<see cref="MediaStorageException"/>) un type MIME
    /// hors liste blanche, un contenu vide ou un contenu plus gros que la limite de son type.
    /// </summary>
    Task<string> SaveAsync(Guid tenantId, Stream content, string mimeType, CancellationToken ct = default);

    /// <summary>Ouvre le fichier en lecture ; null s'il n'existe pas. Clé mal formée : <see cref="MediaStorageException"/>.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default);

    /// <summary>Supprime le fichier ; sans effet s'il n'existe déjà plus. Clé mal formée : <see cref="MediaStorageException"/>.</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);
}

public enum MediaRejection
{
    /// <summary>Type MIME absent de la liste blanche.</summary>
    UnsupportedType,
    /// <summary>Contenu plus gros que la limite de son type.</summary>
    TooLarge,
    /// <summary>Contenu vide.</summary>
    Empty,
    /// <summary>Clé qui n'a pas la forme produite par le stockage (dont toute tentative de traversée de répertoire).</summary>
    InvalidKey,
}

/// <summary>Refus du stockage. Le message ne reprend jamais le contenu ni une valeur fournie par l'utilisateur.</summary>
public sealed class MediaStorageException(MediaRejection reason, string message) : Exception(message)
{
    public MediaRejection Reason { get; } = reason;
}
