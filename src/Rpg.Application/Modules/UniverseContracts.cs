using System.Collections.Concurrent;

namespace Rpg.Application.Modules;

public sealed record RpgDomainEvent(string EventType, string SourceModuleId, DateTimeOffset OccurredAtUtc, string PayloadJson);

public interface IModuleEventBus
{
    IDisposable Subscribe(string eventType, Func<RpgDomainEvent, Task> handler);
    Task PublishAsync(RpgDomainEvent domainEvent, CancellationToken ct = default);
}

public sealed class InProcessModuleEventBus : IModuleEventBus
{
    private readonly ConcurrentDictionary<string, List<Subscription>> _subscriptions = new(StringComparer.Ordinal);
    private sealed record Subscription(Func<RpgDomainEvent, Task> Handler);

    public IDisposable Subscribe(string eventType, Func<RpgDomainEvent, Task> handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new Subscription(handler);
        var list = _subscriptions.GetOrAdd(eventType, _ => new List<Subscription>());
        lock (list) list.Add(subscription);
        return new Unsubscriber(() =>
        {
            lock (list) list.Remove(subscription);
        });
    }

    public async Task PublishAsync(RpgDomainEvent domainEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        if (!_subscriptions.TryGetValue(domainEvent.EventType, out var list)) return;
        Func<RpgDomainEvent, Task>[] handlers;
        lock (list) handlers = list.Select(s => s.Handler).ToArray();
        foreach (var handler in handlers)
        {
            ct.ThrowIfCancellationRequested();
            try { await handler(domainEvent).ConfigureAwait(false); }
            catch (Exception) { /* A subscriber failure must not prevent delivery to siblings. */ }
        }
    }

    private sealed class Unsubscriber(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;
        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}

public sealed record LiveEventDto(Guid Id, string Code, string Title, string Description, string EventType, float ModifierValue, bool IsActive, DateTimeOffset StartsAtUtc, DateTimeOffset EndsAtUtc, DateTimeOffset CreatedAtUtc);

public interface ILiveEventModifierProvider
{
    IReadOnlyList<LiveEventDto> GetActiveEventsSnapshot();
    float GetXpMultiplier();
    float GetComponentDropMultiplier();

    /// <summary>Additive Endless Spire surge bonus (0 = inactive; 0.5 = +50% spire rewards and +1 map modifier).</summary>
    float GetSpireSurgeBonus() => 0f;

    /// <summary>Boss Invasion intensity (0 = inactive). Positive values spawn timed roaming invasion bosses in field zones.</summary>
    float GetBossInvasionModifier() => 0f;
}
