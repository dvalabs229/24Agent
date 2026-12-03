using System.Text.RegularExpressions;
using DvaLabs.Agent24.Domain.Common;

namespace DvaLabs.Agent24.Domain.Entities;

/// <summary>
/// Pièce jointe d'un message (ADR-019). Cycle de vie : Pending → Ready (fichier stocké) ou Failed ; Failed → Pending par
/// <see cref="Retry"/>. Ready est final. Le téléchargement et le stockage sont faits plus tard par la file de tâches (LA-6) :
/// à la création on ne connaît que la référence du fournisseur, pas encore de fichier.
/// </summary>
public sealed partial class MessageAttachment : TenantEntity
{
    public const int MimeTypeMaxLength = 127;
    public const int FileNameMaxLength = 255;
    public const int StorageKeyMaxLength = 500;
    public const int ProviderReferenceMaxLength = 16000;
    public const int TranscriptMaxLength = 20000;
    public const int DescriptionMaxLength = 4000;

    public Guid MessageId { get; private set; }
    /// <summary>Image, Audio, Document ou Sticker (une vidéo est un Document dont le type MIME commence par « video/ »).</summary>
    public MessageKind Kind { get; private set; }
    public string MimeType { get; private set; }
    public long? SizeBytes { get; private set; }
    /// <summary>Clé dans <c>IMediaStorage</c>, jamais un chemin fourni par l'extérieur ; null tant que le fichier n'est pas stocké.</summary>
    public string? StorageKey { get; private set; }
    /// <summary>Nom d'affichage seulement (jamais utilisé pour construire un chemin).</summary>
    public string? FileName { get; private set; }
    public int? DurationSeconds { get; private set; }
    /// <summary>Données opaques (JSON) pour retélécharger le média chez le fournisseur. Sensibles : jamais dans les journaux ni dans l'interface.</summary>
    public string? ProviderReference { get; private set; }
    public AttachmentProcessingStatus ProcessingStatus { get; private set; }
    /// <summary>Texte d'un message vocal (Audio uniquement).</summary>
    public string? Transcript { get; private set; }
    /// <summary>Description d'un visuel produite par vision (Image, Sticker, Document).</summary>
    public string? Description { get; private set; }
    /// <summary>Fin du traitement : date du passage à Ready ou à Failed.</summary>
    public DateTimeOffset? ProcessedAt { get; private set; }

    public MessageAttachment(Guid tenantId, Guid messageId, MessageKind kind, string mimeType,
        long? sizeBytes = null, string? fileName = null, int? durationSeconds = null,
        string? providerReference = null) : base(tenantId)
    {
        if (messageId == Guid.Empty)
            throw new ArgumentException("Le message est obligatoire.", nameof(messageId));
        if (kind is not (MessageKind.Image or MessageKind.Audio or MessageKind.Document or MessageKind.Sticker))
            throw new ArgumentException("Une pièce jointe est une image, un audio, un document ou un sticker.", nameof(kind));
        if (sizeBytes is < 0)
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "La taille ne peut pas être négative.");
        if (durationSeconds is < 0)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), "La durée ne peut pas être négative.");

        MessageId = messageId;
        Kind = kind;
        MimeType = NormalizeMimeType(mimeType);
        SizeBytes = sizeBytes;
        FileName = NormalizeFileName(fileName);
        DurationSeconds = durationSeconds;
        ProviderReference = JsonRules.NormalizeOptionalJson(providerReference, ProviderReferenceMaxLength, nameof(providerReference));
        ProcessingStatus = AttachmentProcessingStatus.Pending;
    }

    /// <summary>Enregistre le fichier stocké (Pending uniquement).</summary>
    public void StoreFile(string storageKey, long sizeBytes)
    {
        RequirePending();
        if (sizeBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "La taille ne peut pas être négative.");
        StorageKey = NormalizeStorageKey(storageKey);
        SizeBytes = sizeBytes;
    }

    /// <summary>Transcription d'un message vocal (Audio, Pending). Un texte trop long est tronqué : c'est une donnée dérivée.</summary>
    public void SetTranscript(string transcript)
    {
        RequirePending();
        if (Kind != MessageKind.Audio)
            throw new InvalidOperationException("Seul un audio peut avoir une transcription.");
        Transcript = Derived(transcript, TranscriptMaxLength, nameof(transcript));
    }

    /// <summary>Description d'un visuel (Image, Sticker ou Document, Pending). Un texte trop long est tronqué.</summary>
    public void SetDescription(string description)
    {
        RequirePending();
        if (Kind == MessageKind.Audio)
            throw new InvalidOperationException("Un audio se transcrit, il ne se décrit pas.");
        Description = Derived(description, DescriptionMaxLength, nameof(description));
    }

    /// <summary>Pending → Ready. Exige que le fichier soit stocké : une pièce « prête » sans fichier n'a pas de sens.</summary>
    public void MarkReady(DateTimeOffset at)
    {
        RequirePending();
        if (StorageKey is null)
            throw new InvalidOperationException("Le fichier doit être stocké avant de marquer la pièce jointe prête.");
        ProcessingStatus = AttachmentProcessingStatus.Ready;
        ProcessedAt = at.ToUniversalTime();
    }

    /// <summary>Pending → Failed.</summary>
    public void MarkFailed(DateTimeOffset at)
    {
        RequirePending();
        ProcessingStatus = AttachmentProcessingStatus.Failed;
        ProcessedAt = at.ToUniversalTime();
    }

    /// <summary>Failed → Pending : nouvelle tentative. Les éléments déjà produits (fichier, transcription) sont conservés.</summary>
    public void Retry()
    {
        if (ProcessingStatus != AttachmentProcessingStatus.Failed)
            throw new InvalidOperationException("Seule une pièce jointe en échec peut être relancée.");
        ProcessingStatus = AttachmentProcessingStatus.Pending;
        ProcessedAt = null;
    }

    private void RequirePending()
    {
        if (ProcessingStatus != AttachmentProcessingStatus.Pending)
            throw new InvalidOperationException("La pièce jointe n'est plus en cours de traitement.");
    }

    /// <summary>Type MIME en minuscules, sans paramètres (« audio/ogg; codecs=opus » → « audio/ogg »).</summary>
    private static string NormalizeMimeType(string? mimeType)
    {
        var value = (mimeType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
        if (value.Length == 0 || value.Length > MimeTypeMaxLength || !MimeTypePattern().IsMatch(value))
            throw new ArgumentException("Le type MIME est invalide.", nameof(mimeType));
        return value;
    }

    /// <summary>Ne garde que le nom du fichier (pas de dossier) et retire les caractères de contrôle ; vide → null.</summary>
    private static string? NormalizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var name = fileName.Substring(fileName.LastIndexOfAny(new[] { '/', '\\' }) + 1);
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0) return null;
        return name.Length > FileNameMaxLength ? name[..FileNameMaxLength] : name;
    }

    /// <summary>Clé relative : ni absolue, ni « .. », ni « \ », ni caractère de contrôle (empêche de sortir du stockage).</summary>
    private static string NormalizeStorageKey(string? storageKey)
    {
        var key = (storageKey ?? string.Empty).Trim();
        var valid = key.Length is > 0 and <= StorageKeyMaxLength
                    && !key.StartsWith('/')
                    && !key.Contains('\\')
                    && !key.Any(char.IsControl)
                    && !key.Split('/').Any(segment => segment.Length == 0 || segment is "." or "..");
        if (!valid)
            throw new ArgumentException("La clé de stockage est invalide.", nameof(storageKey));
        return key;
    }

    private static string Derived(string? text, int maxLength, string paramName)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
            throw new ArgumentException("Le texte est vide.", paramName);
        return value.Length > maxLength ? value[..maxLength] : value;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9!#$&^_.+-]*/[a-z0-9][a-z0-9!#$&^_.+-]*$")]
    private static partial Regex MimeTypePattern();
}
