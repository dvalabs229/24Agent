using System.Text;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Jobs;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class WuzapiWebhookHandlerTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly WuzapiInstanceKeys _keys = new(WuzapiTestSupport.Options());

    public void Dispose() => _db.Dispose();

    /// <summary>Contexte + TenantContext partagés comme dans une requête web (le handler fixe le tenant lui-même).</summary>
    private (AppDbContext Db, TenantContext Tenant) NewRequestScope()
    {
        var tenant = new TenantContext();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_db.Connection).Options;
        return (new AppDbContext(options, tenant), tenant);
    }

    private WuzapiWebhookHandler NewHandler(AppDbContext db, TenantContext tenant) =>
        // La file partage le contexte de la requête, comme dans l'application (événement et tâche enregistrés ensemble).
        new(db, tenant, new JobQueue(db, TimeProvider.System), _keys, TimeProvider.System, NullLogger<WuzapiWebhookHandler>.Instance);

    private async Task<Channel> SeedChannelAsync(Tenant tenant, ChannelStatus status = ChannelStatus.Connected)
    {
        var channel = new Channel(tenant.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal");
        channel.SetExternalId(WuzapiInstanceKeys.InstanceName(channel.Id));
        channel.SetStatus(status);
        await using var db = _db.CreateContext(tenant.Id);
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        return channel;
    }

    private byte[] Signed(Guid channelId, string json, out string signature)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var key = _keys.HmacKeyFor(WuzapiInstanceKeys.InstanceName(channelId));
        signature = WuzapiSignature.Compute(key, body);
        return body;
    }

    private static string MessageJson(string id, string text) =>
        "{\"type\":\"Message\",\"event\":{\"Info\":{\"ID\":\"" + id + "\",\"Chat\":\"22961000000@s.whatsapp.net\","
        + "\"IsFromMe\":false,\"IsGroup\":false,\"PushName\":\"Awa\",\"Timestamp\":\"2026-11-28T19:30:00+01:00\"},"
        + "\"Message\":{\"conversation\":\"" + text + "\"}}}";

    private async Task<WebhookOutcome> SendAsync(Guid channelId, string json, string? overrideSignature = null)
    {
        var body = Signed(channelId, json, out var signature);
        var (db, tenant) = NewRequestScope();
        await using (db)
            return await NewHandler(db, tenant).HandleAsync(channelId, body, overrideSignature ?? signature, CancellationToken.None);
    }

    [Fact]
    public async Task A_signed_message_is_stored_under_the_channel_tenant()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        var outcome = await SendAsync(channel.Id, MessageJson("3EB01", "Bonjour"));

        Assert.Equal(WebhookOutcome.Accepted, outcome);
        await using var read = _db.CreateContext(tenant.Id);
        var stored = Assert.Single(await read.ExternalEvents.ToListAsync());
        Assert.Equal(ExternalEventSource.Channel, stored.Source);
        Assert.Equal(channel.Id, stored.SourceId);
        Assert.Equal(tenant.Id, stored.TenantId);
        Assert.Equal("3EB01", stored.ExternalEventId);
        Assert.Equal("Message", stored.EventType);
        Assert.Contains("Bonjour", stored.Payload);
        Assert.False(stored.IsProcessed);
        Assert.Equal(TimeSpan.Zero, stored.ReceivedAt.Offset);
    }

    [Fact]
    public async Task A_replayed_webhook_creates_no_duplicate()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var json = MessageJson("3EB02", "Bonjour");

        var first = await SendAsync(channel.Id, json);
        var second = await SendAsync(channel.Id, json);

        Assert.Equal(WebhookOutcome.Accepted, first);
        Assert.Equal(WebhookOutcome.Duplicate, second);
        await using var read = _db.CreateContext(tenant.Id);
        var stored = Assert.Single(await read.ExternalEvents.ToListAsync());
        // Un doublon ne crée ni second événement ni seconde tâche.
        var job = Assert.Single(await read.BackgroundJobs.ToListAsync());
        Assert.Equal(ProcessExternalEventJob.DedupKey(stored.Id), job.DedupKey);
    }

    [Fact]
    public async Task A_stored_message_queues_one_job_for_the_channel_and_tenant()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await SendAsync(channel.Id, MessageJson("3EB11", "Bonjour"));

        await using var read = _db.CreateContext(tenant.Id);
        var stored = await read.ExternalEvents.SingleAsync();
        var job = Assert.Single(await read.BackgroundJobs.ToListAsync());
        Assert.Equal(ProcessExternalEventJob.Type, job.Type);
        Assert.Equal(tenant.Id, job.TenantId);
        Assert.Equal($"channel:{channel.Id}", job.SerializationKey);
        Assert.Equal(BackgroundJobStatus.Pending, job.Status);
        Assert.True(ProcessExternalEventJob.TryReadEventId(job.Payload, out var eventId));
        Assert.Equal(stored.Id, eventId);
        // La charge utile de la tâche ne porte jamais le contenu du message.
        Assert.DoesNotContain("Bonjour", job.Payload);
    }

    [Fact]
    public async Task Two_messages_of_the_same_channel_share_the_serialization_key()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        await SendAsync(channel.Id, MessageJson("3EB12", "Un"));
        await SendAsync(channel.Id, MessageJson("3EB13", "Deux"));

        await using var read = _db.CreateContext(tenant.Id);
        var jobs = await read.BackgroundJobs.ToListAsync();
        Assert.Equal(2, jobs.Count);
        Assert.Single(jobs.Select(j => j.SerializationKey).Distinct());
        Assert.Equal(2, jobs.Select(j => j.DedupKey).Distinct().Count());
    }

    [Fact]
    public async Task A_bad_signature_is_rejected_and_nothing_is_stored()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        var outcome = await SendAsync(channel.Id, MessageJson("3EB03", "Pirate"), overrideSignature: "deadbeef");

        Assert.Equal(WebhookOutcome.Unauthorized, outcome);
        await using var read = _db.CreateContext(tenant.Id);
        Assert.Empty(await read.ExternalEvents.ToListAsync());
        Assert.Empty(await read.BackgroundJobs.ToListAsync());
    }

    [Fact]
    public async Task A_missing_signature_is_rejected()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var body = Encoding.UTF8.GetBytes(MessageJson("3EB04", "Salut"));

        var (db, tenantContext) = NewRequestScope();
        await using (db)
        {
            var outcome = await NewHandler(db, tenantContext).HandleAsync(channel.Id, body, null, CancellationToken.None);
            Assert.Equal(WebhookOutcome.Unauthorized, outcome);
        }
    }

    [Fact]
    public async Task A_signature_made_for_another_channel_is_rejected()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channelA = await SeedChannelAsync(tenant);
        var channelB = await SeedChannelAsync(tenant);
        var json = MessageJson("3EB05", "Salut");
        Signed(channelB.Id, json, out var signatureOfB);

        var outcome = await SendAsync(channelA.Id, json, overrideSignature: signatureOfB);

        Assert.Equal(WebhookOutcome.Unauthorized, outcome);
    }

    [Fact]
    public async Task An_unknown_channel_is_not_found()
    {
        var outcome = await SendAsync(Guid.NewGuid(), MessageJson("3EB06", "Salut"));

        Assert.Equal(WebhookOutcome.NotFound, outcome);
    }

    [Fact]
    public async Task Another_tenant_never_sees_the_event()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        var channelA = await SeedChannelAsync(a);
        await SeedChannelAsync(b);

        await SendAsync(channelA.Id, MessageJson("3EB07", "Confidentiel"));

        await using var readB = _db.CreateContext(b.Id);
        Assert.Empty(await readB.ExternalEvents.ToListAsync());
        await using var readA = _db.CreateContext(a.Id);
        Assert.Single(await readA.ExternalEvents.ToListAsync());
    }

    [Fact]
    public async Task Own_messages_are_ignored_but_acknowledged()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var fromMe = MessageJson("3EB08", "Moi").Replace("\"IsFromMe\":false", "\"IsFromMe\":true");

        var outcome = await SendAsync(channel.Id, fromMe);

        Assert.Equal(WebhookOutcome.Ignored, outcome);
        await using var read = _db.CreateContext(tenant.Id);
        Assert.Empty(await read.ExternalEvents.ToListAsync());
        Assert.Empty(await read.BackgroundJobs.ToListAsync());
    }

    [Fact]
    public async Task A_malformed_body_with_a_valid_signature_is_a_bad_request()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);

        var outcome = await SendAsync(channel.Id, "pas du json");

        Assert.Equal(WebhookOutcome.BadRequest, outcome);
    }

    [Theory]
    [InlineData("LoggedOut", ChannelStatus.Connected, ChannelStatus.Disconnected)]
    [InlineData("Disconnected", ChannelStatus.Connected, ChannelStatus.Disconnected)]
    [InlineData("Connected", ChannelStatus.Pairing, ChannelStatus.Connected)]
    [InlineData("PairSuccess", ChannelStatus.Pairing, ChannelStatus.Connected)]
    public async Task Connection_events_update_the_channel_status(string type, ChannelStatus before, ChannelStatus after)
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant, before);

        var outcome = await SendAsync(channel.Id, "{\"type\":\"" + type + "\",\"event\":{}}");

        Assert.Equal(WebhookOutcome.Accepted, outcome);
        await using var read = _db.CreateContext(tenant.Id);
        Assert.Equal(after, (await read.Channels.SingleAsync()).Status);
        // Un changement d'état de session ne passe pas par la file.
        Assert.Empty(await read.ExternalEvents.ToListAsync());
        Assert.Empty(await read.BackgroundJobs.ToListAsync());
    }

    [Fact]
    public async Task A_channel_of_another_provider_is_not_served_by_the_wuzapi_webhook()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = new Channel(tenant.Id, ChannelKind.WhatsApp, ChannelProvider.WhatsAppCloud, "Officiel");
        channel.SetExternalId(WuzapiInstanceKeys.InstanceName(channel.Id));
        await using (var db = _db.CreateContext(tenant.Id))
        {
            db.Channels.Add(channel);
            await db.SaveChangesAsync();
        }

        var outcome = await SendAsync(channel.Id, MessageJson("3EB09", "Bonjour"));

        Assert.Equal(WebhookOutcome.NotFound, outcome);
        await using var read = _db.CreateContext(tenant.Id);
        Assert.Empty(await read.ExternalEvents.ToListAsync());
    }

    [Fact]
    public async Task A_media_message_is_stored_with_its_attachment_references()
    {
        var tenant = await _db.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(tenant);
        var json = "{\"type\":\"Message\",\"event\":{\"Info\":{\"ID\":\"3EB10\",\"Chat\":\"22961000000@s.whatsapp.net\","
            + "\"IsFromMe\":false,\"IsGroup\":false,\"PushName\":\"Awa\",\"Timestamp\":\"2026-11-28T19:30:00+01:00\"},"
            + "\"Message\":{\"imageMessage\":{\"URL\":\"https://mmg.whatsapp.net/o1/x\",\"mimetype\":\"image/jpeg\","
            + "\"caption\":\"Photo\",\"fileLength\":100,\"directPath\":\"/o1/x\",\"mediaKey\":\"S0VZ\"}}}}";

        var outcome = await SendAsync(channel.Id, json);

        Assert.Equal(WebhookOutcome.Accepted, outcome);
        await using var read = _db.CreateContext(tenant.Id);
        var stored = Assert.Single(await read.ExternalEvents.ToListAsync());
        // Le corps brut est conservé tel quel ; la normalisation est celle du connecteur, au traitement.
        var message = WuzapiWebhookParser.Parse(Encoding.UTF8.GetBytes(stored.Payload), "a24-x", DateTimeOffset.UtcNow)!.Message!;
        Assert.Equal("Photo", message.Text);
        Assert.Equal(MessageKind.Image, message.Kind);
        Assert.Equal("image/jpeg", Assert.Single(message.Attachments).MimeType);
    }
}
