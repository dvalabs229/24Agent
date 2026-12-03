using System.Text.Json;
using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Channels;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using DvaLabs.Agent24.Infrastructure.Wuzapi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Outillage commun des tests de la boîte de réception : base SQLite, scopes, données de départ.</summary>
public abstract class InboxTestBase : IDisposable
{
    public const string Phone1 = "22961000000@s.whatsapp.net";
    public const string Phone2 = "22961000001@s.whatsapp.net";
    public static readonly DateTimeOffset T0 = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    protected readonly TestDb Database = new();
    protected readonly InboxNotifier Notifier = new(NullLogger<InboxNotifier>.Instance);

    public void Dispose() => Database.Dispose();

    /// <summary>Un contexte + son TenantContext, comme dans un scope de requête ou de worker.</summary>
    protected (AppDbContext Db, TenantContext Tenant) NewScope(Guid? tenantId = null)
    {
        var tenant = new TenantContext();
        if (tenantId is { } id) tenant.Set(id);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Database.Connection).Options;
        return (new AppDbContext(options, tenant), tenant);
    }

    protected async Task<Channel> SeedChannelAsync(Tenant tenant)
    {
        var channel = new Channel(tenant.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal");
        channel.SetExternalId(WuzapiInstanceKeys.InstanceName(channel.Id));
        await using var db = Database.CreateContext(tenant.Id);
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        return channel;
    }

    protected async Task<ExternalEvent> QueueEventAsync(Tenant tenant, Channel channel, string externalMessageId,
        string text, string sender = Phone1, string? name = "Awa", DateTimeOffset? at = null)
    {
        var message = new InboundChannelEvent(channel.ExternalId!, sender, name, externalMessageId, text, at ?? T0);
        return await QueueRawEventAsync(tenant, channel, externalMessageId, JsonSerializer.Serialize(message));
    }

    protected async Task<ExternalEvent> QueueRawEventAsync(Tenant tenant, Channel channel, string externalMessageId, string payload)
    {
        var evt = new ExternalEvent(tenant.Id, ExternalEventSource.Channel, channel.Id, "Message", externalMessageId, payload, DateTimeOffset.UtcNow);
        await using var db = Database.CreateContext(tenant.Id);
        db.ExternalEvents.Add(evt);
        await db.SaveChangesAsync();
        return evt;
    }

    /// <summary>Le connecteur « le payload est déjà un message normalisé » : ces tests portent sur le traitement, pas sur Wuzapi.</summary>
    protected static readonly IChannelConnector Connector = new NormalizedJsonConnector();

    protected ExternalEventProcessor NewProcessor(AppDbContext db, TenantContext tenant) =>
        new(db, tenant, new ChannelConnectorRegistry([Connector]), Notifier, new ManualTimeProvider(T0.AddMinutes(5)),
            NullLogger<ExternalEventProcessor>.Instance);

    protected async Task<ProcessOutcome> ProcessAsync(Tenant tenant, ExternalEvent evt)
    {
        var (db, tenantContext) = NewScope();
        await using (db)
            return await NewProcessor(db, tenantContext).ProcessAsync(evt.Id, tenant.Id);
    }

    /// <summary>Un message entrant de bout en bout (événement + traitement). Renvoie l'identifiant de la conversation.</summary>
    protected async Task<Guid> ReceiveAsync(Tenant tenant, Channel channel, string externalMessageId, string text,
        string sender = Phone1, string? name = "Awa", DateTimeOffset? at = null)
    {
        var evt = await QueueEventAsync(tenant, channel, externalMessageId, text, sender, name, at);
        var outcome = await ProcessAsync(tenant, evt);
        Assert.Equal(ProcessOutcome.Processed, outcome);

        await using var read = Database.CreateContext(tenant.Id);
        var identity = await read.ChannelIdentities.SingleAsync(i => i.ExternalId == sender);
        return (await read.Conversations.SingleAsync(c => c.IdentityId == identity.Id)).Id;
    }
}

/// <summary>
/// Connecteur de test pour WhatsApp/Wuzapi : la charge utile est un <see cref="InboundChannelEvent"/> en JSON ;
/// un contenu illisible est « non exploitable » (null), comme pour un vrai connecteur.
/// </summary>
internal sealed class NormalizedJsonConnector : IChannelConnector
{
    public ChannelKind Kind => ChannelKind.WhatsApp;
    public ChannelProvider Provider => ChannelProvider.Wuzapi;
    public ChannelCapabilities Capabilities { get; } = new(true, false, false, false, false);

    public InboundNormalization? NormalizeInbound(ReadOnlyMemory<byte> payload, string channelExternalId, DateTimeOffset receivedAt)
    {
        try
        {
            var message = JsonSerializer.Deserialize<InboundChannelEvent>(payload.Span);
            return message is null ? null : new InboundNormalization(InboundSignal.Message, message, null);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public Task<SendResult> SendAsync(OutboundContent content, CancellationToken ct = default) => throw new NotSupportedException();
    public Task SendTypingAsync(string channelExternalId, string recipientExternalId, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<Stream> DownloadMediaAsync(string channelExternalId, AttachmentRef attachment, CancellationToken ct = default) => throw new NotSupportedException();
}
