using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Web.Services;

namespace DvaLabs.Agent24.Web.Tests;

/// <summary>Pastille affichée à la place du texte pour un média sans légende.</summary>
public sealed class MessageLabelsTests
{
    private static MessageView View(MessageKind kind, params MessageAttachmentView[] attachments) =>
        new(Guid.NewGuid(), MessageDirection.Inbound, MessageSender.Customer, "", DateTimeOffset.UtcNow,
            MessageStatus.Delivered, kind, attachments);

    [Theory]
    [InlineData(MessageKind.Image, "Photo")]
    [InlineData(MessageKind.Audio, "Message vocal")]
    [InlineData(MessageKind.Document, "Document")]
    [InlineData(MessageKind.Sticker, "Sticker")]
    [InlineData(MessageKind.System, "Message système")]
    public void Each_kind_has_its_label(MessageKind kind, string expected)
    {
        Assert.Equal(expected, MessageLabels.MediaChip(View(kind)));
    }

    [Fact]
    public void An_empty_legacy_text_message_is_shown_as_an_attachment()
    {
        Assert.Equal("Pièce jointe", MessageLabels.MediaChip(View(MessageKind.Text)));
    }

    [Fact]
    public void A_voice_message_shows_its_duration()
    {
        var view = View(MessageKind.Audio, new MessageAttachmentView(Guid.NewGuid(), MessageKind.Audio, 7));

        Assert.Equal("Message vocal · 0:07", MessageLabels.MediaChip(view));
    }

    [Fact]
    public void A_photo_never_shows_a_duration()
    {
        var view = View(MessageKind.Image, new MessageAttachmentView(Guid.NewGuid(), MessageKind.Image, 7));

        Assert.Equal("Photo", MessageLabels.MediaChip(view));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(59, "0:59")]
    [InlineData(125, "2:05")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Durations_are_short(int seconds, string expected)
    {
        Assert.Equal(expected, MessageLabels.Duration(seconds));
    }
}
