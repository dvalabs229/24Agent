using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Suite de contrat commune à tous les connecteurs (ADR-017) : un nouveau fournisseur hérite de cette classe, fournit son faux
/// serveur et ses charges utiles, et obtient les mêmes vérifications. Les tests s'adaptent aux capacités déclarées :
/// une capacité à faux impose <see cref="NotSupportedException"/>, une capacité à vrai impose un comportement réel.
/// </summary>
public abstract class ChannelConnectorContractTests
{
    protected abstract IChannelConnector Connector { get; }

    protected abstract string ChannelExternalId { get; }

    /// <summary>Identifiant du client dans les charges utiles ci-dessous (expéditeur entrant, destinataire des envois).</summary>
    protected abstract string CustomerExternalId { get; }

    /// <summary>Message texte reçu du client.</summary>
    protected abstract byte[] TextPayload(string externalMessageId, string text);

    /// <summary>Image reçue du client : type MIME « image/jpeg », taille 12345 octets, avec la légende donnée.</summary>
    protected abstract byte[] ImagePayload(string externalMessageId, string caption);

    /// <summary>Corps qui n'est pas une charge utile du fournisseur.</summary>
    protected abstract byte[] UnusablePayload { get; }

    /// <summary>Le faux serveur accepte les envois et renvoie cet identifiant de message.</summary>
    protected abstract void ArrangeProviderAcceptsSends(string providerMessageId);

    /// <summary>Le faux serveur répond par une erreur à tout envoi.</summary>
    protected abstract void ArrangeProviderRejectsSends();

    /// <summary>Le faux serveur est injoignable.</summary>
    protected abstract void ArrangeProviderUnreachable();

    /// <summary>Nombre de requêtes reçues par le faux serveur.</summary>
    protected abstract int ProviderRequestCount { get; }

    /// <summary>Vrai quand le connecteur implémente <c>DownloadMediaAsync</c> ; faux : il doit lever NotSupportedException.</summary>
    protected virtual bool DownloadImplemented => false;

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private InboundNormalization Normalize(byte[] payload) =>
        Connector.NormalizeInbound(payload, ChannelExternalId, Now)
        ?? throw new Xunit.Sdk.XunitException("Charge utile valide non reconnue (null).");

    private OutboundContent Text(string? text = "Bonjour !") => new(ChannelExternalId, CustomerExternalId, text);

    // ---- Identité et capacités ----

    [Fact]
    public void The_connector_declares_a_known_kind_and_provider()
    {
        Assert.True(Enum.IsDefined(Connector.Kind));
        Assert.True(Enum.IsDefined(Connector.Provider));
    }

    [Fact]
    public async Task Download_support_is_consistent_with_the_declared_capability()
    {
        if (DownloadImplemented)
        {
            Assert.True(Connector.Capabilities.InboundMedia);
            return;
        }

        var reference = new AttachmentRef(MessageKind.Image, "image/jpeg", "id", null, null, null, null);
        await Assert.ThrowsAsync<NotSupportedException>(() => Connector.DownloadMediaAsync(ChannelExternalId, reference));
    }

    // ---- Réception ----

    [Fact]
    public void A_text_message_is_normalised()
    {
        var result = Normalize(TextPayload("MSG-1", "Bonjour, vous êtes ouverts ?"));

        Assert.Equal(InboundSignal.Message, result.Signal);
        var evt = Assert.IsType<InboundChannelEvent>(result.Event);
        Assert.Equal("MSG-1", evt.ExternalMessageId);
        Assert.Equal("Bonjour, vous êtes ouverts ?", evt.Text);
        Assert.Equal(CustomerExternalId, evt.SenderExternalId);
        Assert.Equal(ChannelExternalId, evt.ChannelExternalId);
        Assert.Equal(MessageKind.Text, evt.Kind);
        Assert.Empty(evt.Attachments);
    }

    [Fact]
    public void An_image_message_is_normalised_according_to_the_inbound_media_capability()
    {
        var evt = Assert.IsType<InboundChannelEvent>(Normalize(ImagePayload("MSG-2", "Voici la photo")).Event);

        Assert.Equal("Voici la photo", evt.Text);
        if (!Connector.Capabilities.InboundMedia)
        {
            Assert.Empty(evt.Attachments);
            return;
        }

        Assert.Equal(MessageKind.Image, evt.Kind);
        var attachment = Assert.Single(evt.Attachments);
        Assert.Equal(MessageKind.Image, attachment.Kind);
        Assert.Equal("image/jpeg", attachment.MimeType);
        Assert.Equal(12345, attachment.SizeBytes);
        // De quoi retrouver le média plus tard : un identifiant ou des données du fournisseur.
        Assert.False(string.IsNullOrEmpty(attachment.ProviderMediaId) && string.IsNullOrEmpty(attachment.ProviderData));
    }

    [Fact]
    public void Normalising_never_calls_the_provider()
    {
        var before = ProviderRequestCount;

        Normalize(ImagePayload("MSG-3", "Photo"));

        Assert.Equal(before, ProviderRequestCount);
    }

    [Fact]
    public void An_unusable_payload_is_refused_without_exception()
    {
        Assert.Null(Connector.NormalizeInbound(UnusablePayload, ChannelExternalId, Now));
    }

    // ---- Envoi ----

    [Fact]
    public async Task A_text_is_sent_and_the_provider_message_id_is_returned()
    {
        ArrangeProviderAcceptsSends("OUT-1");

        var result = await Connector.SendAsync(Text());

        Assert.True(result.Success);
        Assert.Equal("OUT-1", result.ExternalMessageId);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task A_provider_refusal_is_a_failed_result_not_an_exception()
    {
        ArrangeProviderRejectsSends();

        var result = await Connector.SendAsync(Text());

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public async Task An_unreachable_provider_is_a_failed_result_not_an_exception()
    {
        ArrangeProviderUnreachable();

        var result = await Connector.SendAsync(Text());

        Assert.False(result.Success);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_content_is_not_sent(string? text)
    {
        ArrangeProviderAcceptsSends("OUT-2");
        var before = ProviderRequestCount;

        var result = await Connector.SendAsync(Text(text));

        Assert.False(result.Success);
        Assert.Equal(before, ProviderRequestCount);
    }

    [Fact]
    public async Task A_media_is_refused_with_not_supported_unless_outbound_media_is_declared()
    {
        ArrangeProviderAcceptsSends("OUT-3");
        var media = new OutboundMedia(MessageKind.Image, "image/jpeg", [1, 2, 3], "photo.jpg");
        var content = new OutboundContent(ChannelExternalId, CustomerExternalId, "Légende", media);

        if (Connector.Capabilities.OutboundMedia)
        {
            var result = await Connector.SendAsync(content);
            Assert.True(result.Success);
        }
        else
        {
            var before = ProviderRequestCount;
            await Assert.ThrowsAsync<NotSupportedException>(() => Connector.SendAsync(content));
            Assert.Equal(before, ProviderRequestCount); // refusé avant tout appel au fournisseur
        }
    }

    // ---- Indicateur « écrit… » ----

    [Fact]
    public async Task The_typing_indicator_follows_the_declared_capability()
    {
        ArrangeProviderAcceptsSends("OUT-4");

        if (Connector.Capabilities.TypingIndicator)
            await Connector.SendTypingAsync(ChannelExternalId, CustomerExternalId);
        else
            await Assert.ThrowsAsync<NotSupportedException>(() => Connector.SendTypingAsync(ChannelExternalId, CustomerExternalId));
    }

    [Fact]
    public async Task A_typing_failure_is_never_an_error()
    {
        if (!Connector.Capabilities.TypingIndicator) return; // déjà couvert : NotSupportedException

        ArrangeProviderUnreachable();

        await Connector.SendTypingAsync(ChannelExternalId, CustomerExternalId); // ne doit pas lever
    }
}
