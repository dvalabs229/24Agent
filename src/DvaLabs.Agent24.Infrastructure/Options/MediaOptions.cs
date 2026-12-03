using DvaLabs.Agent24.Application.Media;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DvaLabs.Agent24.Infrastructure.Options;

/// <summary>
/// Section « Media » (ADR-019) : racine du stockage local, secret des URL signées, durée de vie des liens, liste blanche
/// des types MIME et taille maximale par catégorie. Le secret vient des secrets de déploiement (Media__UrlSecret), jamais du dépôt.
/// </summary>
public sealed class MediaOptions
{
    public const string SectionName = "Media";
    public const int UrlSecretMinLength = 32;
    public const int DefaultUrlLifetimeSeconds = 300;
    public const int MinUrlLifetimeSeconds = 30;
    public const int MaxUrlLifetimeSeconds = 3600;
    public const long MaxAllowedBytes = 100L * 1024 * 1024;

    /// <summary>Répertoire racine des fichiers (absolu, ou relatif au répertoire de travail). Obligatoire hors Development.</summary>
    public string RootPath { get; set; } = string.Empty;

    /// <summary>
    /// Secret serveur du HMAC des URL signées : 32 caractères minimum. Le changer invalide aussitôt tous les liens en cours
    /// (sans gravité : ils vivent quelques minutes).
    /// </summary>
    public string UrlSecret { get; set; } = string.Empty;

    /// <summary>Durée de vie d'un lien, en secondes. Courte : le lien est un accès, pas une adresse à conserver. Défaut : 300.</summary>
    public int UrlLifetimeSeconds { get; set; } = DefaultUrlLifetimeSeconds;

    public long MaxImageBytes { get; set; } = 5L * 1024 * 1024;
    public long MaxAudioBytes { get; set; } = 16L * 1024 * 1024;
    public long MaxDocumentBytes { get; set; } = 20L * 1024 * 1024;

    /// <summary>
    /// Types MIME acceptés. Vide = tous ceux de <see cref="MediaTypes.Known"/>. Renseignée, la liste ne peut que restreindre :
    /// un type inconnu de <see cref="MediaTypes.Known"/> n'a pas d'extension de stockage et fait échouer le démarrage.
    /// </summary>
    public string[] AllowedMimeTypes { get; set; } = [];

    public bool HasValidSecret => !string.IsNullOrWhiteSpace(UrlSecret) && UrlSecret.Length >= UrlSecretMinLength;

    /// <summary>Le type MIME (paramètres ignorés) s'il est autorisé, sinon null.</summary>
    public MediaTypeInfo? Resolve(string? mime)
    {
        var info = MediaTypes.FindByMime(mime);
        if (info is null) return null;
        if (AllowedMimeTypes.Length == 0) return info;
        return AllowedMimeTypes.Any(allowed => MediaTypes.Normalize(allowed) == info.Mime) ? info : null;
    }

    public long MaxBytesFor(MediaCategory category) => category switch
    {
        MediaCategory.Image => MaxImageBytes,
        MediaCategory.Audio => MaxAudioBytes,
        _ => MaxDocumentBytes,
    };
}

/// <summary>
/// Contrôle la section « Media » au démarrage (ValidateOnStart) : hors Development, une racine ou un secret manquant
/// empêche l'application de démarrer. En Development, appsettings.Development.json les fournit ; s'ils manquent, le service
/// refusera de s'initialiser à la première utilisation. Les messages nomment les clés, jamais de valeur.
/// </summary>
public sealed class MediaOptionsValidator(IHostEnvironment environment) : IValidateOptions<MediaOptions>
{
    public ValidateOptionsResult Validate(string? name, MediaOptions options)
    {
        var errors = new List<string>();

        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrWhiteSpace(options.RootPath))
                errors.Add("Media:RootPath est obligatoire hors Development.");
            if (!options.HasValidSecret)
                errors.Add($"Media:UrlSecret est obligatoire hors Development et doit contenir au moins {MediaOptions.UrlSecretMinLength} caractères.");
        }
        else if (!string.IsNullOrWhiteSpace(options.UrlSecret) && !options.HasValidSecret)
        {
            errors.Add($"Media:UrlSecret doit contenir au moins {MediaOptions.UrlSecretMinLength} caractères.");
        }

        if (options.UrlLifetimeSeconds is < MediaOptions.MinUrlLifetimeSeconds or > MediaOptions.MaxUrlLifetimeSeconds)
            errors.Add($"Media:UrlLifetimeSeconds doit être compris entre {MediaOptions.MinUrlLifetimeSeconds} et {MediaOptions.MaxUrlLifetimeSeconds}.");

        CheckSize(errors, "Media:MaxImageBytes", options.MaxImageBytes);
        CheckSize(errors, "Media:MaxAudioBytes", options.MaxAudioBytes);
        CheckSize(errors, "Media:MaxDocumentBytes", options.MaxDocumentBytes);

        if (options.AllowedMimeTypes.Any(mime => MediaTypes.FindByMime(mime) is null))
            errors.Add("Media:AllowedMimeTypes contient un type non pris en charge (voir MediaTypes.Known).");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void CheckSize(List<string> errors, string key, long value)
    {
        if (value is < 1 or > MediaOptions.MaxAllowedBytes)
            errors.Add($"{key} doit être compris entre 1 et {MediaOptions.MaxAllowedBytes} octets.");
    }
}
