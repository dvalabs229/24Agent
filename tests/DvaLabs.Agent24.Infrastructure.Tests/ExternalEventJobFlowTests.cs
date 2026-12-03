using System.Text;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Channels;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Jobs;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>
/// Webhook -> ExternalEvent -> tâche ProcessExternalEvent -> worker -> conversation (LA-4b, ADR-020), sur le conteneur de
/// services de l'application (un scope par opération) et la vraie file.
/// </summary>
public sealed class ExternalEventJobFlowTests : IDisposable
{
    private readonly List<JobHarness> _harnesses = [];
    private readonly WuzapiInstanceKeys _keys = new(WuzapiTestSupport.Options());

    public void Dispose()
    {
        foreach (var h in _harnesses) h.Dispose();
    }

    private IChannelConnector WuzapiConnector()
    {
        var options = WuzapiTestSupport.Options();
        return new WuzapiChannelConnector(
            WuzapiTestSupport.Client(new FakeWuzapiHandler(), options),
            new WuzapiInstanceKeys(options),
            new SendRateLimiter(options, TimeProvider.System),
            options,
            NullLogger<WuzapiChannelConnector>.Instance);
    }

    private JobHarness NewHarness(IChannelConnector connector)
    {
        var h = new JobHarness(configure: services =>
        {
            services.AddSingleton<IInboxNotifier>(new InboxNotifier(NullLogger<InboxNotifier>.Instance));
            services.AddSingleton(_keys);
            services.AddScoped<IChannelConnectorRegistry>(_ => new ChannelConnectorRegistry([connector]));
            services.AddScoped<ExternalEventProcessor>();
            services.AddScoped<IJobHandler, ProcessExternalEventJobHandler>();
            services.AddScoped<WuzapiWebhookHandler>();
        });
        _harnesses.Add(h);
        return h;
    }

    private static async Task<Channel> SeedChannelAsync(JobHarness h, Tenant tenant)
    {
        var channel = new Channel(tenant.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal");
        channel.SetExternalId(WuzapiInstanceKeys.InstanceName(channel.Id));
        await using var db = h.Database.CreateContext(tenant.Id);
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        return channel;
    }

    private static string MessageJson(string id, string text) =>
        "{\"type\":\"Message\",\"event\":{\"Info\":{\"ID\":\"" + id + "\",\"Chat\":\"22961000000@s.whatsapp.net\","
        + "\"IsFromMe\":false,\"IsGroup\":false,\"PushName\":\"Awa\",\"Timestamp\":\"2026-11-28T19:30:00+01:00\"},"
        + "\"Message\":{\"conversation\":\"" + text + "\"}}}";

    private async Task<WebhookOutcome> SendWebhookAsync(JobHarness h, Guid channelId, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var signature = WuzapiSignature.Compute(_keys.HmacKeyFor(WuzapiInstanceKeys.InstanceName(channelId)), body);
        await using var scope = h.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<WuzapiWebhookHandler>()
            .HandleAsync(channelId, body, signature, CancellationToken.None);
    }

    private static async Task<ExternalEvent> SeedEventAsync(JobHarness h, Tenant tenant, Channel channel, string payload)
    {
        var evt = new ExternalEvent(tenant.Id, ExternalEventSource.Channel, channel.Id, "Message", "MSG1", payload, JobHarness.T0);
        await using var db = h.Database.CreateContext(tenant.Id);
        db.ExternalEvents.Add(evt);
        await db.SaveChangesAsync();
        return evt;
    }

    private static Task<bool> EnqueueForAsync(JobHarness h, Guid tenantId, ExternalEvent evt, Guid channelId) =>
        h.EnqueueAsync(ProcessExternalEventJob.Type, ProcessExternalEventJob.Payload(evt.Id), tenantId,
            serializationKey: ProcessExternalEventJob.SerializationKey(ExternalEventSource.Channel, channelId),
            dedupKey: ProcessExternalEventJob.DedupKey(evt.Id));

    [Fact]
    public async Task A_webhook_becomes_a_conversation_through_the_queue()
    {
        var h = NewHarness(WuzapiConnector());
        var tenant = await h.Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(h, tenant);

        Assert.Equal(WebhookOutcome.Accepted, await SendWebhookAsync(h, channel.Id, MessageJson("3EB01", "Bonjour")));
        // Réponse rapide : rien n'est encore traité.
        await using (var before = h.Database.CreateContext(tenant.Id))
            Assert.Empty(await before.Messages.ToListAsync());

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(1, 0, 0, 0), result);
        await using var read = h.Database.CreateContext(tenant.Id);
        Assert.True((await read.ExternalEvents.SingleAsync()).IsProcessed);
        var message = await read.Messages.SingleAsync();
        Assert.Equal("Bonjour", message.Text);
        Assert.Equal("3EB01", message.ExternalMessageId);
        Assert.Equal(1, await read.Conversations.CountAsync());
        var job = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Succeeded, job.Status);
        Assert.Equal("{}", job.Payload);
    }

    [Fact]
    public async Task A_replayed_webhook_gives_one_event_one_job_and_one_message()
    {
        var h = NewHarness(WuzapiConnector());
        var tenant = await h.Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(h, tenant);
        var json = MessageJson("3EB02", "Bonjour");

        Assert.Equal(WebhookOutcome.Accepted, await SendWebhookAsync(h, channel.Id, json));
        Assert.Equal(WebhookOutcome.Duplicate, await SendWebhookAsync(h, channel.Id, json));
        await h.NewWorker().RunOnceAsync(CancellationToken.None);
        // Livraison tardive, après le traitement : toujours un doublon.
        Assert.Equal(WebhookOutcome.Duplicate, await SendWebhookAsync(h, channel.Id, json));
        var second = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(0, second.Total);
        await using var read = h.Database.CreateContext(tenant.Id);
        Assert.Single(await read.ExternalEvents.ToListAsync());
        Assert.Single(await h.ReadAllAsync());
        Assert.Equal(1, await read.Messages.CountAsync());
    }

    [Fact]
    public async Task A_message_ignored_by_the_connector_is_closed_without_creating_anything()
    {
        var h = NewHarness(WuzapiConnector());
        var tenant = await h.Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(h, tenant);
        // Un événement de type « Other » reçu en base (ex. ancien enregistrement) : le connecteur l'écarte.
        var evt = await SeedEventAsync(h, tenant, channel, "{\"type\":\"Presence\",\"event\":{}}");
        await EnqueueForAsync(h, tenant.Id, evt, channel.Id);

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(1, 0, 0, 0), result);
        await using var read = h.Database.CreateContext(tenant.Id);
        Assert.True((await read.ExternalEvents.SingleAsync()).IsProcessed);
        Assert.Equal(0, await read.Conversations.CountAsync());
        Assert.Equal(0, await read.Messages.CountAsync());
    }

    [Fact]
    public async Task A_pending_event_stored_before_la_4b_is_still_processed()
    {
        var h = NewHarness(WuzapiConnector());
        var tenant = await h.Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(h, tenant);
        // Ancien format : message déjà normalisé (la migration crée la tâche de ces événements).
        var legacy = new InboundChannelEvent(channel.ExternalId!, InboxTestBase.Phone1, "Awa", "OLD1", "Ancien", InboxTestBase.T0);
        var evt = await SeedEventAsync(h, tenant, channel, System.Text.Json.JsonSerializer.Serialize(legacy));
        await EnqueueForAsync(h, tenant.Id, evt, channel.Id);

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(1, 0, 0, 0), result);
        await using var read = h.Database.CreateContext(tenant.Id);
        Assert.Equal("Ancien", (await read.Messages.SingleAsync()).Text);
    }

    [Fact]
    public async Task A_failing_event_is_retried_then_abandoned_without_leaking_content()
    {
        var h = NewHarness(new ThrowingConnector());
        var tenant = await h.Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(h, tenant);
        var evt = await SeedEventAsync(h, tenant, channel, "{}");
        await EnqueueForAsync(h, tenant.Id, evt, channel.Id);

        for (var attempt = 1; attempt <= JobWorker.MaxAttempts; attempt++)
        {
            var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

            var expected = attempt < JobWorker.MaxAttempts ? new JobBatchResult(0, 1, 0, 0) : new JobBatchResult(0, 0, 1, 0);
            Assert.Equal(expected, result);
            await using var read = h.Database.CreateContext(tenant.Id);
            var stored = await read.ExternalEvents.SingleAsync();
            Assert.Equal(attempt, stored.Attempts);
            Assert.Equal("InvalidOperationException", stored.LastError);
            Assert.Equal(attempt == JobWorker.MaxAttempts, stored.IsProcessed);
            h.Clock.Advance(JobWorker.RetryDelay(attempt) + TimeSpan.FromSeconds(1));
        }

        var job = await h.ReadSingleAsync();
        Assert.Equal(BackgroundJobStatus.Abandoned, job.Status);
        Assert.Equal(nameof(ExternalEventProcessingException), job.LastError);
        Assert.DoesNotContain("0612345678", job.LastError);
    }

    [Fact]
    public async Task A_job_without_a_readable_event_id_is_closed_without_retry()
    {
        var h = NewHarness(WuzapiConnector());
        var tenant = await h.Database.SeedTenantAsync("A");
        await h.EnqueueAsync(ProcessExternalEventJob.Type, "{}", tenant.Id);
        await h.EnqueueAsync(ProcessExternalEventJob.Type, ProcessExternalEventJob.Payload(Guid.NewGuid()), tenantId: null);

        var result = await h.NewWorker().RunOnceAsync(CancellationToken.None);

        Assert.Equal(new JobBatchResult(2, 0, 0, 0), result);
    }

    [Fact]
    public async Task A_job_of_another_tenant_cannot_process_the_event()
    {
        var h = NewHarness(WuzapiConnector());
        var a = await h.Database.SeedTenantAsync("A");
        var b = await h.Database.SeedTenantAsync("B");
        var channel = await SeedChannelAsync(h, a);
        var evt = await SeedEventAsync(h, a, channel, MessageJson("3EB03", "Confidentiel"));
        // La tâche porte le tenant B : l'événement du tenant A reste invisible, donc inchangé.
        await EnqueueForAsync(h, b.Id, evt, channel.Id);

        await h.NewWorker().RunOnceAsync(CancellationToken.None);

        await using var readA = h.Database.CreateContext(a.Id);
        Assert.False((await readA.ExternalEvents.SingleAsync()).IsProcessed);
        Assert.Equal(0, await readA.Messages.CountAsync());
        await using var readB = h.Database.CreateContext(b.Id);
        Assert.Equal(0, await readB.Messages.CountAsync());
    }

    [Fact]
    public void Job_keys_have_a_stable_format()
    {
        var id = Guid.Parse("0197a1b2-0000-7000-8000-000000000001");

        Assert.Equal($"channel:{id}", ProcessExternalEventJob.SerializationKey(ExternalEventSource.Channel, id));
        Assert.Equal($"payment:{id}", ProcessExternalEventJob.SerializationKey(ExternalEventSource.Payment, id));
        Assert.Equal($"external-event:{id}", ProcessExternalEventJob.DedupKey(id));
        Assert.True(ProcessExternalEventJob.TryReadEventId(ProcessExternalEventJob.Payload(id), out var read));
        Assert.Equal(id, read);
        Assert.False(ProcessExternalEventJob.TryReadEventId("pas du json", out _));
        Assert.False(ProcessExternalEventJob.TryReadEventId("{\"externalEventId\":\"x\"}", out _));
        Assert.False(ProcessExternalEventJob.TryReadEventId("[]", out _));
    }

    /// <summary>Connecteur dont la normalisation plante avec un message qui contient une donnée client.</summary>
    private sealed class ThrowingConnector : IChannelConnector
    {
        public ChannelKind Kind => ChannelKind.WhatsApp;
        public ChannelProvider Provider => ChannelProvider.Wuzapi;
        public ChannelCapabilities Capabilities { get; } = new(true, false, false, false, false);

        public InboundNormalization? NormalizeInbound(ReadOnlyMemory<byte> payload, string channelExternalId, DateTimeOffset receivedAt) =>
            throw new InvalidOperationException("client 0612345678 : Bonjour");

        public Task<SendResult> SendAsync(OutboundContent content, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SendTypingAsync(string channelExternalId, string recipientExternalId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Stream> DownloadMediaAsync(string channelExternalId, AttachmentRef attachment, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
