using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Channels;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class ChannelConnectorRegistryTests
{
    private sealed class StubConnector(ChannelKind kind, ChannelProvider provider) : IChannelConnector
    {
        public ChannelKind Kind => kind;
        public ChannelProvider Provider => provider;
        public ChannelCapabilities Capabilities { get; } = new(false, false, false, false, false);

        public InboundNormalization? NormalizeInbound(ReadOnlyMemory<byte> payload, string channelExternalId, DateTimeOffset receivedAt) =>
            throw new NotSupportedException();

        public Task<SendResult> SendAsync(OutboundContent content, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task SendTypingAsync(string channelExternalId, string recipientExternalId, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<Stream> DownloadMediaAsync(string channelExternalId, AttachmentRef attachment, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void A_connector_is_resolved_by_kind_and_provider()
    {
        var wuzapi = new StubConnector(ChannelKind.WhatsApp, ChannelProvider.Wuzapi);
        var cloud = new StubConnector(ChannelKind.WhatsApp, ChannelProvider.WhatsAppCloud);
        var telegram = new StubConnector(ChannelKind.Telegram, ChannelProvider.TelegramBot);
        var registry = new ChannelConnectorRegistry([wuzapi, cloud, telegram]);

        Assert.Same(wuzapi, registry.Resolve(ChannelKind.WhatsApp, ChannelProvider.Wuzapi));
        Assert.Same(cloud, registry.Resolve(ChannelKind.WhatsApp, ChannelProvider.WhatsAppCloud));
        Assert.True(registry.TryResolve(ChannelKind.Telegram, ChannelProvider.TelegramBot, out var found));
        Assert.Same(telegram, found);
        Assert.Equal(3, registry.All.Count);
    }

    [Fact]
    public void An_unknown_pair_is_not_resolved()
    {
        var registry = new ChannelConnectorRegistry([new StubConnector(ChannelKind.WhatsApp, ChannelProvider.Wuzapi)]);

        Assert.False(registry.TryResolve(ChannelKind.WhatsApp, ChannelProvider.WhatsAppCloud, out var connector));
        Assert.Null(connector);
        Assert.Throws<NotSupportedException>(() => registry.Resolve(ChannelKind.Email, ChannelProvider.Smtp));
    }

    [Fact]
    public void An_empty_registry_resolves_nothing()
    {
        var registry = new ChannelConnectorRegistry([]);

        Assert.Empty(registry.All);
        Assert.False(registry.TryResolve(ChannelKind.WhatsApp, ChannelProvider.Wuzapi, out _));
    }

    [Fact]
    public void Two_connectors_for_the_same_pair_are_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ChannelConnectorRegistry(
            [new StubConnector(ChannelKind.WhatsApp, ChannelProvider.Wuzapi), new StubConnector(ChannelKind.WhatsApp, ChannelProvider.Wuzapi)]));

        Assert.Contains("WhatsApp/Wuzapi", error.Message);
    }
}
