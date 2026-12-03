using System.Globalization;
using System.Text;
using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

public enum WuzapiEventKind { Message, Connected, Disconnected, LoggedOut, PairSuccess, Other }

/// <param name="Message">Renseigné pour un message exploitable ; sinon <paramref name="IgnoredReason"/> dit pourquoi il est écarté.</param>
public sealed record WuzapiParsedEvent(WuzapiEventKind Kind, InboundChannelEvent? Message, string? IgnoredReason);

/// <summary>
/// Lit le corps JSON d'un webhook Wuzapi : { type, event: { Info, Message }, userID, instanceName }.
/// La casse des champs de « Info » (issus de whatsmeow) n'est pas documentée : lecture insensible à la casse.
/// </summary>
public static class WuzapiWebhookParser
{
    private static readonly string[] CaptionHolders = ["imageMessage", "videoMessage", "documentMessage"];

    // Une vidéo est un Document (docs/08 : pas de type Vidéo) ; son type MIME « video/* » permet de la distinguer plus tard.
    private static readonly (string Holder, MessageKind Kind)[] MediaHolders =
    [
        ("imageMessage", MessageKind.Image),
        ("audioMessage", MessageKind.Audio),
        ("videoMessage", MessageKind.Document),
        ("documentMessage", MessageKind.Document),
        ("stickerMessage", MessageKind.Sticker),
    ];

    // Seuls champs conservés pour un téléchargement ultérieur : (champ whatsmeow, nom attendu par l'API de téléchargement Wuzapi).
    // Tout le reste (miniature JPEG en base64 notamment) est volontairement écarté : la charge utile est stockée en base.
    private static readonly (string Source, string Target)[] DownloadFields =
    [
        ("URL", "Url"),
        ("directPath", "DirectPath"),
        ("mediaKey", "MediaKey"),
        ("fileEncSHA256", "FileEncSHA256"),
        ("fileSHA256", "FileSHA256"),
        ("fileLength", "FileLength"),
        ("mimetype", "Mimetype"),
    ];

    private const int MaxMimeLength = 200;
    private const int MaxFileNameLength = 255;

    private static readonly HashSet<string> NonContentKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "protocolMessage", "senderKeyDistributionMessage", "reactionMessage", "messageContextInfo"
    };

    /// <summary>Null si le corps n'est pas un JSON exploitable (pas de « type »).</summary>
    public static WuzapiParsedEvent? Parse(ReadOnlySpan<byte> body, string channelExternalId, DateTimeOffset now)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body.ToArray()); }
        catch (JsonException) { return null; }

        using (doc)
        {
            JsonElement? root = doc.RootElement;
            var type = root.Str("type");
            if (string.IsNullOrWhiteSpace(type)) return null;

            return type switch
            {
                "Message" => ParseMessage(root, channelExternalId, now),
                "Connected" => new WuzapiParsedEvent(WuzapiEventKind.Connected, null, null),
                "Disconnected" => new WuzapiParsedEvent(WuzapiEventKind.Disconnected, null, null),
                "LoggedOut" => new WuzapiParsedEvent(WuzapiEventKind.LoggedOut, null, null),
                "PairSuccess" => new WuzapiParsedEvent(WuzapiEventKind.PairSuccess, null, null),
                _ => new WuzapiParsedEvent(WuzapiEventKind.Other, null, null),
            };
        }
    }

    private static WuzapiParsedEvent ParseMessage(JsonElement? root, string channelExternalId, DateTimeOffset now)
    {
        static WuzapiParsedEvent Ignored(string reason) => new(WuzapiEventKind.Message, null, reason);

        var evt = root.Prop("event");
        var info = evt.Prop("Info");
        var message = evt.Prop("Message");

        var id = info.Str("ID");
        if (string.IsNullOrWhiteSpace(id)) return Ignored("no_id");

        if (info.Flag("IsFromMe")) return Ignored("from_me");

        var chat = JidToString(info.Prop("Chat")) ?? JidToString(info.Prop("Sender"));
        if (string.IsNullOrWhiteSpace(chat)) return Ignored("no_chat");

        if (info.Flag("IsGroup") || chat.EndsWith("@g.us", StringComparison.Ordinal)) return Ignored("group");
        if (chat.Contains("broadcast", StringComparison.Ordinal) || chat.EndsWith("@newsletter", StringComparison.Ordinal))
            return Ignored("broadcast");

        var text = ExtractText(message);
        var attachments = ExtractAttachments(message);
        if (text.Length == 0 && message is JsonElement m && m.ValueKind == JsonValueKind.Object && OnlyNonContent(m))
            return Ignored("no_content");

        var receivedAt = DateTimeOffset.TryParse(info.Str("Timestamp"), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var ts) ? ts.ToUniversalTime() : now.ToUniversalTime();

        var parsed = new InboundChannelEvent(channelExternalId, chat, info.Str("PushName"), id, text, receivedAt)
        {
            Kind = attachments.Count > 0 ? attachments[0].Kind : MessageKind.Text,
            Attachments = attachments,
        };
        return new WuzapiParsedEvent(WuzapiEventKind.Message, parsed, null);
    }

    private static string ExtractText(JsonElement? message)
    {
        var text = message.Str("conversation");
        if (!string.IsNullOrEmpty(text)) return text;

        text = message.Prop("extendedTextMessage").Str("text");
        if (!string.IsNullOrEmpty(text)) return text;

        foreach (var holder in CaptionHolders)
        {
            text = message.Prop(holder).Str("caption");
            if (!string.IsNullOrEmpty(text)) return text;
        }
        return string.Empty;
    }

    /// <summary>Références des médias présents dans le message, sans rien télécharger.</summary>
    private static List<AttachmentRef> ExtractAttachments(JsonElement? message)
    {
        var attachments = new List<AttachmentRef>();
        foreach (var (holder, kind) in MediaHolders)
        {
            if (message.Prop(holder) is not JsonElement media || media.ValueKind != JsonValueKind.Object) continue;

            JsonElement? fields = media; // les lecteurs tolérants (Str, Long) prennent un JsonElement?
            attachments.Add(new AttachmentRef(
                kind,
                Truncate(fields.Str("mimetype"), MaxMimeLength),
                ProviderMediaId: null, // Wuzapi n'a pas d'identifiant de média : le téléchargement repose sur ProviderData
                ProviderData: BuildProviderData(media),
                FileName: Truncate(fields.Str("fileName"), MaxFileNameLength),
                SizeBytes: fields.Long("fileLength"),
                DurationSeconds: ToInt(fields.Long("seconds"))));
        }
        return attachments;
    }

    private static string? BuildProviderData(JsonElement media)
    {
        using var stream = new MemoryStream();
        var any = false;
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var (source, target) in DownloadFields)
            {
                if (media.Prop(source) is not JsonElement value || value.ValueKind == JsonValueKind.Null) continue;
                writer.WritePropertyName(target);
                value.WriteTo(writer);
                // Le type MIME seul ne permet pas de télécharger : sans autre champ, il n'y a pas de données fournisseur.
                if (source != "mimetype") any = true;
            }
            writer.WriteEndObject();
        }
        return any ? Encoding.UTF8.GetString(stream.ToArray()) : null;
    }

    private static int? ToInt(long? value) => value is >= 0 and <= int.MaxValue ? (int)value.Value : null;

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];

    private static bool OnlyNonContent(JsonElement message)
    {
        foreach (var property in message.EnumerateObject())
        {
            if (!NonContentKeys.Contains(property.Name)) return false;
        }
        return true;
    }

    /// <summary>Un JID peut arriver sous forme de chaîne ou d'objet { User, Server } selon la sérialisation.</summary>
    private static string? JidToString(JsonElement? jid)
    {
        if (jid is not JsonElement element) return null;
        if (element.ValueKind == JsonValueKind.String) return element.GetString();
        if (element.ValueKind == JsonValueKind.Object)
        {
            var user = jid.Str("User");
            var server = jid.Str("Server");
            if (!string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(server)) return $"{user}@{server}";
        }
        return null;
    }
}
