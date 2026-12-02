using DvaLabs.Agent24.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Le modèle EF de PasswordResetThrottle : table sans tenant, clé = hachage de l'adresse, jeton de concurrence.</summary>
public sealed class PasswordResetThrottleModelTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
    private static readonly string Hash = new('a', PasswordResetThrottle.AddressHashLength);
    private static readonly string OtherHash = new('b', PasswordResetThrottle.AddressHashLength);

    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task A_row_round_trips()
    {
        await using (var db = _db.CreateContext(null))
        {
            db.PasswordResetThrottles.Add(new PasswordResetThrottle(Hash, T0));
            await db.SaveChangesAsync();
        }

        await using var read = _db.CreateContext(null);
        var row = await read.PasswordResetThrottles.SingleAsync();
        Assert.Equal(Hash, row.AddressHash);
        Assert.Equal(T0, row.LastRequestedAt);
    }

    [Fact]
    public async Task Rows_are_readable_without_any_tenant_context()
    {
        await using (var db = _db.CreateContext(null))
        {
            db.PasswordResetThrottles.Add(new PasswordResetThrottle(Hash, T0));
            await db.SaveChangesAsync();
        }

        await using var anyTenant = _db.CreateContext(Guid.NewGuid());
        Assert.Equal(1, await anyTenant.PasswordResetThrottles.CountAsync());
    }

    [Fact]
    public async Task There_is_only_one_row_per_address()
    {
        await using (var db = _db.CreateContext(null))
        {
            db.PasswordResetThrottles.Add(new PasswordResetThrottle(Hash, T0));
            await db.SaveChangesAsync();
        }

        // Autre contexte : sur le même, EF refuserait dès l'Add (clé déjà suivie) sans atteindre la contrainte d'unicité testée ici.
        await using var second = _db.CreateContext(null);
        second.PasswordResetThrottles.Add(new PasswordResetThrottle(Hash, T0.AddSeconds(5)));

        await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Two_requests_cannot_both_take_the_same_slot()
    {
        await using (var db = _db.CreateContext(null))
        {
            db.PasswordResetThrottles.Add(new PasswordResetThrottle(Hash, T0));
            await db.SaveChangesAsync();
        }

        await using var first = _db.CreateContext(null);
        await using var second = _db.CreateContext(null);
        var rowFirst = await first.PasswordResetThrottles.SingleAsync();
        var rowSecond = await second.PasswordResetThrottles.SingleAsync();

        rowFirst.MarkRequested(T0.AddMinutes(2));
        await first.SaveChangesAsync();

        rowSecond.MarkRequested(T0.AddMinutes(2));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Different_addresses_have_independent_rows()
    {
        await using var db = _db.CreateContext(null);
        db.PasswordResetThrottles.Add(new PasswordResetThrottle(Hash, T0));
        db.PasswordResetThrottles.Add(new PasswordResetThrottle(OtherHash, T0));

        await db.SaveChangesAsync();

        Assert.Equal(2, await db.PasswordResetThrottles.CountAsync());
    }
}
