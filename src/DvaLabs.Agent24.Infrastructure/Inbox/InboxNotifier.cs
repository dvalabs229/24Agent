using DvaLabs.Agent24.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Infrastructure.Inbox;

public sealed class InboxNotifier(ILogger<InboxNotifier> logger) : IInboxNotifier
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, List<Subscription>> _subscriptions = new();

    public IDisposable Subscribe(Guid tenantId, Func<InboxEvent, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new Subscription(this, tenantId, handler);
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(tenantId, out var list))
            {
                list = new List<Subscription>();
                _subscriptions[tenantId] = list;
            }
            list.Add(subscription);
        }
        return subscription;
    }

    public async Task PublishAsync(Guid tenantId, InboxEvent inboxEvent)
    {
        Subscription[] targets;
        lock (_gate)
        {
            targets = _subscriptions.TryGetValue(tenantId, out var list) ? list.ToArray() : Array.Empty<Subscription>();
        }
        if (targets.Length == 0) return;

        await Task.WhenAll(targets.Select(t => InvokeSafelyAsync(t, inboxEvent)));
    }

    private async Task InvokeSafelyAsync(Subscription subscription, InboxEvent inboxEvent)
    {
        try
        {
            await subscription.Handler(inboxEvent);
        }
        catch (Exception ex)
        {
            // Un abonné défaillant (circuit fermé…) ne doit jamais bloquer le traitement des messages.
            logger.LogWarning(ex, "Un abonné de la boîte de réception a échoué.");
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(subscription.TenantId, out var list)) return;
            list.Remove(subscription);
            if (list.Count == 0) _subscriptions.Remove(subscription.TenantId);
        }
    }

    private sealed class Subscription(InboxNotifier owner, Guid tenantId, Func<InboxEvent, Task> handler) : IDisposable
    {
        public Guid TenantId { get; } = tenantId;
        public Func<InboxEvent, Task> Handler { get; } = handler;

        public void Dispose() => owner.Remove(this);
    }
}
