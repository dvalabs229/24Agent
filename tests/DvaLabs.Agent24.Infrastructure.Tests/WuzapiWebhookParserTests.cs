using System.Text;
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
}
