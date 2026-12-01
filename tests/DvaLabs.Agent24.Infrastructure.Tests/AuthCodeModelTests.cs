using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Auth;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Tests;

/// <summary>Le modèle EF d'AuthCode : table sans tenant, index unique et jeton de concurrence.</summary>
public sealed class AuthCodeModelTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Hash = new('a', AuthCode.CodeHashLength);

    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<Guid> SeedUserAsync(string email = "awa@example.com")
    {
        var tenant = await _db.SeedTenantAsync("Boutique");
        await using var db = _db.CreateContext(null);
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(), UserName = email, Email = email, TenantId = tenant.Id, CreatedAt = T0,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task A_code_round_trips_with_all_its_values()
    {
        var userId = await SeedUserAsync();
        await using (var db = _db.CreateContext(null))
        {
            db.AuthCodes.Add(new AuthCode(userId, AuthCodePurpose.Activation, Hash, T0, TimeSpan.FromMinutes(15)));
            await db.SaveChangesAsync();
        }

        await using var read = _db.CreateContext(null);
        var row = await read.AuthCodes.SingleAsync();
        Assert.Equal(userId, row.UserId);
        Assert.Equal(AuthCodePurpose.Activation, row.Purpose);
        Assert.Equal(Hash, row.CodeHash);
        Assert.Equal(T0, row.LastSentAt);
        Assert.Equal(T0.AddMinutes(15), row.ExpiresAt);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.ConsumedAt);
    }

    [Fact]
    public async Task Codes_are_readable_without_any_tenant_context()
    {
        // Les codes servent avant toute connexion : aucun filtre de tenant ne doit les masquer.
        var userId = await SeedUserAsync();
        await using (var db = _db.CreateContext(null))
        {
            db.AuthCodes.Add(new AuthCode(userId, AuthCodePurpose.Activation, Hash, T0, TimeSpan.FromMinutes(15)));
            await db.SaveChangesAsync();
        }

        await using var anyTenant = _db.CreateContext(Guid.NewGuid());
        Assert.Equal(1, await anyTenant.AuthCodes.CountAsync());
    }

    [Fact]
    public async Task Only_one_code_per_user_and_purpose_can_exist()
    {
        var userId = await SeedUserAsync();
        await using var db = _db.CreateContext(null);
        db.AuthCodes.Add(new AuthCode(userId, AuthCodePurpose.Activation, Hash, T0, TimeSpan.FromMinutes(15)));
        await db.SaveChangesAsync();

        db.AuthCodes.Add(new AuthCode(userId, AuthCodePurpose.Activation, Hash, T0, TimeSpan.FromMinutes(15)));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Two_requests_cannot_both_consume_the_same_code()
    {
        var userId = await SeedUserAsync();
        await using (var db = _db.CreateContext(null))
        {
            db.AuthCodes.Add(new AuthCode(userId, AuthCodePurpose.Activation, Hash, T0, TimeSpan.FromMinutes(15)));
            await db.SaveChangesAsync();
        }

        await using var first = _db.CreateContext(null);
        await using var second = _db.CreateContext(null);
        var codeFirst = await first.AuthCodes.SingleAsync();
        var codeSecond = await second.AuthCodes.SingleAsync();

        codeFirst.MarkConsumed(T0.AddMinutes(1));
        await first.SaveChangesAsync();

        codeSecond.MarkConsumed(T0.AddMinutes(1));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }
}
