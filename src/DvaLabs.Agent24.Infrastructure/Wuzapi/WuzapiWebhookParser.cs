using System.Globalization;
using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Wuzapi;

public enum WuzapiEventKind { Message, Connected, Disconnected, LoggedOut, PairSuccess, Other }

/// <param name="Message">Renseigné pour un message exploitable ; sinon <paramref name="IgnoredReason"/> dit pourquoi il est écarté.</param>
public sealed record WuzapiParsedEvent(WuzapiEventKind Kind, InboundChannelMessage? Message, string? IgnoredReason);

/// <summary>
/// Lit le corps JSON d'un webhook Wuzapi : { type, event: { Info, Message }, userID, instanceName }.
/// La casse des champs de « Info » (issus de whatsmeow) n'est pas documentée : lecture insensible à la casse.
/// </summary>
public static class WuzapiWebhookParser
{
    private static readonly string[] CaptionHolders = ["imageMessage", "videoMessage", "documentMessage"];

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
        if (text.Length == 0 && message is JsonElement m && m.ValueKind == JsonValueKind.Object && OnlyNonContent(m))
            return Ignored("no_content");

        var receivedAt = DateTimeOffset.TryParse(info.Str("Timestamp"), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var ts) ? ts.ToUniversalTime() : now.ToUniversalTime();

        var parsed = new InboundChannelMessage(channelExternalId, chat, info.Str("PushName"), id, text, receivedAt);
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
