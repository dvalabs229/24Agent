using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;
using DvaLabs.Agent24.Domain.Entities;
using DvaLabs.Agent24.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DvaLabs.Agent24.Infrastructure.Channels;

public sealed class ChannelManagementService(AppDbContext db, ITenantContext tenant, IEnumerable<IChannelFactory> factories)
    : IChannelManagementService
{
    private const int MaxNameLength = 200;

    public async Task<IReadOnlyList<ChannelSummary>> ListAsync(CancellationToken ct = default)
    {
        // Tri par Id (UUID v7 : ordre de création). Pas de tri sur DateTimeOffset (non supporté par SQLite en test).
        return await db.Channels.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new ChannelSummary(c.Id, c.DisplayName, c.Status, c.AgentEnabled))
            .ToListAsync(ct);
    }

    public async Task<ChannelSummary> CreateChannelAsync(ChannelKind kind, ChannelProvider provider, string displayName,
        CancellationToken ct = default)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("Aucun tenant courant.");

        var name = (displayName ?? string.Empty).Trim();
        if (name.Length > MaxNameLength)
            throw new ArgumentException($"Le nom ne doit pas dépasser {MaxNameLength} caractères.", nameof(displayName));

        var factory = factories.FirstOrDefault(f => f.Kind == kind && f.Provider == provider)
            ?? throw new NotSupportedException($"Création de canal non prise en charge pour {kind}/{provider}.");

        var channel = factory.Create(tenantId, name); // lève si le nom est vide
        db.Channels.Add(channel);
        await db.SaveChangesAsync(ct);

        return new ChannelSummary(channel.Id, channel.DisplayName, channel.Status, channel.AgentEnabled);
    }
}
