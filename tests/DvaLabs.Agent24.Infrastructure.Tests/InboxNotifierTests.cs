using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Infrastructure.Inbox;
using Microsoft.Extensions.Logging.Abstractions;

namespace DvaLabs.Agent24.Infrastructure.Tests;

public class InboxNotifierTests
{
    private static InboxNotifier New() => new(NullLogger<InboxNotifier>.Instance);

    private static InboxEvent Event() => new(Guid.NewGuid(), InboxEventKind.MessageReceived);

    [Fact]
    public async Task Only_subscribers_of_the_tenant_are_called()
    {
        var notifier = New();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var a = 0;
        var b = 0;
        using var subA = notifier.Subscribe(tenantA, _ => { a++; return Task.CompletedTask; });
        using var subB = notifier.Subscribe(tenantB, _ => { b++; return Task.CompletedTask; });

        await notifier.PublishAsync(tenantA, Event());

        Assert.Equal(1, a);
        Assert.Equal(0, b);
    }

    [Fact]
    public async Task A_disposed_subscription_is_no_longer_called()
    {
        var notifier = New();
        var tenant = Guid.NewGuid();
        var calls = 0;
        var subscription = notifier.Subscribe(tenant, _ => { calls++; return Task.CompletedTask; });

        subscription.Dispose();
        await notifier.PublishAsync(tenant, Event());

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task A_failing_subscriber_does_not_stop_the_others()
    {
        var notifier = New();
        var tenant = Guid.NewGuid();
        var calls = 0;
        using var failing = notifier.Subscribe(tenant, _ => throw new InvalidOperationException("circuit fermé"));
        using var healthy = notifier.Subscribe(tenant, _ => { calls++; return Task.CompletedTask; });

        await notifier.PublishAsync(tenant, Event());

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Publishing_without_subscribers_is_harmless()
    {
        await New().PublishAsync(Guid.NewGuid(), Event());
    }
}
