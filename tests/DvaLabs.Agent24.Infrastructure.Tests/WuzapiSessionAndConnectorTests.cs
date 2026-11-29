using System.Net;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class WuzapiChannelSessionServiceTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<(Tenant Tenant, Channel Channel)> SeedAsync(ChannelStatus status = ChannelStatus.Disconnected)
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = new Channel(tenant.Id, ChannelType.WhatsAppUnofficial, "Canal");
        channel.SetExternalId(WuzapiInstanceKeys.InstanceName(channel.Id));
        channel.SetStatus(status);
        await using var db = _db.CreateContext(tenant.Id);
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        return (tenant, channel);
    }

    private (WuzapiChannelSessionService Service, AppDbContext Db) NewService(Guid tenantId, FakeWuzapiHandler handler)
    {
        var options = WuzapiTestSupport.Options();
        var tenantContext = new TenantContext();
        tenantContext.Set(tenantId);
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_db.Connection).Options;
        var db = new AppDbContext(dbOptions, tenantContext);
        var service = new WuzapiChannelSessionService(db, WuzapiTestSupport.Client(handler, options),
            new WuzapiInstanceKeys(options), options, NullLogger<WuzapiChannelSessionService>.Instance);
        return (service, db);
    }

    private const string StatusLoggedIn = """{"connected":true,"loggedIn":true}""";
    private const string StatusPairing = """{"connected":true,"loggedIn":false}""";
    private const string StatusOff = """{"connected":false,"loggedIn":false}""";

    [Fact]
    public async Task A_logged_in_session_is_reported_connected_and_persisted()
    {
        var (tenant, channel) = await SeedAsync(ChannelStatus.Disconnected);
        var handler = new FakeWuzapiHandler().On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusLoggedIn));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.GetStateAsync(channel.Id);

        Assert.Equal(ChannelStatus.Connected, state.Status);
        Assert.Null(state.QrCodeDataUri);
        await using var read = _db.CreateContext(tenant.Id);
        Assert.Equal(ChannelStatus.Connected, (await read.Channels.SingleAsync()).Status);
    }

    [Fact]
    public async Task Pairing_returns_the_qr_code()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = new FakeWuzapiHandler()
            .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusPairing))
            .On("GET /session/qr", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"QRCode":"data:image/png;base64,AAAA"}"""));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.GetStateAsync(channel.Id);

        Assert.Equal(ChannelStatus.Pairing, state.Status);
        Assert.Equal("data:image/png;base64,AAAA", state.QrCodeDataUri);
    }

    [Fact]
    public async Task Pairing_without_a_qr_yet_is_not_an_error()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = new FakeWuzapiHandler()
            .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusPairing))
            .On("GET /session/qr", HttpStatusCode.InternalServerError, WuzapiTestSupport.Error(500, "not connected"));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.GetStateAsync(channel.Id);

        Assert.Equal(ChannelStatus.Pairing, state.Status);
        Assert.Null(state.QrCodeDataUri);
        Assert.Null(state.Error);
    }

    [Fact]
    public async Task A_qr_that_is_not_an_image_data_uri_is_refused()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = new FakeWuzapiHandler()
            .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusPairing))
            .On("GET /session/qr", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"QRCode":"javascript:alert(1)"}"""));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.GetStateAsync(channel.Id);

        Assert.Null(state.QrCodeDataUri);
    }

    [Fact]
    public async Task An_unknown_instance_means_disconnected()
    {
        var (tenant, channel) = await SeedAsync(ChannelStatus.Connected);
        var handler = new FakeWuzapiHandler().On("GET /session/status", HttpStatusCode.Unauthorized, WuzapiTestSupport.Error(401, "unauthorized"));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.GetStateAsync(channel.Id);

        Assert.Equal(ChannelStatus.Disconnected, state.Status);
        await using var read = _db.CreateContext(tenant.Id);
        Assert.Equal(ChannelStatus.Disconnected, (await read.Channels.SingleAsync()).Status);
    }

    [Fact]
    public async Task An_unreachable_wuzapi_keeps_the_known_status_and_reports_an_error()
    {
        var (tenant, channel) = await SeedAsync(ChannelStatus.Connected);
        var handler = new FakeWuzapiHandler { Unreachable = true };
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.GetStateAsync(channel.Id);

        Assert.Equal(ChannelStatus.Connected, state.Status);
        Assert.NotNull(state.Error);
    }

    [Fact]
    public async Task Starting_creates_the_instance_when_it_does_not_exist()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = new FakeWuzapiHandler()
            .On("GET /session/status", HttpStatusCode.Unauthorized, WuzapiTestSupport.Error(401, "unauthorized"))
            .On("POST /admin/users", HttpStatusCode.Created, WuzapiTestSupport.Ok("""{"id":"1"}"""))
            .On("POST /session/connect", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"details":"Connected!"}"""));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        await service.StartAsync(channel.Id);

        Assert.True(handler.Called("POST /admin/users"));
        Assert.True(handler.Called("POST /session/connect"));
        Assert.False(handler.Called("POST /webhook"));

        var create = handler.Requests.First(r => r.Path == "/admin/users");
        var name = WuzapiInstanceKeys.InstanceName(channel.Id);
        var keys = new WuzapiInstanceKeys(WuzapiTestSupport.Options());
        Assert.Equal(WuzapiTestSupport.AdminToken, create.Authorization);
        Assert.Contains($"\"name\":\"{name}\"", create.Body);
        Assert.Contains($"\"token\":\"{keys.TokenFor(name)}\"", create.Body);
        Assert.Contains($"\"hmacKey\":\"{keys.HmacKeyFor(name)}\"", create.Body);
        Assert.Contains($"http://app.test:5080/webhooks/wuzapi/{channel.Id}", create.Body);
        Assert.Contains("Message", create.Body);

        var connect = handler.Requests.First(r => r.Path == "/session/connect");
        Assert.Equal(keys.TokenFor(name), connect.UserToken);
        Assert.Contains("Subscribe", connect.Body);
    }

    [Fact]
    public async Task Starting_an_existing_instance_resyncs_webhook_and_hmac_without_recreating_it()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = new FakeWuzapiHandler()
            .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusOff))
            .On("POST /webhook", HttpStatusCode.OK, WuzapiTestSupport.Ok())
            .On("POST /session/hmac/config", HttpStatusCode.OK, WuzapiTestSupport.HmacSavedBody)
            .On("POST /session/connect", HttpStatusCode.OK, WuzapiTestSupport.Ok());
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        await service.StartAsync(channel.Id);

        Assert.False(handler.Called("POST /admin/users"));
        Assert.True(handler.Called("POST /webhook"));
        Assert.True(handler.Called("POST /session/hmac/config"));
        Assert.True(handler.Called("POST /session/connect"));
    }

    [Fact]
    public async Task Connecting_an_already_connected_session_is_not_an_error()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = new FakeWuzapiHandler()
            .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusLoggedIn))
            .On("POST /webhook", HttpStatusCode.OK, WuzapiTestSupport.Ok())
            .On("POST /session/hmac/config", HttpStatusCode.OK, WuzapiTestSupport.HmacSavedBody)
            .On("POST /session/connect", HttpStatusCode.Conflict, WuzapiTestSupport.Error(409, "already connected"));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.StartAsync(channel.Id);

        Assert.Equal(ChannelStatus.Connected, state.Status);
        Assert.Null(state.Error);
    }

    [Fact]
    public async Task Starting_with_an_unreachable_wuzapi_returns_an_error_instead_of_throwing()
    {
        var (tenant, channel) = await SeedAsync();
        var (service, db) = NewService(tenant.Id, new FakeWuzapiHandler { Unreachable = true });
        await using var dbScope = db;

        var state = await service.StartAsync(channel.Id);

        Assert.Equal(ChannelStatus.Disconnected, state.Status);
        Assert.NotNull(state.Error);
    }

    [Fact]
    public async Task Disconnect_calls_wuzapi_and_reports_the_real_state()
    {
        var (tenant, channel) = await SeedAsync(ChannelStatus.Connected);
        var handler = new FakeWuzapiHandler()
            .On("POST /session/disconnect", HttpStatusCode.OK, WuzapiTestSupport.Ok())
            .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusOff));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var state = await service.DisconnectAsync(channel.Id);

        Assert.True(handler.Called("POST /session/disconnect"));
        Assert.Equal(ChannelStatus.Disconnected, state.Status);
    }

    [Fact]
    public async Task Another_tenant_cannot_drive_the_channel()
    {
        var (_, channel) = await SeedAsync();
        var other = await _db.SeedTenantAsync("B");
        var handler = new FakeWuzapiHandler().On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok(StatusLoggedIn));
        var (service, db) = NewService(other.Id, handler);
        await using var dbScope = db;

        var state = await service.StartAsync(channel.Id);

        Assert.Equal("Canal introuvable.", state.Error);
        Assert.Empty(handler.Requests);
    }
}

public sealed class WuzapiPairingCodeTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<(Tenant Tenant, Channel Channel)> SeedAsync()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = new Channel(tenant.Id, ChannelType.WhatsAppUnofficial, "Canal");
        channel.SetExternalId(WuzapiInstanceKeys.InstanceName(channel.Id));
        await using var db = _db.CreateContext(tenant.Id);
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        return (tenant, channel);
    }

    private (WuzapiChannelSessionService Service, AppDbContext Db) NewService(Guid tenantId, FakeWuzapiHandler handler)
    {
        var options = WuzapiTestSupport.Options();
        var tenantContext = new TenantContext();
        tenantContext.Set(tenantId);
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_db.Connection).Options;
        var db = new AppDbContext(dbOptions, tenantContext);
        var service = new WuzapiChannelSessionService(db, WuzapiTestSupport.Client(handler, options),
            new WuzapiInstanceKeys(options), options, NullLogger<WuzapiChannelSessionService>.Instance);
        return (service, db);
    }

    /// <summary>Instance existante, session démarrée mais non appairée (état attendu avant la demande de code).</summary>
    private static FakeWuzapiHandler PairingReadyHandler() => new FakeWuzapiHandler()
        .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"connected":true,"loggedIn":false}"""))
        .On("GET /session/qr", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"QRCode":"data:image/png;base64,AAAA"}"""))
        .On("POST /webhook", HttpStatusCode.OK, WuzapiTestSupport.Ok())
        .On("POST /session/hmac/config", HttpStatusCode.OK, WuzapiTestSupport.HmacSavedBody)
        .On("POST /session/connect", HttpStatusCode.OK, WuzapiTestSupport.Ok());

    [Fact]
    public async Task A_valid_number_returns_the_linking_code()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = PairingReadyHandler()
            .On("POST /session/pairphone", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"LinkingCode":"ABCD-EFGH"}"""));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var result = await service.RequestPairingCodeAsync(channel.Id, "+229 61 00 00 00");

        Assert.Equal("ABCD-EFGH", result.Code);
        Assert.Null(result.Error);
        var request = handler.Requests.Single(r => r.Path == "/session/pairphone");
        Assert.Contains("\"Phone\":\"22961000000\"", request.Body); // normalisé : chiffres seuls
        var name = WuzapiInstanceKeys.InstanceName(channel.Id);
        Assert.Equal(new WuzapiInstanceKeys(WuzapiTestSupport.Options()).TokenFor(name), request.UserToken);
        Assert.True(handler.Called("POST /session/connect")); // la session est démarrée avant la demande
    }

    [Fact]
    public async Task An_invalid_number_is_refused_without_calling_wuzapi()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = PairingReadyHandler();
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var result = await service.RequestPairingCodeAsync(channel.Id, "pas un numéro");

        Assert.Null(result.Code);
        Assert.NotNull(result.Error);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task The_request_is_retried_while_the_connection_is_not_ready()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = PairingReadyHandler()
            .OnSequence("POST /session/pairphone",
                (HttpStatusCode.InternalServerError, WuzapiTestSupport.Error(500, "not connected")),
                (HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"LinkingCode":"ZZZZ-1111"}""")));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var result = await service.RequestPairingCodeAsync(channel.Id, "22961000000");

        Assert.Equal("ZZZZ-1111", result.Code);
        Assert.Equal(2, handler.Requests.Count(r => r.Path == "/session/pairphone"));
    }

    [Fact]
    public async Task After_three_failures_the_error_is_reported()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = PairingReadyHandler()
            .On("POST /session/pairphone", HttpStatusCode.BadRequest, WuzapiTestSupport.Error(400, "could not pair"));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var result = await service.RequestPairingCodeAsync(channel.Id, "22961000000");

        Assert.Null(result.Code);
        Assert.Equal("could not pair", result.Error);
        Assert.Equal(3, handler.Requests.Count(r => r.Path == "/session/pairphone"));
    }

    [Fact]
    public async Task An_already_connected_channel_gets_no_code()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = new FakeWuzapiHandler()
            .On("GET /session/status", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"connected":true,"loggedIn":true}"""))
            .On("POST /webhook", HttpStatusCode.OK, WuzapiTestSupport.Ok())
            .On("POST /session/hmac/config", HttpStatusCode.OK, WuzapiTestSupport.HmacSavedBody)
            .On("POST /session/connect", HttpStatusCode.Conflict, WuzapiTestSupport.Error(409, "already connected"));
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var result = await service.RequestPairingCodeAsync(channel.Id, "22961000000");

        Assert.Null(result.Code);
        Assert.Equal("Ce canal est déjà connecté.", result.Error);
        Assert.False(handler.Called("POST /session/pairphone"));
    }

    [Fact]
    public async Task A_response_without_a_code_is_an_error()
    {
        var (tenant, channel) = await SeedAsync();
        var handler = PairingReadyHandler().On("POST /session/pairphone", HttpStatusCode.OK, WuzapiTestSupport.Ok());
        var (service, db) = NewService(tenant.Id, handler);
        await using var dbScope = db;

        var result = await service.RequestPairingCodeAsync(channel.Id, "22961000000");

        Assert.Null(result.Code);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task Another_tenant_cannot_request_a_code()
    {
        var (_, channel) = await SeedAsync();
        var other = await _db.SeedTenantAsync("B");
        var handler = PairingReadyHandler();
        var (service, db) = NewService(other.Id, handler);
        await using var dbScope = db;

        var result = await service.RequestPairingCodeAsync(channel.Id, "22961000000");

        Assert.Equal("Canal introuvable.", result.Error);
        Assert.Empty(handler.Requests);
    }
}

public class PairingPhoneNumberTests
{
    [Theory]
    [InlineData("22961000000", "22961000000")]
    [InlineData("+22961000000", "22961000000")]
    [InlineData("+229 61 00 00 00", "22961000000")]
    [InlineData("(229) 61-00-00-00", "22961000000")]
    [InlineData("  229.61.00.00.00 ", "22961000000")]
    public void Common_formats_are_normalised_to_digits(string input, string expected)
    {
        Assert.True(PairingPhoneNumber.TryNormalize(input, out var digits));
        Assert.Equal(expected, digits);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("2296100000a")]
    [InlineData("1234567")]            // trop court
    [InlineData("1234567890123456")]   // trop long (> 15 chiffres)
    [InlineData("229+61000000")]       // « + » seulement au début
    [InlineData("22961000000@s.whatsapp.net")]
    public void Invalid_input_is_refused(string? input)
    {
        Assert.False(PairingPhoneNumber.TryNormalize(input, out var digits));
        Assert.Equal(string.Empty, digits);
    }
}

public class WuzapiChannelConnectorTests
{
    private static (WuzapiChannelConnector Connector, FakeWuzapiHandler Handler) Build(
        Action<WuzapiOptions>? configure = null, FakeWuzapiHandler? handler = null)
    {
        handler ??= new FakeWuzapiHandler()
            .On("POST /chat/send/text", HttpStatusCode.OK, WuzapiTestSupport.Ok("""{"Details":"Sent","Id":"ABC123"}"""))
            .On("POST /chat/presence", HttpStatusCode.OK, WuzapiTestSupport.Ok());
        var options = WuzapiTestSupport.Options(configure);
        var connector = new WuzapiChannelConnector(
            WuzapiTestSupport.Client(handler, options),
            new WuzapiInstanceKeys(options),
            new SendRateLimiter(options, TimeProvider.System),
            options,
            NullLogger<WuzapiChannelConnector>.Instance);
        return (connector, handler);
    }

    private static OutboundChannelMessage Message(string text = "Bonjour !") =>
        new("a24-canal", "22961000000@s.whatsapp.net", text);

    [Fact]
    public async Task A_text_is_sent_with_the_instance_token_and_the_full_jid()
    {
        var (connector, handler) = Build();

        var result = await connector.SendTextAsync(Message());

        Assert.True(result.Success);
        Assert.Equal("ABC123", result.ExternalMessageId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/chat/send/text", request.Path);
        Assert.Equal(new WuzapiInstanceKeys(WuzapiTestSupport.Options()).TokenFor("a24-canal"), request.UserToken);
        Assert.Contains("22961000000@s.whatsapp.net", request.Body);
        Assert.Contains("Bonjour !", request.Body);
    }

    [Fact]
    public async Task The_typing_indicator_is_sent_before_the_message_when_a_delay_is_configured()
    {
        var (connector, handler) = Build(o => { o.TypingDelayBaseMs = 5; o.TypingDelayMaxMs = 10; });

        var result = await connector.SendTextAsync(Message());

        Assert.True(result.Success);
        Assert.Equal(["/chat/presence", "/chat/send/text"], handler.Requests.Select(r => r.Path).ToList());
    }

    [Fact]
    public async Task The_per_minute_cap_blocks_extra_sends_without_calling_wuzapi()
    {
        var (connector, handler) = Build(o => o.MaxSendsPerMinute = 1);

        var first = await connector.SendTextAsync(Message("un"));
        var second = await connector.SendTextAsync(Message("deux"));

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_wuzapi_error_becomes_a_failed_result()
    {
        var handler = new FakeWuzapiHandler().On("POST /chat/send/text", HttpStatusCode.InternalServerError, WuzapiTestSupport.Error(500, "no session"));
        var (connector, _) = Build(handler: handler);

        var result = await connector.SendTextAsync(Message());

        Assert.False(result.Success);
        Assert.Equal("no session", result.Error);
    }

    [Fact]
    public async Task An_unreachable_wuzapi_becomes_a_failed_result()
    {
        var (connector, _) = Build(handler: new FakeWuzapiHandler { Unreachable = true });

        var result = await connector.SendTextAsync(Message());

        Assert.False(result.Success);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_message_is_not_sent(string text)
    {
        var (connector, handler) = Build();

        var result = await connector.SendTextAsync(Message(text));

        Assert.False(result.Success);
        Assert.Empty(handler.Requests);
    }
}
