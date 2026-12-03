namespace DvaLabs.Agent24.Application.Media;

public enum MediaCategory { Image, Audio, Document }

/// <summary>Un type accepté : type MIME canonique, extension de la clé de stockage et catégorie (qui fixe la taille maximale).</summary>
public sealed record MediaTypeInfo(string Mime, string Extension, MediaCategory Category);

/// <summary>
/// Liste blanche de référence. Le type servi à la lecture se déduit de l'extension de la clé, jamais d'une donnée de
/// l'utilisateur. Ni HTML, ni SVG, ni script : rien qu'un navigateur exécuterait depuis notre domaine.
/// </summary>
public static class MediaTypes
{
    public static readonly IReadOnlyList<MediaTypeInfo> Known =
    [
        new("image/jpeg", "jpg", MediaCategory.Image),
        new("image/png", "png", MediaCategory.Image),
        new("image/webp", "webp", MediaCategory.Image), // dont les stickers WhatsApp
        new("audio/ogg", "ogg", MediaCategory.Audio),   // vocaux WhatsApp (Opus)
        new("audio/mpeg", "mp3", MediaCategory.Audio),
        new("audio/mp4", "m4a", MediaCategory.Audio),
        new("audio/aac", "aac", MediaCategory.Audio),
        new("audio/amr", "amr", MediaCategory.Audio),
        new("application/pdf", "pdf", MediaCategory.Document),
        new("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "docx", MediaCategory.Document),
        new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx", MediaCategory.Document),
        new("text/plain", "txt", MediaCategory.Document),
        new("text/csv", "csv", MediaCategory.Document),
    ];

    /// <summary>Forme canonique d'un type MIME : sans paramètres (« audio/ogg; codecs=opus » → « audio/ogg »), en minuscules.</summary>
    public static string Normalize(string? mime)
    {
        if (string.IsNullOrWhiteSpace(mime)) return string.Empty;
        var separator = mime.IndexOf(';');
        var main = separator >= 0 ? mime[..separator] : mime;
        return main.Trim().ToLowerInvariant();
    }

    public static MediaTypeInfo? FindByMime(string? mime)
    {
        var normalized = Normalize(mime);
        return Known.FirstOrDefault(t => t.Mime == normalized);
    }

    public static MediaTypeInfo? FindByExtension(string? extension) =>
        Known.FirstOrDefault(t => string.Equals(t.Extension, extension, StringComparison.Ordinal));
}
