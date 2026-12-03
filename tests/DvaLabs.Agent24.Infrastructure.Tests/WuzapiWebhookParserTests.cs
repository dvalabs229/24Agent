using System.Text;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Wuzapi;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class WuzapiWebhookParserTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);

    private static WuzapiParsedEvent? Parse(string json) =>
        WuzapiWebhookParser.Parse(Encoding.UTF8.GetBytes(json), "a24-test", Now);

    // Concaténation volontaire : les chaînes brutes interpolées gèrent mal les accolades fermantes consécutives.
    private static string MessageJson(string info, string message) =>
        "{\"type\":\"Message\",\"userID\":\"1\",\"instanceName\":\"a24-test\",\"event\":{\"Info\":"
        + info + ",\"Message\":" + message + "}}";

    private const string PrivateInfo =
        """{"ID":"3EB0AAA","Chat":"22961000000@s.whatsapp.net","Sender":"22961000000@s.whatsapp.net","IsFromMe":false,"IsGroup":false,"PushName":"Awa","Timestamp":"2026-11-28T19:30:00+01:00"}""";

    [Fact]
    public void A_text_message_is_normalised()
    {
        var parsed = Parse(MessageJson(PrivateInfo, """{"conversation":"Bonjour, vous êtes ouverts ?"}"""));

        Assert.NotNull(parsed);
        Assert.Equal(WuzapiEventKind.Message, parsed.Kind);
        var message = parsed.Message!;
        Assert.Equal("3EB0AAA", message.ExternalMessageId);
        Assert.Equal("22961000000@s.whatsapp.net", message.SenderExternalId);
        Assert.Equal("Awa", message.SenderDisplayName);
        Assert.Equal("Bonjour, vous êtes ouverts ?", message.Text);
        Assert.Equal("a24-test", message.ChannelExternalId);
        Assert.Equal(TimeSpan.Zero, message.ReceivedAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 18, 30, 0, TimeSpan.Zero), message.ReceivedAt);
    }

    [Fact]
    public void An_extended_text_message_is_read()
    {
        var parsed = Parse(MessageJson(PrivateInfo, """{"extendedTextMessage":{"text":"Voir https://exemple.bj"}}"""));

        Assert.Equal("Voir https://exemple.bj", parsed!.Message!.Text);
    }

    [Fact]
    public void An_image_caption_is_used_as_text()
    {
        var parsed = Parse(MessageJson(PrivateInfo, """{"imageMessage":{"caption":"Le modèle bleu"}}"""));

        Assert.Equal("Le modèle bleu", parsed!.Message!.Text);
    }

    [Fact]
    public void Field_names_are_read_case_insensitively()
    {
        var info = """{"id":"X1","chat":"22961000000@lid","isFromMe":false,"isGroup":false}""";

        var parsed = Parse(MessageJson(info, """{"Conversation":"Salut"}"""));

        Assert.Equal("X1", parsed!.Message!.ExternalMessageId);
        Assert.Equal("22961000000@lid", parsed.Message.SenderExternalId);
        Assert.Equal("Salut", parsed.Message.Text);
    }

    [Fact]
    public void A_jid_serialised_as_an_object_is_supported()
    {
        var info = """{"ID":"X2","Chat":{"User":"22961000000","Server":"s.whatsapp.net"},"IsFromMe":false,"IsGroup":false}""";

        var parsed = Parse(MessageJson(info, """{"conversation":"Salut"}"""));

        Assert.Equal("22961000000@s.whatsapp.net", parsed!.Message!.SenderExternalId);
    }

    [Fact]
    public void A_missing_timestamp_falls_back_to_the_reception_time()
    {
        var info = """{"ID":"X3","Chat":"22961000000@s.whatsapp.net","IsFromMe":false,"IsGroup":false}""";

        var parsed = Parse(MessageJson(info, """{"conversation":"Salut"}"""));

        Assert.Equal(Now, parsed!.Message!.ReceivedAt);
    }

    [Fact]
    public void A_media_message_without_caption_is_kept_with_empty_text()
    {
        var parsed = Parse(MessageJson(PrivateInfo, """{"audioMessage":{"mimetype":"audio/ogg"}}"""));

        Assert.NotNull(parsed!.Message);
        Assert.Equal(string.Empty, parsed.Message.Text);
    }

    [Theory]
    [InlineData("""{"ID":"X","Chat":"22961000000@s.whatsapp.net","IsFromMe":true,"IsGroup":false}""", "from_me")]
    [InlineData("""{"ID":"X","Chat":"1203630@g.us","IsFromMe":false,"IsGroup":true}""", "group")]
    [InlineData("""{"ID":"X","Chat":"1203630@g.us","IsFromMe":false,"IsGroup":false}""", "group")]
    [InlineData("""{"ID":"X","Chat":"status@broadcast","IsFromMe":false,"IsGroup":false}""", "broadcast")]
    [InlineData("""{"Chat":"22961000000@s.whatsapp.net","IsFromMe":false,"IsGroup":false}""", "no_id")]
    public void Messages_we_must_not_answer_are_ignored(string info, string reason)
    {
        var parsed = Parse(MessageJson(info, """{"conversation":"Salut"}"""));

        Assert.Equal(WuzapiEventKind.Message, parsed!.Kind);
        Assert.Null(parsed.Message);
        Assert.Equal(reason, parsed.IgnoredReason);
    }

    [Theory]
    [InlineData("""{"protocolMessage":{"type":0}}""")]
    [InlineData("""{"reactionMessage":{"text":"👍"}}""")]
    [InlineData("""{"senderKeyDistributionMessage":{},"messageContextInfo":{}}""")]
    public void Technical_messages_without_content_are_ignored(string message)
    {
        var parsed = Parse(MessageJson(PrivateInfo, message));

        Assert.Null(parsed!.Message);
        Assert.Equal("no_content", parsed.IgnoredReason);
    }

    [Theory]
    [InlineData("Connected", WuzapiEventKind.Connected)]
    [InlineData("Disconnected", WuzapiEventKind.Disconnected)]
    [InlineData("LoggedOut", WuzapiEventKind.LoggedOut)]
    [InlineData("PairSuccess", WuzapiEventKind.PairSuccess)]
    [InlineData("Presence", WuzapiEventKind.Other)]
    public void Connection_events_are_recognised(string type, WuzapiEventKind expected)
    {
        var parsed = Parse("{\"type\":\"" + type + "\",\"event\":{}}");

        Assert.Equal(expected, parsed!.Kind);
        Assert.Null(parsed.Message);
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("{}")]
    [InlineData("""{"type":""}""")]
    public void Unusable_bodies_return_null(string body)
    {
        Assert.Null(Parse(body));
    }

    // ---- Médias : références seulement, rien n'est téléchargé ----

    private const string ImageMessage =
        """{"imageMessage":{"URL":"https://mmg.whatsapp.net/o1/x","mimetype":"image/jpeg","caption":"Voici la robe","fileSHA256":"U0hB","fileLength":"54321","mediaKey":"S0VZ","directPath":"/o1/x","fileEncSHA256":"RU5D","JPEGThumbnail":"AAAAminiature"}}""";

    [Fact]
    public void An_image_is_referenced_with_its_caption_as_text()
    {
        var message = Parse(MessageJson(PrivateInfo, ImageMessage))!.Message!;

        Assert.Equal("Voici la robe", message.Text);
        Assert.Equal(MessageKind.Image, message.Kind);
        var attachment = Assert.Single(message.Attachments);
        Assert.Equal(MessageKind.Image, attachment.Kind);
        Assert.Equal("image/jpeg", attachment.MimeType);
        Assert.Equal(54321, attachment.SizeBytes); // la taille arrive ici sous forme de chaîne : lecture tolérante
        Assert.Null(attachment.DurationSeconds);
        Assert.Null(attachment.FileName);
    }

    [Fact]
    public void The_provider_data_keeps_only_what_is_needed_to_download_later()
    {
        var attachment = Assert.Single(Parse(MessageJson(PrivateInfo, ImageMessage))!.Message!.Attachments);

        Assert.NotNull(attachment.ProviderData);
        using var data = System.Text.Json.JsonDocument.Parse(attachment.ProviderData!);
        var root = data.RootElement;
        Assert.Equal("https://mmg.whatsapp.net/o1/x", root.GetProperty("Url").GetString());
        Assert.Equal("/o1/x", root.GetProperty("DirectPath").GetString());
        Assert.Equal("S0VZ", root.GetProperty("MediaKey").GetString());
        Assert.Equal("RU5D", root.GetProperty("FileEncSHA256").GetString());
        Assert.Equal("U0hB", root.GetProperty("FileSHA256").GetString());
        // La miniature n'est pas conservée : la charge utile est stockée en base.
        Assert.DoesNotContain("AAAAminiature", attachment.ProviderData);
    }

    [Fact]
    public void A_voice_note_is_an_audio_attachment_with_its_duration()
    {
        var parsed = Parse(MessageJson(PrivateInfo,
            """{"audioMessage":{"URL":"https://mmg.whatsapp.net/a","mimetype":"audio/ogg; codecs=opus","seconds":7,"PTT":true,"fileLength":4096,"mediaKey":"S0VZ","directPath":"/a"}}"""));

        var message = parsed!.Message!;
        Assert.Equal(string.Empty, message.Text);
        Assert.Equal(MessageKind.Audio, message.Kind);
        var attachment = Assert.Single(message.Attachments);
        Assert.Equal("audio/ogg; codecs=opus", attachment.MimeType);
        Assert.Equal(7, attachment.DurationSeconds);
        Assert.Equal(4096, attachment.SizeBytes);
    }

    [Fact]
    public void A_document_keeps_its_file_name()
    {
        var message = Parse(MessageJson(PrivateInfo,
            """{"documentMessage":{"URL":"https://mmg.whatsapp.net/d","mimetype":"application/pdf","fileName":"devis.pdf","caption":"Le devis","fileLength":2048,"directPath":"/d"}}"""))!.Message!;

        Assert.Equal(MessageKind.Document, message.Kind);
        Assert.Equal("Le devis", message.Text);
        Assert.Equal("devis.pdf", Assert.Single(message.Attachments).FileName);
    }

    [Fact]
    public void A_video_is_a_document_whose_mime_type_says_video()
    {
        var message = Parse(MessageJson(PrivateInfo,
            """{"videoMessage":{"URL":"https://mmg.whatsapp.net/v","mimetype":"video/mp4","seconds":12,"directPath":"/v"}}"""))!.Message!;

        Assert.Equal(MessageKind.Document, message.Kind);
        var attachment = Assert.Single(message.Attachments);
        Assert.Equal("video/mp4", attachment.MimeType);
        Assert.Equal(12, attachment.DurationSeconds);
    }

    [Fact]
    public void A_sticker_is_referenced()
    {
        var message = Parse(MessageJson(PrivateInfo,
            """{"stickerMessage":{"URL":"https://mmg.whatsapp.net/s","mimetype":"image/webp","directPath":"/s"}}"""))!.Message!;

        Assert.Equal(MessageKind.Sticker, message.Kind);
        Assert.Equal("image/webp", Assert.Single(message.Attachments).MimeType);
    }

    [Fact]
    public void A_media_without_download_fields_is_still_referenced_without_provider_data()
    {
        var attachment = Assert.Single(Parse(MessageJson(PrivateInfo, """{"imageMessage":{"mimetype":"image/png"}}"""))!.Message!.Attachments);

        Assert.Equal("image/png", attachment.MimeType);
        Assert.Null(attachment.ProviderData);
    }

    [Fact]
    public void A_text_message_has_no_attachment()
    {
        var message = Parse(MessageJson(PrivateInfo, """{"conversation":"Bonjour"}"""))!.Message!;

        Assert.Equal(MessageKind.Text, message.Kind);
        Assert.Empty(message.Attachments);
    }

    [Fact]
    public void An_oversized_duration_is_dropped()
    {
        var attachment = Assert.Single(Parse(MessageJson(PrivateInfo,
            """{"audioMessage":{"mimetype":"audio/ogg","seconds":99999999999}}"""))!.Message!.Attachments);

        Assert.Null(attachment.DurationSeconds);
    }

    [Fact]
    public void An_overlong_file_name_is_truncated()
    {
        var name = new string('n', 400);
        var attachment = Assert.Single(Parse(MessageJson(PrivateInfo,
            "{\"documentMessage\":{\"mimetype\":\"application/pdf\",\"fileName\":\"" + name + "\"}}"))!.Message!.Attachments);

        Assert.Equal(255, attachment.FileName!.Length);
    }
}
