using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Rpg.Api.Auth;
using Rpg.Api.Data;
using Rpg.Api.Hubs;
using Rpg.Api.Modules.Kernel;
using Rpg.Application.Modules;

namespace Rpg.Api.Modules.LiveEvents;

public sealed record CreateLiveEventRequest(string Code, string Title, string Description, string EventType, float ModifierValue, DateTimeOffset? StartsAtUtc, DateTimeOffset? EndsAtUtc, bool IsActive = true);
public sealed record ToggleLiveEventRequest(bool IsActive);
public sealed record SystemAnnouncementRequest(string Title, string Message);

public sealed class LiveEventService : ILiveEventModifierProvider
{
    private static readonly HashSet<string> AllowedEventTypes = new(StringComparer.Ordinal) { "BonusXp", "BonusComponentDrop", "SpireSurge", "BossInvasion", "Announcement" };
    private readonly IDbContextFactory<RpgDbContext> _dbFactory;
    private readonly IModuleEventBus _eventBus;
    private readonly IHubContext<GameHub> _hub;
    private readonly ILogger<LiveEventService> _logger;
    private volatile LiveEventDto[] _cachedActive = [];

    public LiveEventService(IDbContextFactory<RpgDbContext> dbFactory, IModuleEventBus eventBus, IHubContext<GameHub> hub, ILogger<LiveEventService> logger)
    { _dbFactory = dbFactory; _eventBus = eventBus; _hub = hub; _logger = logger; }

    public async Task RefreshCacheAsync(CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var now = DateTime.UtcNow;
        var rows = await db.LiveEvents.AsNoTracking()
            .Where(x => x.IsActive && x.StartsAtUtc <= now && x.EndsAtUtc >= now)
            .ToArrayAsync(ct);
        _cachedActive = rows.Select(ToDto).ToArray();
    }

    public IReadOnlyList<LiveEventDto> GetActiveEventsSnapshot() => _cachedActive;
    public float GetXpMultiplier() => Multiplier("BonusXp");
    public float GetComponentDropMultiplier() => Multiplier("BonusComponentDrop");
    public float GetSpireSurgeBonus() => AdditiveBonus("SpireSurge", MaxSpireSurgeBonus);
    public float GetBossInvasionModifier() => AdditiveBonus("BossInvasion", MaxBossInvasionModifier);

    public const float MaxSpireSurgeBonus = 2f;
    public const float MaxBossInvasionModifier = 3f;

    /// <summary>Sums positive, finite modifiers of all active events of <paramref name="type"/>, clamped to [0, max].</summary>
    private float AdditiveBonus(string type, float max)
    {
        float sum = 0f;
        foreach (var e in _cachedActive)
        {
            if (e.EventType == type && float.IsFinite(e.ModifierValue) && e.ModifierValue > 0f) sum += e.ModifierValue;
        }
        return Math.Clamp(sum, 0f, max);
    }

    private float Multiplier(string type) =>Math.Clamp(_cachedActive.Where(e => e.EventType == type).Aggregate(1f, (v, e) => v * Math.Max(1f, e.ModifierValue)), 1f, 5f);

    public async Task<IReadOnlyList<LiveEventDto>> ListEventsAsync(bool activeOnly, CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var q = db.LiveEvents.AsNoTracking();
        if (activeOnly)
        {
            var now = DateTime.UtcNow;
            q = q.Where(x => x.IsActive && x.StartsAtUtc <= now && x.EndsAtUtc >= now);
        }
        var rows = await q.OrderByDescending(x => x.CreatedAtUtc).ToArrayAsync(ct);
        return rows.Select(ToDto).ToArray();
    }

    public async Task<LiveEventDto> CreateEventAsync(CreateLiveEventRequest req, Guid adminUserId, CancellationToken ct)
    {
        if (!AllowedEventTypes.Contains(req.EventType)) throw new ArgumentException("Unsupported event type.");
        var now = DateTime.UtcNow;
        var starts = req.StartsAtUtc.HasValue ? UtcTime.EnsureUtc(req.StartsAtUtc.Value.UtcDateTime) : now;
        var ends = req.EndsAtUtc.HasValue ? UtcTime.EnsureUtc(req.EndsAtUtc.Value.UtcDateTime) : now.AddDays(1);
        var entity = new LiveEventEntity { Id = Guid.NewGuid(), Code = req.Code.Trim(), Title = req.Title.Trim(), Description = req.Description.Trim(), EventType = req.EventType, ModifierValue = req.ModifierValue, IsActive = req.IsActive, StartsAtUtc = starts, EndsAtUtc = ends, CreatedAtUtc = now, CreatedByUserId = adminUserId };
        if (entity.EndsAtUtc < entity.StartsAtUtc) throw new ArgumentException("Event end must not precede its start.");
        await using var db = await _dbFactory.CreateDbContextAsync(ct); db.LiveEvents.Add(entity); await db.SaveChangesAsync(ct);
        await RefreshCacheAsync(ct); await ChangedAsync(ToDto(entity), ct);
        return ToDto(entity);
    }

    private static LiveEventDto ToDto(LiveEventEntity x)
        => new(x.Id, x.Code, x.Title, x.Description, x.EventType, x.ModifierValue, x.IsActive,
            UtcTime.ToOffset(x.StartsAtUtc), UtcTime.ToOffset(x.EndsAtUtc), UtcTime.ToOffset(x.CreatedAtUtc));

    public async Task<bool> ToggleEventAsync(Guid id, bool isActive, CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct); var entity = await db.LiveEvents.FindAsync([id], ct); if (entity is null) return false;
        entity.IsActive = isActive; await db.SaveChangesAsync(ct); await RefreshCacheAsync(ct); await ChangedAsync(ToDto(entity), ct); return true;
    }

    public async Task BroadcastAnnouncementAsync(SystemAnnouncementRequest req, Guid adminUserId, CancellationToken ct)
    {
        await ChangedAsync(new { req.Title, req.Message, SentAtUtc = DateTimeOffset.UtcNow }, ct, "SystemAnnouncement");
    }

    private async Task ChangedAsync(object payload, CancellationToken ct, string hubMethod = "LiveEventUpdated")
    {
        await _eventBus.PublishAsync(new RpgDomainEvent("live_event.changed", "live-events", DateTimeOffset.UtcNow, JsonSerializer.Serialize(payload)), ct);
        try { await _hub.Clients.All.SendAsync(hubMethod, payload, ct); }
        catch (Exception ex) { _logger.LogWarning(ex, "Failed to broadcast SignalR live event '{HubMethod}'.", hubMethod); }
    }
}

public sealed class LiveEventsCacheRefresher : IHostedService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);
    private readonly LiveEventService _service;
    private readonly ILogger<LiveEventsCacheRefresher> _logger;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loopTask;
    private int _stopped;

    public LiveEventsCacheRefresher(LiveEventService service, ILogger<LiveEventsCacheRefresher> logger)
    { _service = service; _logger = logger; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try { await _service.RefreshCacheAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogDebug(ex, "Initial live events cache refresh deferred until DB is ready."); }
        _loopTask = Task.Run(RunLoopAsync);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        _cts.Cancel();
        if (_loopTask != null)
        {
            try { await _loopTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        _cts.Dispose();
    }

    private async Task RunLoopAsync()
    {
        using var timer = new PeriodicTimer(RefreshInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                try { await _service.RefreshCacheAsync(_cts.Token).ConfigureAwait(false); }
                catch (Exception ex) { _logger.LogWarning(ex, "Live events cache refresh failed; retaining last snapshot."); }
            }
        }
        catch (OperationCanceledException) { }
    }
}

public sealed class LiveEventsModule : IRpgApiModule
{
    public string ModuleId => "live-events"; public string Version => "1.0.0"; public int Order => 100;
    public IReadOnlyList<string> OwnedTablePrefixes => ["ev_"]; public IReadOnlyList<string> Dependencies => ["identity", "world-runtime"];
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<LiveEventService>();
        services.AddSingleton<ILiveEventModifierProvider>(sp => sp.GetRequiredService<LiveEventService>());
        services.AddHostedService<LiveEventsCacheRefresher>();
    }
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/events/active", (LiveEventService s) => Results.Ok(s.GetActiveEventsSnapshot())).RequireRateLimiting("api");
        var admin = app.MapGroup("/api/v1/admin/events").RequireAuthorization(p => p.RequireRole("Admin")).RequireRateLimiting("api");
        admin.MapGet("", async (bool? activeOnly, LiveEventService s, CancellationToken ct) => Results.Ok(await s.ListEventsAsync(activeOnly ?? false, ct)));
        admin.MapPost("", async (CreateLiveEventRequest req, ClaimsPrincipal user, LiveEventService s, CancellationToken ct) => Results.Ok(await s.CreateEventAsync(req, user.GetRequiredUserId(), ct)));
        admin.MapPatch("/{id:guid}/toggle", async (Guid id, ToggleLiveEventRequest req, LiveEventService s, CancellationToken ct) => await s.ToggleEventAsync(id, req.IsActive, ct) ? Results.NoContent() : Results.NotFound());
        admin.MapPost("/announce", async (SystemAnnouncementRequest req, ClaimsPrincipal user, LiveEventService s, CancellationToken ct) => { await s.BroadcastAnnouncementAsync(req, user.GetRequiredUserId(), ct); return Results.Accepted(value: new Rpg.Application.Contracts.StatusMessageDto("accepted")); }).Produces<Rpg.Application.Contracts.StatusMessageDto>(202);
    }
}
