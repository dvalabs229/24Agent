using DvaLabs.Agent24.Domain.Entities;

namespace DvaLabs.Agent24.Domain.Tests;

public class MessageAttachmentTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private static MessageAttachment New(MessageKind kind = MessageKind.Image, string mime = "image/jpeg",
        string? fileName = null, string? providerReference = null, long? size = null, int? duration = null) =>
        new(Tenant, Guid.NewGuid(), kind, mime, size, fileName, duration, providerReference);

    [Fact]
    public void New_attachment_is_pending_without_a_file()
    {
        var a = New(size: 1234, fileName: "photo.jpg", duration: null, providerReference: "{\"id\":\"m1\"}");

        Assert.Equal(AttachmentProcessingStatus.Pending, a.ProcessingStatus);
        Assert.Null(a.StorageKey);
        Assert.Null(a.ProcessedAt);
        Assert.Null(a.Transcript);
        Assert.Null(a.Description);
        Assert.Equal(1234, a.SizeBytes);
        Assert.Equal("photo.jpg", a.FileName);
        Assert.Equal("{\"id\":\"m1\"}", a.ProviderReference);
    }

    [Theory]
    [InlineData(MessageKind.Text)]
    [InlineData(MessageKind.System)]
    [InlineData((MessageKind)99)]
    public void Kind_must_be_a_media(MessageKind kind)
    {
        Assert.Throws<ArgumentException>(() => New(kind));
    }

    [Fact]
    public void Message_and_tenant_are_required()
    {
        Assert.Throws<ArgumentException>(() => new MessageAttachment(Tenant, Guid.Empty, MessageKind.Image, "image/png"));
        Assert.Throws<ArgumentException>(() => new MessageAttachment(Guid.Empty, Guid.NewGuid(), MessageKind.Image, "image/png"));
    }

    [Fact]
    public void Mime_type_is_normalised_without_parameters()
    {
        Assert.Equal("audio/ogg", New(MessageKind.Audio, " Audio/OGG; codecs=opus ").MimeType);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("image")]
    [InlineData("image/")]
    [InlineData("/png")]
    [InlineData("image/jp eg")]
    [InlineData("image/jpeg/extra")]
    public void Invalid_mime_type_is_rejected(string mime)
    {
        Assert.Throws<ArgumentException>(() => New(mime: mime));
    }

    [Fact]
    public void Negative_size_or_duration_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => New(size: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => New(MessageKind.Audio, "audio/ogg", duration: -1));
        Assert.Equal(0, New(size: 0).SizeBytes);
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Users\\awa\\facture.pdf", "facture.pdf")]
    [InlineData("dossier/devis.pdf", "devis.pdf")]
    [InlineData("  rapport.pdf  ", "rapport.pdf")]
    public void File_name_keeps_only_the_name_without_any_folder(string raw, string expected)
    {
        Assert.Equal(expected, New(MessageKind.Document, "application/pdf", raw).FileName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("dossier/")]
    public void Blank_file_name_becomes_null(string? raw)
    {
        Assert.Null(New(MessageKind.Document, "application/pdf", raw).FileName);
    }

    [Fact]
    public void A_long_file_name_is_truncated()
    {
        var a = New(MessageKind.Document, "application/pdf", new string('n', MessageAttachment.FileNameMaxLength + 50));

        Assert.Equal(MessageAttachment.FileNameMaxLength, a.FileName!.Length);
    }

    [Fact]
    public void Provider_reference_must_be_valid_json_and_is_not_echoed_in_errors()
    {
        var ex = Assert.Throws<ArgumentException>(() => New(providerReference: "mediaKey=SECRET"));

        Assert.DoesNotContain("SECRET", ex.Message);
        Assert.Null(New(providerReference: "  ").ProviderReference);
    }

    [Fact]
    public void Store_then_mark_ready_completes_the_attachment()
    {
        var a = New();

        a.StoreFile("tenant-a/2026/12/abc.jpg", 2048);
        a.MarkReady(Now);

        Assert.Equal(AttachmentProcessingStatus.Ready, a.ProcessingStatus);
        Assert.Equal("tenant-a/2026/12/abc.jpg", a.StorageKey);
        Assert.Equal(2048, a.SizeBytes);
        Assert.Equal(Now, a.ProcessedAt);
    }

    [Fact]
    public void Mark_ready_without_a_stored_file_is_rejected()
    {
        var a = New();

        Assert.Throws<InvalidOperationException>(() => a.MarkReady(Now));
        Assert.Equal(AttachmentProcessingStatus.Pending, a.ProcessingStatus);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("/etc/passwd")]
    [InlineData("a/../b")]
    [InlineData("../a")]
    [InlineData("a/./b")]
    [InlineData("a//b")]
    [InlineData("a\\b")]
    [InlineData("a/b/")]
    [InlineData("a\0b")]
    public void Unsafe_storage_keys_are_rejected(string key)
    {
        var a = New();

        Assert.Throws<ArgumentException>(() => a.StoreFile(key, 1));
        Assert.Null(a.StorageKey);
    }

    [Fact]
    public void Store_rejects_a_negative_size()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => New().StoreFile("a/b.jpg", -1));
    }

    [Fact]
    public void Mark_failed_ends_the_processing_and_blocks_further_changes()
    {
        var a = New();

        a.MarkFailed(Now);

        Assert.Equal(AttachmentProcessingStatus.Failed, a.ProcessingStatus);
        Assert.Equal(Now, a.ProcessedAt);
        Assert.Throws<InvalidOperationException>(() => a.StoreFile("a/b.jpg", 1));
        Assert.Throws<InvalidOperationException>(() => a.SetDescription("x"));
        Assert.Throws<InvalidOperationException>(() => a.MarkReady(Now));
        Assert.Throws<InvalidOperationException>(() => a.MarkFailed(Now));
    }

    [Fact]
    public void Retry_brings_a_failed_attachment_back_to_pending_and_keeps_what_was_produced()
    {
        var a = New(MessageKind.Audio, "audio/ogg");
        a.StoreFile("a/b.ogg", 10);
        a.SetTranscript("Bonjour");
        a.MarkFailed(Now);

        a.Retry();

        Assert.Equal(AttachmentProcessingStatus.Pending, a.ProcessingStatus);
        Assert.Null(a.ProcessedAt);
        Assert.Equal("a/b.ogg", a.StorageKey);
        Assert.Equal("Bonjour", a.Transcript);
    }

    [Fact]
    public void Retry_is_only_allowed_from_failed()
    {
        var pending = New();
        Assert.Throws<InvalidOperationException>(() => pending.Retry());

        var ready = New();
        ready.StoreFile("a/b.jpg", 1);
        ready.MarkReady(Now);
        Assert.Throws<InvalidOperationException>(() => ready.Retry());
    }

    [Fact]
    public void Ready_is_final()
    {
        var a = New();
        a.StoreFile("a/b.jpg", 1);
        a.MarkReady(Now);

        Assert.Throws<InvalidOperationException>(() => a.MarkFailed(Now));
        Assert.Throws<InvalidOperationException>(() => a.MarkReady(Now));
        Assert.Throws<InvalidOperationException>(() => a.StoreFile("a/c.jpg", 1));
        Assert.Throws<InvalidOperationException>(() => a.SetDescription("x"));
    }

    [Fact]
    public void Transcript_is_for_audio_only()
    {
        var audio = New(MessageKind.Audio, "audio/ogg");
        audio.SetTranscript("  Bonjour, je voudrais commander.  ");
        Assert.Equal("Bonjour, je voudrais commander.", audio.Transcript);

        Assert.Throws<InvalidOperationException>(() => New(MessageKind.Image).SetTranscript("x"));
    }

    [Fact]
    public void Description_is_for_visuals_only()
    {
        var image = New();
        image.SetDescription("Un sac en cuir marron.");
        Assert.Equal("Un sac en cuir marron.", image.Description);

        New(MessageKind.Sticker, "image/webp").SetDescription("Un pouce levé.");
        New(MessageKind.Document, "application/pdf").SetDescription("Une facture.");
        Assert.Throws<InvalidOperationException>(() => New(MessageKind.Audio, "audio/ogg").SetDescription("x"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_transcript_or_description_is_rejected(string text)
    {
        Assert.Throws<ArgumentException>(() => New(MessageKind.Audio, "audio/ogg").SetTranscript(text));
        Assert.Throws<ArgumentException>(() => New().SetDescription(text));
    }

    [Fact]
    public void Derived_texts_are_truncated_rather_than_rejected()
    {
        var audio = New(MessageKind.Audio, "audio/ogg");
        audio.SetTranscript(new string('a', MessageAttachment.TranscriptMaxLength + 10));
        Assert.Equal(MessageAttachment.TranscriptMaxLength, audio.Transcript!.Length);

        var image = New();
        image.SetDescription(new string('b', MessageAttachment.DescriptionMaxLength + 10));
        Assert.Equal(MessageAttachment.DescriptionMaxLength, image.Description!.Length);
    }

    [Fact]
    public void Dates_are_normalised_to_utc()
    {
        var a = New();
        a.StoreFile("a/b.jpg", 1);

        a.MarkReady(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(1)));

        Assert.Equal(TimeSpan.Zero, a.ProcessedAt!.Value.Offset);
    }
}
