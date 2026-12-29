using System.Collections.Concurrent;
using System.Numerics;
using System.Threading.Channels;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Common;

namespace Rpg.Application.Runtime;

public sealed record SharedZoneStateSnapshot(Guid ZoneId, string AreaId, ulong AreaSeed, bool IsBossDoorLocked, bool IsExitUnlocked, IReadOnlyList<MonsterTickDto> Monsters, IReadOnlyList<MapBreakableDto>? Breakables, IReadOnlyList<MapInteractiveDto> Interactives, IReadOnlyList<GroundLootDto> GroundLoot, IReadOnlyList<ActiveHazardDto>? ActiveHazards, string? ExploredBase64, long Revision, IReadOnlyList<FloatingNumberDto>? FloatingNumbers = null, IReadOnlyList<VisualPingDto>? VisualPings = null);

public sealed class SharedFieldZoneActor : IAsyncDisposable
{
    private sealed record OccupantState(Vector2 Position, bool IsAlive, bool IsImmuneToDamage);

    private readonly GameSessionController _session;
    private readonly Channel<Func<GameSessionController, Task>> _channel = Channel.CreateBounded<Func<GameSessionController, Task>>(new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly object _occupantGate = new();
    private readonly Dictionary<Guid, OccupantState> _occupants = new();
    private readonly HashSet<Guid> _pausedOccupants = new();
    private readonly CancellationTokenSource _cts = new();
    private Task? _consumer;
    private Task? _ticker;
    private long _lastEmptyTicks;
    private long _ticks;
    private long _revision;
    private int _started;
    public Action<Guid, GameSessionController.ExternalPlayerDamageEvent>? OnOccupantDamaged { get; set; }
    public Action<Guid, GameSessionController.ExternalKillRewardEvent>? OnZoneReward { get; set; }
    public Guid ZoneId { get; } = Guid.NewGuid();
    public string OwnerKey { get; internal set; }
    public Guid? PartyId { get; internal set; }
    public Guid OwnerCharacterId { get; }
    public string ChannelId { get; }
    public string AreaId { get; }
    public int Tier { get; }
    public ulong AreaSeed { get; }
    public Rpg.Application.Party.PartyLootMode LootMode { get; set; } = Rpg.Application.Party.PartyLootMode.FreeForAll;
    private readonly Dictionary<Guid, Guid> _lootOwners = new();
    private int _roundRobinCursor;

    public static bool CanClaimLoot(Guid characterId, Guid? lootOwnerId, Rpg.Application.Party.PartyLootMode mode)
    {
        if (mode == Rpg.Application.Party.PartyLootMode.FreeForAll) return true;
        if (!lootOwnerId.HasValue || lootOwnerId.Value == Guid.Empty) return true;
        return lootOwnerId.Value == characterId;
    }

    private bool CanClaimLootItem(Guid claimantCharacterId, Guid itemInstanceId)
    {
        Guid? owner = null;
        lock (_occupantGate)
        {
            if (_lootOwners.TryGetValue(itemInstanceId, out var recorded)) owner = recorded;
        }
        return CanClaimLoot(claimantCharacterId, owner, LootMode);
    }

    public void AssignLootOwner(Guid itemInstanceId, Guid? ownerCharacterId = null)
    {
        lock (_occupantGate)
        {
            if (ownerCharacterId.HasValue && ownerCharacterId.Value != Guid.Empty)
            {
                _lootOwners[itemInstanceId] = ownerCharacterId.Value;
                return;
            }
            if (LootMode == Rpg.Application.Party.PartyLootMode.RoundRobin && _occupants.Count > 0)
            {
                var ids = _occupants.Keys.OrderBy(x => x).ToArray();
                _lootOwners[itemInstanceId] = ids[_roundRobinCursor % ids.Length];
                _roundRobinCursor++;
            }
        }
    }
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

    /// <summary>
    /// LiveEvent BossInvasion intensity resolver forwarded to the zone session. When it yields a positive value the zone
    /// ticks a timed roaming invasion boss (non-town zones only); kill bonuses reach occupants through <see cref="OnZoneReward"/>.
    /// </summary>
    public Func<float>? BossInvasionModifierResolver
    {
        get => _session.BossInvasionModifierResolver;
        set => _session.BossInvasionModifierResolver = value;
    }

    public SharedFieldZoneActor(string ownerKey, Guid? partyId, Guid ownerCharacterId, string channelId, string areaId, int tier, ulong areaSeed, ContentRegistry? catalog = null)
    {
        OwnerKey = ownerKey; PartyId = partyId; OwnerCharacterId = ownerCharacterId; ChannelId = channelId; AreaId = areaId; Tier = tier; AreaSeed = areaSeed;
        _session = new GameSessionController(areaSeed, initializeStarterLoadout: false, catalog) { IsRealTimeMode = true, ChannelAreaSeedResolver = _ => areaSeed };
        _session.ExternalPlayerDamageSink = DispatchExternalDamageToOccupants;
        _session.ExternalKillRewardSink = reward => OnZoneReward?.Invoke(ZoneId, reward);
        _session.EnterArea(areaId, tier, forcePrivateInstance: false);
        _session.Player.Position = Vector2.Zero;
        _lastEmptyTicks = DateTimeOffset.UtcNow.UtcTicks;
    }

    private void DispatchExternalDamageToOccupants(GameSessionController.ExternalPlayerDamageEvent evt)
    {
        List<(Guid CharId, OccupantState State)> targets;
        lock (_occupantGate)
        {
            targets = _occupants
                .Where(kv => kv.Value.IsAlive && !kv.Value.IsImmuneToDamage)
                .Select(kv => (kv.Key, kv.Value))
                .ToList();
        }
        if (targets.Count == 0) return;

        var handler = OnOccupantDamaged;
        if (handler == null) return;

        if (evt.IsHazard || evt.IsVolatileBurst)
        {
            float maxDist = MathF.Max(1.5f, evt.RadiusMeters);
            foreach (var t in targets)
            {
                if (Vector2.Distance(t.State.Position, evt.SourcePosition) <= maxDist)
                {
                    handler(t.CharId, evt);
                }
            }
            return;
        }

        var nearest = targets
            .OrderBy(t => Vector2.DistanceSquared(t.State.Position, evt.SourcePosition))
            .First();
        if (IsWithinMonsterDamageReach(nearest.State.Position, evt.SourcePosition, evt.RadiusMeters))
        {
            handler(nearest.CharId, evt);
        }
    }

    public const float MonsterDamageSyncAllowanceMeters = 0.5f;

    public static bool IsWithinMonsterDamageReach(Vector2 occupantPosition, Vector2 sourcePosition, float radiusMeters)
    {
        float maxDist = radiusMeters > 0f ? radiusMeters + MonsterDamageSyncAllowanceMeters : 20f;
        return Vector2.Distance(occupantPosition, sourcePosition) <= maxDist;
    }

    public void JoinOccupant(Guid characterId, Vector2 pos, DateTimeOffset? nowUtc = null)
    {
        lock (_occupantGate)
        {
            _occupants[characterId] = new OccupantState(pos, IsAlive: true, IsImmuneToDamage: false);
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
            if (_occupants.TryGetValue(characterId, out var prev))
                _occupants[characterId] = prev with { Position = pos };
        }
    }

    public void UpdateOccupantState(Guid characterId, Vector2 pos, bool isAlive, bool isImmuneToDamage)
    {
        lock (_occupantGate)
        {
            if (_occupants.ContainsKey(characterId))
                _occupants[characterId] = new OccupantState(pos, isAlive, isImmuneToDamage);
        }
    }

    public bool TryGetOccupantPosition(Guid characterId, out Vector2 pos)
    {
        lock (_occupantGate)
        {
            if (_occupants.TryGetValue(characterId, out var state))
            {
                pos = state.Position;
                return true;
            }
            pos = default;
            return false;
        }
    }

    public Task<Rpg.Core.Skills.SkillExecutionResult> ExecutePlayerSkillAsync(
        Rpg.Core.Combat.Combatant casterSnapshot,
        Rpg.Core.Skills.SkillData skill,
        Rpg.Core.Skills.ComposedSkill composed,
        Vector2 aimPos,
        float weaponAverageDamage,
        Guid? targetMonsterId = null,
        CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            var res = session.ExecuteExternalSkillCast(casterSnapshot, skill, composed, aimPos, weaponAverageDamage, targetMonsterId);
            CaptureUnsafe(session);
            return res;
        }, ct);

    public Task<(Rpg.Core.Items.ItemInstance? ClaimedItem, bool Interacted, string? NavigateScreen, string? Toast, Rpg.Application.Contracts.StatusToastDto? ToastStructured, GameSessionController.InteractivePersonalCredit? PersonalCredit)> TryQuickInteractAsync(
        Vector2 playerPos,
        float pickupRangeMeters,
        Rpg.Core.Items.ItemRarity minRarity,
        string? lootFilterMode,
        float interactRangeMeters,
        Guid claimantCharacterId,
        int? availableVigor = null,
        CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            session.Player.Position = playerPos;
            var item = session.TryClaimNearestLoot(
                pickupRangeMeters,
                minRarity,
                lootFilterMode,
                id => CanClaimLootItem(claimantCharacterId, id));
            if (item != null)
            {
                lock (_occupantGate) { _lootOwners.Remove(item.InstanceId); }
                CaptureUnsafe(session);
                return (item, true, (string?)null, (string?)$"Picked up {item.DisplayName}", (Rpg.Application.Contracts.StatusToastDto?)null, (GameSessionController.InteractivePersonalCredit?)null);
            }
            bool interacted = session.TryInteractWorldObjectAt(playerPos, out var nav, out var credit, interactRangeMeters, applyPersonalCredit: false, availableVigor: availableVigor);
            CaptureUnsafe(session);
            return ((Rpg.Core.Items.ItemInstance?)null, interacted, nav, interacted ? session.LastStatusToast : null, interacted ? session.LastStatusToastStructured : null, interacted ? credit : null);
        }, ct);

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
                if (explicitTarget != null)
                {
                    aim = explicitTarget.Combatant.Position;
                    Rpg.Core.AI.EnemyAiSystem.RecordThreat(explicitTarget, attackerCharacterId, MathF.Max(1f, baseDamage));
                }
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

    public Task<Rpg.Core.Items.ItemInstance?> ClaimGroundLootAsync(Guid itemInstanceId, Vector2 playerPos, Guid claimantCharacterId, CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            int idx = session.GroundLoot.FindIndex(g => g.Item.InstanceId == itemInstanceId);
            if (idx < 0) return (Rpg.Core.Items.ItemInstance?)null;
            var range = Rpg.Core.Common.RuntimeConfig.GroundLootPickupRangeMeters + 0.4f;
            if (Vector2.DistanceSquared(playerPos, session.GroundLoot[idx].WorldPosition) > range * range) return null;
            if (!CanClaimLootItem(claimantCharacterId, itemInstanceId)) return (Rpg.Core.Items.ItemInstance?)null;
            var item = session.GroundLoot[idx].Item;
            session.GroundLoot.RemoveAt(idx);
            lock (_occupantGate) { _lootOwners.Remove(itemInstanceId); }
            CaptureUnsafe(session);
            return item;
        }, ct);

    public Task<(bool Success, string? NavigateScreen, string Toast, Rpg.Application.Contracts.StatusToastDto? ToastStructured, GameSessionController.InteractivePersonalCredit? PersonalCredit)> InteractByIdAsync(string interactiveId, Vector2 playerPos, int? availableVigor = null, CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            session.Player.Position = playerPos;
            bool ok = session.TryInteractById(interactiveId, out var nav, out var credit, applyPersonalCredit: false, availableVigor: availableVigor);
            CaptureUnsafe(session);
            return (ok, nav, session.LastStatusToast, session.LastStatusToastStructured, ok ? credit : null);
        }, ct);

    public Task PushMonstersFromCheckpointAsync(Vector2 checkpoint, bool fullReset, float safeRadius = 14.0f, CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            session.HandlePlayerRespawnInZone(checkpoint, isFullWipe: fullReset, safeRadius: safeRadius);
            CaptureUnsafe(session);
            return true;
        }, ct);

    /// <summary>Attempts an immediate invasion-boss spawn inside the zone; returns the spawned monster id, or null.</summary>
    public Task<Guid?> TrySpawnInvasionBossAsync(CancellationToken ct = default)
        => ExecuteAsync(session =>
        {
            var boss = session.TrySpawnInvasionBoss();
            CaptureUnsafe(session);
            return boss?.Combatant.Id;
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
                    OccupantState[] occs;
                    lock (_occupantGate) occs = _occupants.Values.ToArray();
                    foreach (var occ in occs)
                    {
                        session.WorldMap.CurrentMapInstance?.RevealAround(occ.Position);
                    }
                    var aliveOccs = occs.Where(o => o.IsAlive).ToArray();
                    if (aliveOccs.Length > 0)
                    {
                        var target = aliveOccs.OrderBy(o => Vector2.DistanceSquared(o.Position, session.Player.Position)).First();
                        session.Player.Position = target.Position;
                        session.Player.IsImmuneToDamage = target.IsImmuneToDamage;
                    }
                    else
                    {
                        session.Player.IsImmuneToDamage = true;
                    }
                    // Keep the proxy target alive so zone simulation and monster AI never freeze.
                    session.Player.Health = session.Player.MaxHealth;
                    session.Player.EnergyShield = session.Player.MaxEnergyShield;
                    session.StepSimulationTicks(1);
                    if (session.BossInvasionModifierResolver != null || session.ActiveInvasionBoss != null)
                        session.TickInvasionBoss((float)RuntimeConfig.FixedTickDelta);
                    long tick = Interlocked.Increment(ref _ticks);
                    if (tick % 3 == 0) CaptureUnsafe(session);
                    return true;
                }, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }
    private void CaptureUnsafe(GameSessionController session) { var s = GameSnapshotMapper.BuildWorldTick(session, ZoneId, OwnerCharacterId, true, ChannelId); LatestSnapshot = new(ZoneId, s.AreaId, s.AreaSeed, s.IsBossDoorLocked, s.IsExitUnlocked, s.Monsters, s.Breakables, s.Interactives, s.GroundLoot, s.ActiveHazards, s.ExploredBase64, Interlocked.Increment(ref _revision), s.FloatingNumbers, s.VisualPings); }
    public Task<SharedZoneStateSnapshot> CaptureSnapshotNow(CancellationToken ct = default) => ExecuteAsync(session => { CaptureUnsafe(session); return LatestSnapshot!; }, ct);
    public static int RemainingTtlSeconds(TimeSpan ttl, DateTimeOffset nowUtc, bool isDormant = true, DateTimeOffset? lastEmptyUtc = null) => !isDormant ? (int)ttl.TotalSeconds : lastEmptyUtc.HasValue ? (int)Math.Max(0, (ttl - (nowUtc - lastEmptyUtc.Value)).TotalSeconds) : 0;
    public async ValueTask DisposeAsync() { _cts.Cancel(); _channel.Writer.TryComplete(); try { if (_ticker != null) await _ticker.ConfigureAwait(false); if (_consumer != null) await _consumer.ConfigureAwait(false); } catch (OperationCanceledException) { } _cts.Dispose(); }
}
