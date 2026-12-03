using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Les événements entrants sont relus en JSON par le traitement (anciens ExternalEvent.Payload) : les charges utiles écrites avant LA-1
/// (sans type ni pièces jointes) doivent rester lisibles.
/// </summary>
public sealed class InboundChannelEventTests
{
    [Fact]
    public void A_payload_written_before_v2_is_still_read_as_a_text_message()
    {
        const string legacy = """{"ChannelExternalId":"a24-x","SenderExternalId":"22961000000@s.whatsapp.net","SenderDisplayName":"Awa","ExternalMessageId":"M1","Text":"Bonjour","ReceivedAt":"2026-11-29T10:00:00+00:00"}""";

        var evt = JsonSerializer.Deserialize<InboundChannelEvent>(legacy)!;

        Assert.Equal("Bonjour", evt.Text);
        Assert.Equal(MessageKind.Text, evt.Kind);
        Assert.NotNull(evt.Attachments);
        Assert.Empty(evt.Attachments);
    }

    [Fact]
    public void Kind_and_attachments_survive_a_round_trip()
    {
        var original = new InboundChannelEvent("a24-x", "22961000000@s.whatsapp.net", "Awa", "M2", "Légende",
            new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero))
        {
            Kind = MessageKind.Image,
            Attachments = [new AttachmentRef(MessageKind.Image, "image/jpeg", "media-1", "{\"Url\":\"u\"}", null, 100, null)],
        };

        var copy = JsonSerializer.Deserialize<InboundChannelEvent>(JsonSerializer.Serialize(original))!;

        Assert.Equal(MessageKind.Image, copy.Kind);
        var attachment = Assert.Single(copy.Attachments);
        Assert.Equal("image/jpeg", attachment.MimeType);
        Assert.Equal("media-1", attachment.ProviderMediaId);
        Assert.Equal("{\"Url\":\"u\"}", attachment.ProviderData);
        Assert.Equal(100, attachment.SizeBytes);
    }
}
