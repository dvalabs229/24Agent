using System.Net;
using System.Text;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Le connecteur Wuzapi face au contrat commun, avec un faux serveur HTTP (aucun réseau).</summary>
public sealed class WuzapiChannelConnectorContractTests : ChannelConnectorContractTests
{
    private const string Customer = "22961000000@s.whatsapp.net";

    private readonly FakeWuzapiHandler _handler = new();
    private readonly WuzapiChannelConnector _connector;

    public WuzapiChannelConnectorContractTests()
    {
        var options = WuzapiTestSupport.Options();
        _connector = new WuzapiChannelConnector(
            WuzapiTestSupport.Client(_handler, options),
            new WuzapiInstanceKeys(options),
            new SendRateLimiter(options, TimeProvider.System),
            options,
            NullLogger<WuzapiChannelConnector>.Instance);
    }

    protected override IChannelConnector Connector => _connector;
    protected override string ChannelExternalId => "a24-contrat";
    protected override string CustomerExternalId => Customer;
    protected override int ProviderRequestCount => _handler.Requests.Count;

    protected override byte[] UnusablePayload => Encoding.UTF8.GetBytes("ceci n'est pas du JSON");

    private static byte[] Webhook(string id, string message) => Encoding.UTF8.GetBytes(
        "{\"type\":\"Message\",\"event\":{\"Info\":{\"ID\":\"" + id + "\",\"Chat\":\"" + Customer + "\","
        + "\"IsFromMe\":false,\"IsGroup\":false,\"PushName\":\"Awa\",\"Timestamp\":\"2026-12-03T10:00:00+01:00\"},"
        + "\"Message\":" + message + "}}");

    protected override byte[] TextPayload(string externalMessageId, string text) =>
        Webhook(externalMessageId, "{\"conversation\":\"" + text + "\"}");

    protected override byte[] ImagePayload(string externalMessageId, string caption) =>
        Webhook(externalMessageId,
            "{\"imageMessage\":{\"URL\":\"https://mmg.whatsapp.net/o1/x\",\"mimetype\":\"image/jpeg\",\"caption\":\"" + caption
            + "\",\"fileLength\":12345,\"directPath\":\"/o1/x\",\"mediaKey\":\"S0VZ\"}}");

    protected override void ArrangeProviderAcceptsSends(string providerMessageId)
    {
        _handler.On("POST /chat/send/text", HttpStatusCode.OK,
            WuzapiTestSupport.Ok("{\"Details\":\"Sent\",\"Id\":\"" + providerMessageId + "\"}"));
        _handler.On("POST /chat/presence", HttpStatusCode.OK, WuzapiTestSupport.Ok());
    }

    protected override void ArrangeProviderRejectsSends() =>
        _handler.On("POST /chat/send/text", HttpStatusCode.InternalServerError, WuzapiTestSupport.Error(500, "no session"));

    protected override void ArrangeProviderUnreachable() => _handler.Unreachable = true;

    // ---- Propres à Wuzapi : capacités déclarées ----

    [Fact]
    public void Wuzapi_declares_what_it_really_implements()
    {
        Assert.Equal(ChannelKind.WhatsApp, Connector.Kind);
        Assert.Equal(ChannelProvider.Wuzapi, Connector.Provider);
        Assert.Equal(new ChannelCapabilities(
            InboundMedia: true,
            OutboundMedia: false,
            TypingIndicator: true,
            ReadReceipts: false,
            RequiresTemplateOutsideWindow: false), Connector.Capabilities);
    }

    [Fact]
    public async Task Typing_is_sent_as_composing_presence_with_the_instance_token()
    {
        ArrangeProviderAcceptsSends("OUT-9");

        await Connector.SendTypingAsync(ChannelExternalId, Customer);

        var request = Assert.Single(_handler.Requests);
        Assert.Equal("/chat/presence", request.Path);
        Assert.Contains("composing", request.Body);
        Assert.Contains(Customer, request.Body);
        Assert.Equal(new WuzapiInstanceKeys(WuzapiTestSupport.Options()).TokenFor(ChannelExternalId), request.UserToken);
    }

    [Fact]
    public void Connection_events_are_exposed_as_signals_without_message()
    {
        var connected = Connector.NormalizeInbound("{\"type\":\"Connected\"}"u8.ToArray(), ChannelExternalId, DateTimeOffset.UtcNow);
        var loggedOut = Connector.NormalizeInbound("{\"type\":\"LoggedOut\"}"u8.ToArray(), ChannelExternalId, DateTimeOffset.UtcNow);

        Assert.Equal(InboundSignal.Connected, connected!.Signal);
        Assert.Null(connected.Event);
        Assert.Equal(InboundSignal.LoggedOut, loggedOut!.Signal);
    }

    [Fact]
    public void A_message_sent_by_ourselves_is_ignored_with_its_reason()
    {
        var payload = Encoding.UTF8.GetBytes(
            "{\"type\":\"Message\",\"event\":{\"Info\":{\"ID\":\"X1\",\"Chat\":\"" + Customer + "\",\"IsFromMe\":true},\"Message\":{\"conversation\":\"écho\"}}}");

        var result = Connector.NormalizeInbound(payload, ChannelExternalId, DateTimeOffset.UtcNow)!;

        Assert.Equal(InboundSignal.Message, result.Signal);
        Assert.Null(result.Event);
        Assert.Equal("from_me", result.IgnoredReason);
    }
}
