using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Application.Abstractions;

/// <summary>
/// Ce qu'un fournisseur sait réellement faire (ADR-017). Les valeurs sont honnêtes : une capacité à <c>false</c> signifie que
/// la méthode correspondante du connecteur lève <see cref="NotSupportedException"/>.
/// </summary>
/// <param name="InboundMedia">Les médias entrants sont reconnus et référencés par <c>NormalizeInbound</c>.</param>
/// <param name="OutboundMedia">Le connecteur sait envoyer un média (<see cref="OutboundContent.Media"/>).</param>
/// <param name="TypingIndicator">Le connecteur sait afficher « écrit… » (<c>SendTypingAsync</c>).</param>
/// <param name="ReadReceipts">Le connecteur sait marquer un message comme lu côté client.</param>
/// <param name="RequiresTemplateOutsideWindow">Hors de la fenêtre de 24 h, seul un modèle approuvé peut être envoyé.</param>
public sealed record ChannelCapabilities(
    bool InboundMedia,
    bool OutboundMedia,
    bool TypingIndicator,
    bool ReadReceipts,
    bool RequiresTemplateOutsideWindow);

/// <summary>
/// Référence à une pièce jointe, sans son contenu : le téléchargement est fait plus tard, hors du webhook.
/// Au moins l'un de <paramref name="ProviderMediaId"/> et <paramref name="ProviderData"/> permet de retrouver le média.
/// </summary>
/// <param name="Kind">Image, Audio, Document ou Sticker (une vidéo est un Document dont le type MIME commence par « video/ »).</param>
/// <param name="ProviderMediaId">Identifiant du média chez le fournisseur, si celui-ci en fournit un.</param>
/// <param name="ProviderData">Données opaques (JSON) que seul le connecteur sait relire pour télécharger. Sensibles : jamais dans les journaux.</param>
public sealed record AttachmentRef(
    MessageKind Kind,
    string? MimeType,
    string? ProviderMediaId,
    string? ProviderData,
    string? FileName,
    long? SizeBytes,
    int? DurationSeconds);

/// <summary>
/// Message entrant normalisé, indépendant du fournisseur (Wuzapi, API Cloud officielle…). Les événements enregistrés avant LA-4b (<c>ExternalEvent.Payload</c>)
/// le contiennent encore sérialisé : les champs ajoutés ont des valeurs par défaut pour relire les anciennes charges utiles.
/// </summary>
/// <param name="Text">Texte du message, ou légende du média ; vide s'il n'y en a pas.</param>
public sealed record InboundChannelEvent(
    string ChannelExternalId,
    string SenderExternalId,
    string? SenderDisplayName,
    string ExternalMessageId,
    string Text,
    DateTimeOffset ReceivedAt)
{
    /// <summary>Nature du message : celle de sa première pièce jointe, sinon Text.</summary>
    public MessageKind Kind { get; init; } = MessageKind.Text;

    public IReadOnlyList<AttachmentRef> Attachments { get; init; } = [];
}

/// <summary>Nature d'un événement reçu d'un fournisseur : un message, ou un changement d'état de la session.</summary>
public enum InboundSignal { Message, Connected, Disconnected, LoggedOut, Other }

/// <summary>
/// Résultat de <c>NormalizeInbound</c>. <paramref name="Event"/> n'est renseigné que pour un message exploitable ;
/// s'il est écarté (message envoyé par nous, groupe…), <paramref name="IgnoredReason"/> dit pourquoi.
/// </summary>
public sealed record InboundNormalization(InboundSignal Signal, InboundChannelEvent? Event, string? IgnoredReason);

/// <summary>Un média à envoyer. Le contenu est en mémoire : les tailles sont bornées par l'appelant.</summary>
public sealed record OutboundMedia(MessageKind Kind, string MimeType, byte[] Data, string? FileName);

/// <summary>Contenu à envoyer : du texte, un média, ou les deux (le texte sert alors de légende).</summary>
public sealed record OutboundContent(
    string ChannelExternalId,
    string RecipientExternalId,
    string? Text,
    OutboundMedia? Media = null);

public sealed record SendResult(bool Success, string? ExternalMessageId, string? Error);

/// <summary>
/// Un connecteur par couple (canal, fournisseur). Le reste du système ne connaît que cette interface.
/// Une méthode non prise en charge par le fournisseur le déclare dans <see cref="Capabilities"/> et lève <see cref="NotSupportedException"/>.
/// </summary>
public interface IChannelConnector
{
    ChannelKind Kind { get; }

    ChannelProvider Provider { get; }

    ChannelCapabilities Capabilities { get; }

    /// <summary>
    /// Transforme la charge utile brute reçue du fournisseur. Renvoie null si elle n'est pas exploitable (corps illisible).
    /// Ne télécharge rien et ne touche pas à la base.
    /// </summary>
    /// <param name="channelExternalId">Identifiant du canal côté fournisseur (<c>Channel.ExternalId</c>).</param>
    /// <param name="receivedAt">Date de réception, utilisée si la charge utile n'en porte pas.</param>
    InboundNormalization? NormalizeInbound(ReadOnlyMemory<byte> payload, string channelExternalId, DateTimeOffset receivedAt);

    /// <summary>Envoie le contenu. Les échecs du fournisseur (réseau, refus) sont renvoyés dans le résultat, sans exception.</summary>
    /// <exception cref="NotSupportedException">Un média est joint alors que <see cref="ChannelCapabilities.OutboundMedia"/> est faux.</exception>
    Task<SendResult> SendAsync(OutboundContent content, CancellationToken ct = default);

    /// <summary>Affiche « écrit… » au destinataire. Au mieux : un échec du fournisseur n'est pas une erreur.</summary>
    /// <exception cref="NotSupportedException"><see cref="ChannelCapabilities.TypingIndicator"/> est faux.</exception>
    Task SendTypingAsync(string channelExternalId, string recipientExternalId, CancellationToken ct = default);

    /// <summary>Ouvre le flux du média référencé ; l'appelant le libère.</summary>
    /// <exception cref="NotSupportedException">Le téléchargement n'est pas pris en charge par ce connecteur.</exception>
    Task<Stream> DownloadMediaAsync(string channelExternalId, AttachmentRef attachment, CancellationToken ct = default);
}
