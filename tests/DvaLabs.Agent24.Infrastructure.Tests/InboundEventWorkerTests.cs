using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Inbox;
using DvaLabs.Agent24.Infrastructure.Persistence;
using DvaLabs.Agent24.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public sealed class InboundEventWorkerTests : InboxTestBase
{
    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IInboxNotifier>(Notifier);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(Database.Connection));
        services.AddScoped<InboundEventProcessor>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task One_run_processes_pending_events_of_every_tenant()
    {
        var a = await Database.SeedTenantAsync("A");
        var b = await Database.SeedTenantAsync("B");
        var channelA = await SeedChannelAsync(a);
        var channelB = await SeedChannelAsync(b);
        await QueueEventAsync(a, channelA, "A1", "Bonjour de A");
        await QueueEventAsync(b, channelB, "B1", "Bonjour de B");
        await QueueEventAsync(a, channelA, "A2", "Encore A");

        await using var provider = BuildProvider();
        var worker = new InboundEventWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<InboundEventWorker>.Instance);

        var result = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new BatchResult(3, 0), result);
        await using var readA = Database.CreateContext(a.Id);
        await using var readB = Database.CreateContext(b.Id);
        Assert.Equal(2, await readA.Messages.CountAsync());
        Assert.Equal(1, await readB.Messages.CountAsync());
    }

    [Fact]
    public async Task A_second_run_finds_nothing_left_to_do()
    {
        var a = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(a);
        await QueueEventAsync(a, channel, "A1", "Bonjour");

        await using var provider = BuildProvider();
        var worker = new InboundEventWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<InboundEventWorker>.Instance);

        await worker.RunOnceAsync(CancellationToken.None);
        var second = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new BatchResult(0, 0), second);
    }

    [Fact]
    public async Task An_unreadable_event_does_not_block_the_others()
    {
        var a = await Database.SeedTenantAsync("A");
        var channel = await SeedChannelAsync(a);
        await QueueRawEventAsync(a, channel, "BAD", "pas du JSON");
        await QueueEventAsync(a, channel, "OK", "Bonjour");

        await using var provider = BuildProvider();
        var worker = new InboundEventWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<InboundEventWorker>.Instance);

        var result = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(new BatchResult(2, 0), result);
        await using var read = Database.CreateContext(a.Id);
        Assert.Equal(1, await read.Messages.CountAsync());
    }
}
