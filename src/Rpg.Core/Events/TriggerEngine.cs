using Rpg.Core.Combat;
using Rpg.Core.Common;

namespace Rpg.Core.Events;

public sealed record TriggerHandlerEntry(
    string TriggerId,
    CombatEventKind EventKind,
    int Priority,
    Action<CombatEvent, ICombatant?, ICombatant?> Callback,
    string? SelfGuardKey = null);

/// <summary>
/// Deterministic trigger & event bus enforcing `11` §8.2–§8.3 (`D-C18`):
/// priority order, queued re-entrancy, 1000 events/tick budget, depth 10 cap, and 0.1s self-trigger guard.
/// </summary>
public sealed class EventBus
{
    private readonly List<TriggerHandlerEntry> _handlers = [];
    private readonly List<TriggerHandlerEntry> _pendingAdds = [];
    private readonly Queue<(CombatEvent Ev, ICombatant? Src, ICombatant? Dst, int Depth)> _queue = new();
    private readonly Dictionary<string, double> _lastSelfTriggerTime = new(StringComparer.Ordinal);

    private bool _isDispatching;
    private readonly GameClock _clock;

    public int EventsThisTick { get; private set; }
    public int DroppedBudgetCount { get; private set; }
    public int DroppedDepthCount { get; private set; }
    public int DroppedSelfCooldownCount { get; private set; }
    public List<string> Warnings { get; } = [];
    public List<CombatEvent> EventLog { get; } = [];

    public EventBus(GameClock clock)
    {
        _clock = clock;
    }

    public void BeginTick()
    {
        EventsThisTick = 0;
    }

    /// <summary>True when a handler with <paramref name="triggerId"/> is registered (or pending registration).</summary>
    public bool HasHandler(string triggerId)
        => _handlers.Any(h => string.Equals(h.TriggerId, triggerId, StringComparison.Ordinal)) ||
           _pendingAdds.Any(h => string.Equals(h.TriggerId, triggerId, StringComparison.Ordinal));

    public int HandlerCount => _handlers.Count + _pendingAdds.Count;

    public void RegisterHandler(TriggerHandlerEntry entry)
    {
        if (_isDispatching)
        {
            _pendingAdds.Add(entry);
            return;
        }

        _handlers.Add(entry);
        _handlers.Sort((a, b) => a.Priority.CompareTo(b.Priority));
    }

    public bool Publish(CombatEvent ev, ICombatant? source = null, ICombatant? target = null, int depth = 0, string? selfGuardKey = null)
    {
        if (depth > RuntimeConfig.MaxTriggerDepth)
        {
            DroppedDepthCount++;
            Warnings.Add($"Event {ev.Kind} dropped: recursion depth {depth} > {RuntimeConfig.MaxTriggerDepth}.");
            return false;
        }

        if (EventsThisTick >= RuntimeConfig.MaxEventsPerTick)
        {
            DroppedBudgetCount++;
            Warnings.Add($"Event {ev.Kind} dropped: tick budget {RuntimeConfig.MaxEventsPerTick} exceeded.");
            return false;
        }

        if (!string.IsNullOrEmpty(selfGuardKey) &&
            _lastSelfTriggerTime.TryGetValue(selfGuardKey, out double lastTime) &&
            (_clock.ElapsedSeconds - lastTime) < RuntimeConfig.SelfTriggerCooldownSeconds)
        {
            DroppedSelfCooldownCount++;
            return false;
        }

        if (!string.IsNullOrEmpty(selfGuardKey))
        {
            _lastSelfTriggerTime[selfGuardKey] = _clock.ElapsedSeconds;
        }

        EventsThisTick++;
        EventLog.Add(ev);
        _queue.Enqueue((ev, source, target, depth));

        if (!_isDispatching)
        {
            DrainQueue();
        }

        return true;
    }

    private void DrainQueue()
    {
        _isDispatching = true;
        try
        {
            while (_queue.Count > 0)
            {
                var (ev, src, dst, depth) = _queue.Dequeue();
                for (int i = 0; i < _handlers.Count; i++)
                {
                    if (_handlers[i].EventKind == ev.Kind)
                    {
                        _handlers[i].Callback(ev, src, dst);
                    }
                }
            }
        }
        finally
        {
            _isDispatching = false;
            if (_pendingAdds.Count > 0)
            {
                _handlers.AddRange(_pendingAdds);
                _pendingAdds.Clear();
                _handlers.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            }
        }
    }
}
