using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Isolation par tenant des clients et des identités de canal (ADR-006, ADR-009), et unicité des identités.</summary>
public sealed class CustomerIsolationTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<(Customer Customer, ChannelIdentity Identity)> AddAsync(Tenant tenant, string name, string externalId)
    {
        var channel = new Channel(tenant.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Canal " + name);
        var customer = new Customer(tenant.Id, name);
        var identity = new ChannelIdentity(tenant.Id, channel.Id, customer.Id, externalId, name);
        await using var db = _db.CreateContext(tenant.Id);
        db.Channels.Add(channel);
        db.Customers.Add(customer);
        db.ChannelIdentities.Add(identity);
        await db.SaveChangesAsync();
        return (customer, identity);
    }

    [Fact]
    public async Task A_tenant_only_sees_its_own_customers_and_identities()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        await AddAsync(a, "Awa", "1@s.whatsapp.net");
        await AddAsync(b, "Brice", "2@s.whatsapp.net");

        await using var readA = _db.CreateContext(a.Id);
        await using var readB = _db.CreateContext(b.Id);

        Assert.Equal(["Awa"], await readA.Customers.Select(c => c.DisplayName!).ToListAsync());
        Assert.Equal(["Brice"], await readB.Customers.Select(c => c.DisplayName!).ToListAsync());
        Assert.Equal(["1@s.whatsapp.net"], await readA.ChannelIdentities.Select(i => i.ExternalId).ToListAsync());
        Assert.Equal(["2@s.whatsapp.net"], await readB.ChannelIdentities.Select(i => i.ExternalId).ToListAsync());
    }

    [Fact]
    public async Task Without_a_tenant_no_customer_or_identity_is_visible()
    {
        var a = await _db.SeedTenantAsync("A");
        await AddAsync(a, "Awa", "1@s.whatsapp.net");

        await using var noTenant = _db.CreateContext(null);

        Assert.Empty(await noTenant.Customers.ToListAsync());
        Assert.Empty(await noTenant.ChannelIdentities.ToListAsync());
    }

    [Fact]
    public async Task A_tenant_cannot_load_another_tenants_customer_by_id()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");
        var (customer, identity) = await AddAsync(a, "Awa", "1@s.whatsapp.net");

        await using var readB = _db.CreateContext(b.Id);

        Assert.Null(await readB.Customers.FirstOrDefaultAsync(c => c.Id == customer.Id));
        Assert.Null(await readB.ChannelIdentities.FirstOrDefaultAsync(i => i.Id == identity.Id));
    }

    [Fact]
    public async Task Writing_a_customer_or_identity_for_another_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");
        var b = await _db.SeedTenantAsync("B");

        await using (var db = _db.CreateContext(a.Id))
        {
            db.Customers.Add(new Customer(b.Id, "Intrus"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        await using (var db = _db.CreateContext(a.Id))
        {
            db.ChannelIdentities.Add(new ChannelIdentity(b.Id, Guid.NewGuid(), Guid.NewGuid(), "x"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Writing_a_customer_or_identity_without_a_tenant_is_rejected()
    {
        var a = await _db.SeedTenantAsync("A");

        await using (var db = _db.CreateContext(null))
        {
            db.Customers.Add(new Customer(a.Id, "Orphelin"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        await using (var db = _db.CreateContext(null))
        {
            db.ChannelIdentities.Add(new ChannelIdentity(a.Id, Guid.NewGuid(), Guid.NewGuid(), "x"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task An_identity_is_unique_per_channel_and_external_id()
    {
        var a = await _db.SeedTenantAsync("A");
        var (customer, identity) = await AddAsync(a, "Awa", "1@s.whatsapp.net");

        await using var db = _db.CreateContext(a.Id);
        db.ChannelIdentities.Add(new ChannelIdentity(a.Id, identity.ChannelId, customer.Id, "1@s.whatsapp.net"));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_same_external_id_is_allowed_on_another_channel()
    {
        var a = await _db.SeedTenantAsync("A");
        var (customer, _) = await AddAsync(a, "Awa", "1@s.whatsapp.net");
        var otherChannel = new Channel(a.Id, ChannelKind.WhatsApp, ChannelProvider.Wuzapi, "Second canal");

        await using var db = _db.CreateContext(a.Id);
        db.Channels.Add(otherChannel);
        db.ChannelIdentities.Add(new ChannelIdentity(a.Id, otherChannel.Id, customer.Id, "1@s.whatsapp.net"));
        await db.SaveChangesAsync();

        Assert.Equal(2, await db.ChannelIdentities.CountAsync());
    }

    [Fact]
    public async Task A_customer_can_have_several_identities()
    {
        var a = await _db.SeedTenantAsync("A");
        var (customer, identity) = await AddAsync(a, "Awa", "1@s.whatsapp.net");

        await using var db = _db.CreateContext(a.Id);
        db.ChannelIdentities.Add(new ChannelIdentity(a.Id, identity.ChannelId, customer.Id, "2@s.whatsapp.net"));
        await db.SaveChangesAsync();

        Assert.Equal(2, await db.ChannelIdentities.CountAsync(i => i.CustomerId == customer.Id));
    }

    [Fact]
    public async Task A_conversation_is_unique_per_identity()
    {
        var a = await _db.SeedTenantAsync("A");
        var (customer, identity) = await AddAsync(a, "Awa", "1@s.whatsapp.net");

        await using (var db = _db.CreateContext(a.Id))
        {
            db.Conversations.Add(new Conversation(a.Id, identity.ChannelId, identity.Id, customer.Id));
            await db.SaveChangesAsync();
        }

        await using var again = _db.CreateContext(a.Id);
        again.Conversations.Add(new Conversation(a.Id, identity.ChannelId, identity.Id, customer.Id));

        await Assert.ThrowsAsync<DbUpdateException>(() => again.SaveChangesAsync());
    }

    [Fact]
    public async Task Customer_and_attention_data_round_trip_through_the_database()
    {
        var a = await _db.SeedTenantAsync("A");
        var (customer, identity) = await AddAsync(a, "Awa", "1@s.whatsapp.net");
        var userId = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
        Guid conversationId;

        await using (var db = _db.CreateContext(a.Id))
        {
            (await db.Customers.SingleAsync()).UpdateContactInfo("+22961000000", "awa@example.com", "Cotonou");
            var conversation = new Conversation(a.Id, identity.ChannelId, identity.Id, customer.Id);
            conversation.RaiseAttention(AttentionKind.Complaint, "Colis en retard", at);
            db.Conversations.Add(conversation);
            conversationId = conversation.Id;
            await db.SaveChangesAsync();
        }

        await using (var db = _db.CreateContext(a.Id))
        {
            var c = await db.Customers.SingleAsync();
            Assert.Equal("+22961000000", c.Phone);
            Assert.Equal("awa@example.com", c.Email);
            Assert.Equal("Cotonou", c.City);

            var conversation = await db.Conversations.SingleAsync(x => x.Id == conversationId);
            Assert.Equal(AttentionKind.Complaint, conversation.AttentionKind);
            Assert.True(conversation.NeedsAttention);
            Assert.Equal(at, conversation.AttentionSince);

            conversation.TakeOver(userId, at.AddMinutes(3));
            await db.SaveChangesAsync();
        }

        await using (var db = _db.CreateContext(a.Id))
        {
            var conversation = await db.Conversations.SingleAsync(x => x.Id == conversationId);
            Assert.Null(conversation.AttentionKind);
            Assert.False(conversation.NeedsAttention);
            Assert.Equal(userId, conversation.AssignedUserId);
            Assert.Equal(at.AddMinutes(3), conversation.TakenOverAt);
        }
    }
}
