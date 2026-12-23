using System.Collections.Concurrent;
using System.Numerics;
using System.Threading.Channels;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Common;

namespace Rpg.Application.Runtime;

public sealed record SharedZoneStateSnapshot(Guid ZoneId, string AreaId, ulong AreaSeed, bool IsBossDoorLocked, bool IsExitUnlocked, IReadOnlyList<MonsterTickDto> Monsters, IReadOnlyList<MapBreakableDto>? Breakables, IReadOnlyList<MapInteractiveDto> Interactives, IReadOnlyList<GroundLootDto> GroundLoot, IReadOnlyList<ActiveHazardDto>? ActiveHazards, string? ExploredBase64, long Revision);

public sealed class SharedFieldZoneActor : IAsyncDisposable
{
    private readonly GameSessionController _session;
    private readonly Channel<Func<GameSessionController, Task>> _channel = Channel.CreateBounded<Func<GameSessionController, Task>>(new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly object _occupantGate = new();
    private readonly Dictionary<Guid, Vector2> _occupants = new();
    private readonly HashSet<Guid> _pausedOccupants = new();
    private readonly CancellationTokenSource _cts = new();
    private Task? _consumer;
    private Task? _ticker;
    private long _lastEmptyTicks;
    private long _ticks;
    private long _revision;
    private int _started;
    public Guid ZoneId { get; } = Guid.NewGuid();
    public string OwnerKey { get; internal set; }
    public Guid? PartyId { get; internal set; }
    public Guid OwnerCharacterId { get; }
    public string ChannelId { get; }
    public string AreaId { get; }
    public int Tier { get; }
    public ulong AreaSeed { get; }
    public int OccupantCount { get { lock (_occupantGate) return _occupants.Count; } }
    public bool IsDormant => OccupantCount == 0;
    public bool IsSoloPaused
    {
        get
        {
            lock (_occupantGate)
                return _occupants.Count == 1 &&
                       _pausedOccupants.Count == 1 &&
                       _occupants.Keys.All(id => _pausedOccupants.Contains(id));
        }
    }
    public DateTimeOffset? LastEmptyUtc { get { lock (_occupantGate) return _lastEmptyTicks == 0 ? null : new DateTimeOffset(_lastEmptyTicks, TimeSpan.Zero); } }
    public DateTimeOffset CreatedUtc { get; } = DateTimeOffset.UtcNow;
    public long CompletedTicks => Interlocked.Read(ref _ticks);
    public SharedZoneStateSnapshot? LatestSnapshot { get; private set; }

    public SharedFieldZoneActor(string ownerKey, Guid? partyId, Guid ownerCharacterId, string channelId, string areaId, int tier, ulong areaSeed, ContentRegistry? catalog = null)
    {
        OwnerKey = ownerKey; PartyId = partyId; OwnerCharacterId = ownerCharacterId; ChannelId = channelId; AreaId = areaId; Tier = tier; AreaSeed = areaSeed;
        _session = new GameSessionController(areaSeed, initializeStarterLoadout: false, catalog) { IsRealTimeMode = true, ChannelAreaSeedResolver = _ => areaSeed };
        _session.EnterArea(areaId, tier, forcePrivateInstance: false);
        _session.Player.Position = Vector2.Zero;
        _lastEmptyTicks = DateTimeOffset.UtcNow.UtcTicks;
    }

    public void JoinOccupant(Guid characterId, Vector2 pos, DateTimeOffset? nowUtc = null)
    {
        lock (_occupantGate)
        {
            _occupants[characterId] = pos;
            _lastEmptyTicks = 0;
        }
    }

    public bool CanPauseSolo(Guid characterId)
    {
        lock (_occupantGate)
            return _occupants.Count <= 1 && (_occupants.Count == 0 || _occupants.ContainsKey(characterId));
    }

    public bool SetCharacterPaused(Guid characterId, bool paused)
    {
        lock (_occupantGate)
        {
            if (paused)
            {
                if (_occupants.Count > 1)
                {
                    _pausedOccupants.Remove(characterId);
                    return false;
                }
                _pausedOccupants.Add(characterId);
                return _occupants.Count == 1 && _occupants.ContainsKey(characterId);
            }
            _pausedOccupants.Remove(characterId);
            return false;
        }
    }

    public void LeaveOccupant(Guid characterId, DateTimeOffset? nowUtc = null)
    {
        lock (_occupantGate)
        {
            _occupants.Remove(characterId);
            _pausedOccupants.Remove(characterId);
            if (_occupants.Count == 0)
                _lastEmptyTicks = (nowUtc ?? DateTimeOffset.UtcNow).UtcTicks;
        }
    }

    public void UpdateOccupantPosition(Guid characterId, Vector2 pos)
    {
        lock (_occupantGate)
        {
            if (_occupants.ContainsKey(characterId))
                _occupants[characterId] = pos;
        }
    }

    public IReadOnlyCollection<Guid> GetOccupantIds()
    {
        lock (_occupantGate) return _occupants.Keys.ToArray();
    }

    public Task<GameInstanceActor.CooperativeSkillHitResult> ApplySkillImpactAsync(
        Vector2 attackerOrigin,
        float baseDamage,
        string damageTypeStr,
        float targetX,
        float targetY,
        float radiusMeters,
        Guid attackerCharacterId,
        string attackerName,
        Guid? targetMonsterId = null,
        CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            var aim = new Vector2(targetX, targetY);
            if (targetMonsterId.HasValue)
            {
                var explicitTarget = session.ActiveMonsters.FirstOrDefault(m => m.Combatant.IsAlive && m.Combatant.Id == targetMonsterId.Value);
                if (explicitTarget != null) aim = explicitTarget.Combatant.Position;
            }

            float shatterRadius = MathF.Max(2.2f, radiusMeters);
            session.TryShatterBreakablesAlongImpact(attackerOrigin, aim, shatterRadius);

            float hitRadius = MathF.Max(2.5f, radiusMeters);
            var alive = session.ActiveMonsters.Where(m => m.Combatant.IsAlive).ToList();
            var hits = alive.Where(m => Vector2.Distance(m.Combatant.Position, aim) <= hitRadius).ToList();

            if (targetMonsterId.HasValue)
            {
                var explicitTarget = alive.FirstOrDefault(m => m.Combatant.Id == targetMonsterId.Value);
                if (explicitTarget != null && !hits.Contains(explicitTarget) &&
                    Vector2.Distance(explicitTarget.Combatant.Position, aim) <= MathF.Max(6f, radiusMeters + 2.5f))
                {
                    hits.Add(explicitTarget);
                }
            }

            if (hits.Count == 0 && alive.Count > 0)
            {
                var nearest = alive.OrderBy(m => Vector2.DistanceSquared(m.Combatant.Position, aim)).First();
                if (Vector2.Distance(nearest.Combatant.Position, aim) <= MathF.Max(4f, radiusMeters + 1.5f))
                    hits.Add(nearest);
            }

            var kills = new List<GameInstanceActor.CooperativeKillEvent>();
            foreach (var m in hits)
            {
                bool wasAlive = m.Combatant.IsAlive;
                float dmg = m.Combatant.IsImmuneToDamage ? 0f : MathF.Max(0f, baseDamage);
                if (!m.Combatant.IsImmuneToDamage)
                    m.Combatant.Health = MathF.Max(0f, m.Combatant.Health - dmg);
                session.FloatingNumbers.Add(new FloatingDamageTextEntry
                {
                    Text = $"{attackerName}: {dmg:F0}",
                    WorldPosition = m.Combatant.Position,
                    IsImmune = m.Combatant.IsImmuneToDamage,
                    RemainingSeconds = 0.8f,
                    TotalSeconds = 0.8f
                });
                if (wasAlive && !m.Combatant.IsAlive)
                {
                    kills.Add(new GameInstanceActor.CooperativeKillEvent(
                        m.Template.Id,
                        m.Template.Kind == Rpg.Core.Stats.CombatantKind.Boss,
                        (long)Math.Round(m.Template.ExperienceReward * m.RewardExperienceMultiplier, MidpointRounding.AwayFromZero),
                        m.Combatant.Level,
                        m.Combatant.Position));
                }
            }

            if (kills.Count > 0) session.HandleDefeatedMonsters();
            CaptureUnsafe(session);
            return new GameInstanceActor.CooperativeSkillHitResult(hits.Count, kills);
        }, ct);

    public Task<Rpg.Core.Items.ItemInstance?> ClaimGroundLootAsync(Guid itemInstanceId, CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            int idx = session.GroundLoot.FindIndex(g => g.Item.InstanceId == itemInstanceId);
            if (idx < 0) return (Rpg.Core.Items.ItemInstance?)null;
            var item = session.GroundLoot[idx].Item;
            session.GroundLoot.RemoveAt(idx);
            CaptureUnsafe(session);
            return item;
        }, ct);

    public Task<(bool Success, string? NavigateScreen, string Toast)> InteractByIdAsync(string interactiveId, Vector2 playerPos, CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            session.Player.Position = playerPos;
            bool ok = session.TryInteractById(interactiveId, out var nav);
            CaptureUnsafe(session);
            return (ok, nav, session.LastStatusToast);
        }, ct);

    public Task PushMonstersFromCheckpointAsync(Vector2 checkpoint, bool fullReset, float safeRadius = 14.0f, CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            if (fullReset)
            {
                session.RespawnAtCheckpoint();
            }
            else
            {
                foreach (var m in session.ActiveMonsters)
                {
                    if (!m.Combatant.IsAlive || m.State == Rpg.Core.AI.MonsterAiState.Dead) continue;
                    if (Vector2.Distance(m.Combatant.Position, checkpoint) < safeRadius)
                    {
                        var delta = m.Combatant.Position - checkpoint;
                        var dir = delta.LengthSquared() > 0.0001f ? Vector2.Normalize(delta) : Vector2.UnitX;
                        m.Combatant.Position = checkpoint + dir * safeRadius;
                        m.ResetCooldownsAndThreat();
                        m.State = Rpg.Core.AI.MonsterAiState.Idle;
                    }
                }
            }
            CaptureUnsafe(session);
            return true;
        }, ct);

    public Task<T> ExecuteAsync<T>(Func<GameSessionController, T> work, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Run(GameSessionController session) { try { tcs.TrySetResult(work(session)); } catch (Exception ex) { tcs.TrySetException(ex); } await Task.CompletedTask; }
        return Enqueue(Run, tcs, ct);
    }
    private async Task<T> Enqueue<T>(Func<GameSessionController, Task> action, TaskCompletionSource<T> tcs, CancellationToken ct)
    {
        await _channel.Writer.WriteAsync(action, ct).ConfigureAwait(false);
        return ct.CanBeCanceled ? await tcs.Task.WaitAsync(ct).ConfigureAwait(false) : await tcs.Task.ConfigureAwait(false);
    }
    public void StartLoop() { if (Interlocked.Exchange(ref _started, 1) != 0) return; _consumer = Task.Run(ConsumeAsync); _ticker = Task.Run(TickAsync); }
    private async Task ConsumeAsync() { try { await foreach (var work in _channel.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false)) await work(_session).ConfigureAwait(false); } catch (OperationCanceledException) { } }
    private async Task TickAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(RuntimeConfig.FixedTickDelta));
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                if (IsDormant || IsSoloPaused)
                {
                    await Task.Delay(100, _cts.Token).ConfigureAwait(false);
                    continue;
                }
                await ExecuteAsync(session =>
                {
                    Vector2[] positions;
                    lock (_occupantGate) positions = _occupants.Values.ToArray();
                    if (positions.Length > 0)
                        session.Player.Position = positions.OrderBy(p => Vector2.DistanceSquared(p, session.Player.Position)).First();
                    session.TickRealTime((float)RuntimeConfig.FixedTickDelta);
                    long tick = Interlocked.Increment(ref _ticks);
                    if (tick % 3 == 0) CaptureUnsafe(session);
                    return true;
                }, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }
    private void CaptureUnsafe(GameSessionController session) { var s = GameSnapshotMapper.BuildWorldTick(session, ZoneId, OwnerCharacterId, true, ChannelId); LatestSnapshot = new(ZoneId, s.AreaId, s.AreaSeed, s.IsBossDoorLocked, s.IsExitUnlocked, s.Monsters, s.Breakables, s.Interactives, s.GroundLoot, s.ActiveHazards, s.ExploredBase64, Interlocked.Increment(ref _revision)); }
    public Task<SharedZoneStateSnapshot> CaptureSnapshotNow(CancellationToken ct = default) => ExecuteAsync(session => { CaptureUnsafe(session); return LatestSnapshot!; }, ct);
    public static int RemainingTtlSeconds(TimeSpan ttl, DateTimeOffset nowUtc, bool isDormant = true, DateTimeOffset? lastEmptyUtc = null) => !isDormant ? (int)ttl.TotalSeconds : lastEmptyUtc.HasValue ? (int)Math.Max(0, (ttl - (nowUtc - lastEmptyUtc.Value)).TotalSeconds) : 0;
    public async ValueTask DisposeAsync() { _cts.Cancel(); _channel.Writer.TryComplete(); try { if (_ticker != null) await _ticker.ConfigureAwait(false); if (_consumer != null) await _consumer.ConfigureAwait(false); } catch (OperationCanceledException) { } _cts.Dispose(); }
}
