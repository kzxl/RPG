using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace Rpg.Api.Modules.WorldRuntime;

public sealed record HubGuardMetricsDto(long ActiveConnections, long RateLimitedCalls, long RejectedInvalidPayloads);
public sealed record HubFeedbackDto(string Code, string Message, string Method, int RetryAfterMs = 0, string? MessageKey = null);

public sealed class GameHubGuardFilter : IHubFilter
{
    private sealed class Window { public readonly object Gate = new(); public readonly Queue<DateTimeOffset> Calls = new(); }
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Window>> _windows = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastFeedbackUtc = new(StringComparer.Ordinal);
    private long _activeConnections, _rateLimitedCalls, _rejectedInvalidPayloads;

    public HubGuardMetricsDto GetMetrics() => new(Math.Max(0, Interlocked.Read(ref _activeConnections)), Interlocked.Read(ref _rateLimitedCalls), Interlocked.Read(ref _rejectedInvalidPayloads));

    public Task OnConnectedAsync(Hub hub, Func<Hub, Task> next)
    {
        Interlocked.Increment(ref _activeConnections);
        return next(hub);
    }

    public async Task OnDisconnectedAsync(Hub hub, Exception? exception, Func<Hub, Exception?, Task> next)
    {
        long prev;
        do
        {
            prev = Interlocked.Read(ref _activeConnections);
            if (prev <= 0) break;
        } while (Interlocked.CompareExchange(ref _activeConnections, prev - 1, prev) != prev);
        var id = hub.Context.ConnectionId;
        _windows.TryRemove(id, out _);
        _lastFeedbackUtc.TryRemove(id, out _);
        await next(hub, exception).ConfigureAwait(false);
    }

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        foreach (var arg in invocationContext.HubMethodArguments)
        {
            if (arg is float f && (!float.IsFinite(f) || Math.Abs((double)f) > 10_000.0) || arg is double d && (!double.IsFinite(d) || Math.Abs(d) > 10_000.0))
            {
                Interlocked.Increment(ref _rejectedInvalidPayloads);
                throw new HubException("Invalid numeric payload.");
            }
        }

        string method = invocationContext.HubMethodName;
        (string bucket, int limit, TimeSpan window, bool silent, string error, string errorKey) = method switch
        {
            "MoveTo" or "ForceMove" => ("movement", 45, TimeSpan.FromSeconds(1), true, "Movement rate limit reached.", "err.hub.movement_rate_limit"),
            "CastSkill" or "CastSkillWithOptions" or "CastSkillOnTarget" or "QuickInteract" or "PickupLoot" or "InteractObject" or "UseExitPortal" or "ReturnToHub" or "ReturnFromHubPortal" or "StopAction" or "UseFlask" or "Respawn"
                => ("actions", 25, TimeSpan.FromSeconds(1), true, "Action rate limit reached.", "err.hub.action_rate_limit"),
            "Ping" => ("ping", 5, TimeSpan.FromSeconds(1), true, "Ping throttled.", "err.hub.ping_throttled"),
            "SendChat" => ("chat", 5, TimeSpan.FromSeconds(5), false, "Chat rate limit exceeded.", "err.hub.chat_rate_limit"),
            _ => ("default", 60, TimeSpan.FromSeconds(1), false, "Rate limit exceeded.", "err.rate_limited")
        };

        string connId = invocationContext.Context.ConnectionId;
        var connBuckets = _windows.GetOrAdd(connId, _ => new ConcurrentDictionary<string, Window>(StringComparer.Ordinal));
        var state = connBuckets.GetOrAdd(bucket, _ => new Window());
        var now = DateTimeOffset.UtcNow;
        bool exceeded;
        lock (state.Gate)
        {
            while (state.Calls.Count > 0 && now - state.Calls.Peek() >= window) state.Calls.Dequeue();
            exceeded = state.Calls.Count >= limit;
            if (!exceeded) state.Calls.Enqueue(now);
        }
        if (exceeded)
        {
            Interlocked.Increment(ref _rateLimitedCalls);
            if (silent)
            {
                bool shouldNotify = !_lastFeedbackUtc.TryGetValue(connId, out var prevAt) || (now - prevAt) >= TimeSpan.FromSeconds(2);
                if (shouldNotify && method != "Ping")
                {
                    _lastFeedbackUtc[connId] = now;
                    try
                    {
                        await invocationContext.Hub.Clients.Caller
                            .SendAsync("HubFeedback", new HubFeedbackDto("RATE_LIMITED", error, method, (int)window.TotalMilliseconds, errorKey))
                            .ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // Best-effort client notice.
                    }
                }
                return null;
            }
            throw new HubException(error);
        }
        return await next(invocationContext).ConfigureAwait(false);
    }
}
