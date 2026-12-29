using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Rpg.Api.Hubs;
using Rpg.Application.Channels;
using Rpg.Application.Contracts;
using Rpg.Application.Modules;
using Rpg.Application.Party;
using Rpg.Application.Runtime;
using Rpg.Application.Session;

namespace Rpg.Api.Services;

public sealed record EnterWorldResponse(
    Guid InstanceId,
    MapTerrainSnapshot MapTerrain,
    WorldTickSnapshot WorldTick,
    InventoryAndBuildSnapshot Build,
    ChannelSummaryDto Channel,
    IReadOnlyList<ChannelChatMessageDto> RecentChat);

public sealed record SwitchChannelResponse(
    bool Success,
    string Message,
    ChannelSummaryDto Channel,
    MapTerrainSnapshot MapTerrain,
    WorldTickSnapshot WorldTick,
    InventoryAndBuildSnapshot Build,
    IReadOnlyList<ChannelChatMessageDto> RecentChat,
    StatusToastDto? MessageStructured = null);

public sealed record InstanceHealthSummaryDto(int ActiveInstances, int TotalConnectedClients, double AvgTickMs, double MaxTickMs, long TotalDroppedBroadcasts);

/// <summary>
/// Manages active single-writer `GameInstanceActor` instances keyed by `InstanceId` (and indexed by `CharacterId`),
/// binds characters to Realm Channels with deterministic shared map seeds, auto-saves dirty instances, and evicts idle ones.
/// </summary>
public sealed class GameInstanceManager : IHostedService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleEvictionAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan AdminProbeIdleSkipAfter = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<Guid, GameInstanceActor> _instances = new();
    private readonly ConcurrentDictionary<Guid, Guid> _characterToInstance = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastCheckpointUtc = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, byte>> _instanceConnections = new();
    private readonly ConcurrentDictionary<Guid, Guid> _characterFieldZones = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _actorBindLocks = new();
    private readonly FieldZoneRegistry _fieldZones;
    private readonly CharacterWriteCoordinator _writeCoordinator;
    private readonly CharacterPersistenceService _persistence;
    private readonly ChannelDirectory _channels;
    private readonly IHubContext<GameHub> _hubContext;
    private readonly ILogger<GameInstanceManager> _logger;
    private readonly ILiveEventModifierProvider? _liveEvents;
    private readonly Rpg.Content.ContentRegistry? _catalog;
    private readonly CancellationTokenSource _cts = new();
    private Task? _sweepTask;

    public Action<Guid, string, IReadOnlyList<MonsterTickDto>>? OnLeaderMonstersPublished { get; set; }
    public Func<Guid, string, IReadOnlyList<MonsterTickDto>?>? PartyMonstersProvider { get; set; }
    public Action<Guid, string, float, float, bool, int>? OnMemberVitalsUpdated { get; set; }
    public Action<Guid, string>? OnPartyChannelChanged { get; set; }
    public Func<Guid, Guid?>? PartyIdProvider { get; set; }
    public FieldZoneRegistry FieldZones => _fieldZones;
    public SharedFieldZoneActor? GetFieldZoneForCharacter(Guid characterId)
        => _characterFieldZones.TryGetValue(characterId, out var id) ? _fieldZones.GetZoneById(id) : null;

    public int ActiveInstanceCount => _instances.Count;

    public GameInstanceActor? GetActorByCharacterId(Guid characterId)
        => _characterToInstance.TryGetValue(characterId, out var instId) && _instances.TryGetValue(instId, out var actor)
            ? actor
            : null;

    public GameInstanceActor? FindFirstActorForUser(Guid userId)
        => _instances.Values.FirstOrDefault(a => a.OwnerUserId == userId);

    public GameInstanceManager(
        CharacterPersistenceService persistence,
        ChannelDirectory channels,
        IHubContext<GameHub> hubContext,
        ILogger<GameInstanceManager> logger,
        ILiveEventModifierProvider? liveEvents = null,
        CharacterWriteCoordinator? writeCoordinator = null,
        Rpg.Content.ContentRegistry? catalog = null,
        FieldZoneRegistry? fieldZones = null)
    {
        _persistence = persistence;
        _channels = channels;
        _hubContext = hubContext;
        _logger = logger;
        _liveEvents = liveEvents;
        _writeCoordinator = writeCoordinator ?? new CharacterWriteCoordinator();
        _catalog = catalog;
        _fieldZones = fieldZones ?? new FieldZoneRegistry();
    }

    public void RegisterConnection(Guid instanceId, string connectionId)
        => _instanceConnections.GetOrAdd(instanceId, _ => new ConcurrentDictionary<string, byte>())[connectionId] = 0;

    public void UnregisterConnection(Guid instanceId, string connectionId)
    {
        if (!_instanceConnections.TryGetValue(instanceId, out var connections)) return;
        connections.TryRemove(connectionId, out _);
        if (connections.IsEmpty) _instanceConnections.TryRemove(instanceId, out _);
    }

    public async Task MoveConnectionsChannelAsync(Guid instanceId, string? oldChannelId, string newChannelId, CancellationToken ct = default)
    {
        if (!_instanceConnections.TryGetValue(instanceId, out var connections)) return;
        foreach (var connectionId in connections.Keys)
        {
            if (!string.IsNullOrWhiteSpace(oldChannelId)) await _hubContext.Groups.RemoveFromGroupAsync(connectionId, GameHub.ChannelGroupName(oldChannelId), ct);
            await _hubContext.Groups.AddToGroupAsync(connectionId, GameHub.ChannelGroupName(newChannelId), ct);
        }
    }

    public async Task DetachCharacterFromFieldZoneAsync(GameInstanceActor actor, CancellationToken ct = default)
    {
        var bindLock = _actorBindLocks.GetOrAdd(actor.InstanceId, _ => new SemaphoreSlim(1, 1));
        await bindLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _fieldZones.DetachCharacter(actor.CharacterId);
            _characterFieldZones.TryRemove(actor.CharacterId, out _);
            actor.ActiveFieldZoneId = null;
            await actor.ExecuteAsync(s => { s.ActiveFieldZoneId = null; return true; }, ct).ConfigureAwait(false);
        }
        finally
        {
            bindLock.Release();
        }
    }

    public async Task<(bool RejoinedExisting, bool PreviousExpired, bool CooldownRejected, Guid? ZoneId)> BindActorToAreaAsync(
        GameInstanceActor actor,
        string areaId,
        int tier,
        bool forceNew = false,
        Guid? preferredZoneId = null,
        CancellationToken ct = default)
    {
        var bindLock = _actorBindLocks.GetOrAdd(actor.InstanceId, _ => new SemaphoreSlim(1, 1));
        await bindLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            bool isTown = await actor.ExecuteAsync(s => s.IsTownArea(areaId), ct);
            if (isTown)
            {
                _fieldZones.DetachCharacter(actor.CharacterId);
                _characterFieldZones.TryRemove(actor.CharacterId, out _);
                actor.ActiveFieldZoneId = null;
                var meta = await actor.ExecuteAsync(s =>
                {
                    s.ChannelAreaSeedResolver = a => ChannelDirectory.GetSharedAreaSeed(actor.ChannelId, a);
                    s.ActiveFieldZoneId = null;
                    s.EnterArea(areaId, tier, forcePrivateInstance: false);
                    return (s.Player.Name, Archetype: s.ActiveBuildArchetype, Level: s.Progression.Level);
                }, ct);
                _channels.TryJoinOrMoveChannel(
                    actor.ChannelId, actor.CharacterId, actor.OwnerUserId,
                    meta.Name, meta.Archetype, meta.Level, areaId,
                    isPrivateInstance: false, out _, out _,
                    isTown: true, fieldZoneId: null);
                return (false, false, false, null);
            }

            var partyId = PartyIdProvider?.Invoke(actor.CharacterId);
            var ownerKey = FieldZoneRegistry.BuildOwnerKey(partyId, actor.CharacterId);
            SharedFieldZoneActor? zone = preferredZoneId.HasValue ? _fieldZones.GetZoneById(preferredZoneId.Value) : null;
            bool rejoined = zone != null &&
                string.Equals(zone.OwnerKey, ownerKey, StringComparison.Ordinal) &&
                zone.AreaId.Equals(areaId, StringComparison.OrdinalIgnoreCase) &&
                zone.Tier == tier &&
                !(zone.IsDormant && zone.LastEmptyUtc is { } empty && DateTimeOffset.UtcNow - empty >= FieldZoneRegistry.DefaultEmptyRetentionTtl);
            bool expired = preferredZoneId.HasValue && zone != null && !rejoined;
            bool cooldownRejected = false;

            if (!rejoined)
            {
                var created = _fieldZones.GetOrCreateZone(ownerKey, partyId, actor.CharacterId, actor.ChannelId, areaId, tier, _catalog, forceNew);
                zone = created.Zone;
                rejoined = created.RejoinedExisting;
                expired = expired || created.PreviousExpired;
                cooldownRejected = created.CooldownRejected;
            }

            if (zone == null)
                return (false, expired, cooldownRejected, null);

            EnsureFieldZoneCallbacksWired(zone);
            actor.ActiveFieldZoneId = zone.ZoneId;
            var playerMeta = await actor.ExecuteAsync(s =>
            {
                s.ChannelAreaSeedResolver = _ => zone.AreaSeed;
                s.ActiveFieldZoneId = zone.ZoneId;
                s.EnterArea(areaId, tier, forcePrivateInstance: false);
                return (s.Player.Name, Archetype: s.ActiveBuildArchetype, Level: s.Progression.Level, s.Player.Position, s.Player.IsAlive, s.Player.IsImmuneToDamage);
            }, ct);

            _fieldZones.BindCharacterToZone(actor.CharacterId, zone.ZoneId, playerMeta.Position);
            zone.UpdateOccupantState(actor.CharacterId, playerMeta.Position, playerMeta.IsAlive, playerMeta.IsImmuneToDamage);
            _characterFieldZones[actor.CharacterId] = zone.ZoneId;
            await zone.CaptureSnapshotNow(ct);
            _channels.TryJoinOrMoveChannel(
                actor.ChannelId, actor.CharacterId, actor.OwnerUserId,
                playerMeta.Name, playerMeta.Archetype, playerMeta.Level, areaId,
                isPrivateInstance: true, out _, out _,
                isTown: false, fieldZoneId: zone.ZoneId);
            return (rejoined, expired, cooldownRejected, zone.ZoneId);
        }
        finally
        {
            bindLock.Release();
        }
    }

    private void EnsureFieldZoneCallbacksWired(SharedFieldZoneActor zone)
    {
        zone.OnOccupantDamaged = (charId, evt) =>
            GetActorByCharacterId(charId)?.EnqueueCommand(s => s.ApplyExternalDamage(evt));
        zone.OnZoneReward = DistributeZoneReward;
    }

    private void DistributeZoneReward(Guid zoneId, GameSessionController.ExternalKillRewardEvent reward)
    {
        var zone = _fieldZones.GetZoneById(zoneId);
        if (zone == null) return;
        var occupantIds = zone.GetOccupantIds();
        if (occupantIds.Count == 0) return;

        bool isPartyShare = occupantIds.Count > 1;
        foreach (var cid in occupantIds)
        {
            if (isPartyShare && !reward.IsBoss &&
                (!zone.TryGetOccupantPosition(cid, out var pos) ||
                 !SharedZoneRegistry.IsWithinShareRadius(reward.Position, pos)))
            {
                continue;
            }
            var actor = GetActorByCharacterId(cid);
            actor?.EnqueueCommand(s => s.ApplyExternalKillReward(reward, isPartyShare));
        }
    }

    public async Task PushSnapshotsAsync(GameInstanceActor actor, CancellationToken ct = default)
    {
        var pair = await actor.ExecuteAsync(s => actor.BuildCurrentSnapshots(s, includeExplored: true), ct);
        string groupName = GameHub.GroupName(actor.InstanceId);
        await _hubContext.Clients.Group(groupName).SendAsync("MapTerrain", pair.Map, ct);
        await _hubContext.Clients.Group(groupName).SendAsync("WorldTick", pair.Tick, ct);
    }

    public IReadOnlyList<ActiveFieldInstanceDto> GetActiveFieldInstances(Guid characterId) =>
        _fieldZones.ListZonesForOwner(FieldZoneRegistry.BuildOwnerKey(PartyIdProvider?.Invoke(characterId), characterId));

    public InventoryAndBuildSnapshot BuildEnrichedBuildSnapshot(GameSessionController session, Guid characterId)
    {
        var build = GameSnapshotMapper.BuildInventoryAndBuild(session, characterId);
        return build with { ActiveFieldZoneId = session.ActiveFieldZoneId, ActiveFieldInstances = GetActiveFieldInstances(characterId) };
    }

    private int _stopped;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _sweepTask = Task.Run(RunSweepLoopAsync);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        _cts.Cancel();
        if (_sweepTask != null)
        {
            try { await _sweepTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.LogWarning(ex, "Instance sweep loop ended with error during shutdown."); }
        }

        await Parallel.ForEachAsync(
            _instances.Keys.ToArray(),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (id, token) => await SaveAndEvictAsync(id, token).ConfigureAwait(false))
            .ConfigureAwait(false);
        await _fieldZones.DisposeAllAsync().ConfigureAwait(false);
        _cts.Dispose();
    }

    public async Task<ServiceResult<EnterWorldResponse>> EnterWorldAsync(
        Guid userId,
        Guid characterId,
        string? requestedChannelId = null,
        CancellationToken ct = default)
    {
        await using var gate = await _writeCoordinator.AcquireCharacterAsync(characterId, ct);
        return await EnterWorldCoreAsync(userId, characterId, requestedChannelId, ct);
    }

    private async Task<ServiceResult<EnterWorldResponse>> EnterWorldCoreAsync(
        Guid userId,
        Guid characterId,
        string? requestedChannelId,
        CancellationToken ct)
    {
        if (_characterToInstance.TryGetValue(characterId, out var existingId) &&
            _instances.TryGetValue(existingId, out var existingActor))
        {
            if (existingActor.OwnerUserId != userId)
                return new(false, null, 403, "You do not own this character.", "err.char.not_owner");

            var prep = await existingActor.ExecuteAsync(session =>
            {
                var p = session.PrepareForWorldLogin();
                return (
                    p.TargetAreaId,
                    p.MovedToTown,
                    p.WasRevived,
                    IsTargetTown: session.IsTownArea(p.TargetAreaId),
                    Tier: session.WorldMap.CurrentEndgameTier,
                    ZoneId: existingActor.ActiveFieldZoneId ?? session.ActiveFieldZoneId,
                    Pos: session.Player.Position,
                    Checkpoint: session.WorldMap.ActiveCheckpoint);
            }, ct);

            if (prep.MovedToTown || prep.IsTargetTown)
            {
                await BindActorToAreaAsync(existingActor, prep.TargetAreaId, prep.Tier, ct: ct);
                await existingActor.ExecuteAsync(session =>
                {
                    session.Player.RestoreFullResources();
                    session.RefillAllFlaskCharges();
                    return true;
                }, ct);
            }
            else if (_fieldZones.GetZoneForCharacter(characterId) == null)
            {
                await BindActorToAreaAsync(existingActor, prep.TargetAreaId, prep.Tier, preferredZoneId: prep.ZoneId, ct: ct);
                await existingActor.ExecuteAsync(session =>
                {
                    session.Player.RestoreFullResources();
                    session.RefillAllFlaskCharges();
                    return true;
                }, ct);
            }
            else if (prep.WasRevived && existingActor.ActiveFieldZoneId is { } activeZoneId && _fieldZones.GetZoneById(activeZoneId) is { } activeZone)
            {
                activeZone.UpdateOccupantState(characterId, prep.Pos, isAlive: true, isImmuneToDamage: false);
                await activeZone.PushMonstersFromCheckpointAsync(prep.Checkpoint, fullReset: activeZone.OccupantCount <= 1, ct: ct);
            }

            if (prep.MovedToTown || prep.WasRevived)
            {
                existingActor.MarkDirty();
                await SaveInstanceCoreAsync(existingActor, ct);
            }

            if (!string.IsNullOrWhiteSpace(requestedChannelId) &&
                !existingActor.ChannelId.Equals(requestedChannelId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                var switched = await SwitchChannelAsync(userId, existingId, requestedChannelId, ct);
                if (!switched.Success || switched.Value == null)
                    return new(false, null, switched.StatusCode, switched.ErrorMessage, switched.ErrorKey, switched.ErrorArgs);

                var sw = switched.Value;
                return new(true, new EnterWorldResponse(existingId, sw.MapTerrain, sw.WorldTick, sw.Build, sw.Channel, sw.RecentChat), 200);
            }

            var existingSnap = await existingActor.ExecuteAsync(session =>
            {
                string areaId = session.WorldMap.CurrentArea?.Id ?? "AR01";
                bool isTown = session.IsTownArea(areaId);
                Guid? zoneId = isTown ? null : (existingActor.ActiveFieldZoneId ?? session.ActiveFieldZoneId);
                _channels.TryJoinOrMoveChannel(
                    existingActor.ChannelId, characterId, userId,
                    session.Player.Name, session.ActiveBuildArchetype,
                    session.Progression.Level, areaId,
                    session.IsPrivateMapInstance, out _, out _,
                    isTown: isTown, fieldZoneId: zoneId);
                var pair = existingActor.BuildCurrentSnapshots(session, includeExplored: true);
                var build = BuildEnrichedBuildSnapshot(session, characterId);
                return (pair.Map, pair.Tick, build, areaId);
            }, ct);

            var existingCh = _channels.GetChannelSummary(existingActor.ChannelId)
                ?? _channels.GetChannelSummary(_channels.GetDefaultChannelId())!;
            var existingChat = _channels.GetRecentChat(existingActor.ChannelId, existingSnap.areaId);
            return new(true, new EnterWorldResponse(existingId, existingSnap.Map, existingSnap.Tick, existingSnap.build, existingCh, existingChat), 200);
        }

        var load = await _persistence.LoadCharacterAsync(userId, characterId, ct);
        if (!load.Success || load.Value == null)
            return new(false, null, load.StatusCode, load.ErrorMessage, load.ErrorKey, load.ErrorArgs);

        var rec = load.Value;
        string targetChannelId = !string.IsNullOrWhiteSpace(requestedChannelId)
            ? requestedChannelId.Trim().ToLowerInvariant()
            : (_channels.GetDefinition(rec.LastChannelId) != null ? rec.LastChannelId : _channels.GetDefaultChannelId());

        var targetDef = _channels.GetDefinition(targetChannelId);
        if (targetDef == null)
            return new(false, null, 404, $"Channel '{targetChannelId}' not found.", "err.channel.not_found", [new(targetChannelId)]);

        var session = new GameSessionController(rec.SaveModel.RngState.Seed, initializeStarterLoadout: false, catalog: _catalog)
        {
            ChannelAreaSeedResolver = areaId => ChannelDirectory.GetSharedAreaSeed(targetDef.Id, areaId),
            XpEventMultiplierResolver = _liveEvents is null ? null : _liveEvents.GetXpMultiplier,
            ComponentDropMultiplierResolver = _liveEvents is null ? null : _liveEvents.GetComponentDropMultiplier
        };
        session.LoadFromSaveModel(rec.SaveModel, rec.Archetype);
        var loginPrep = session.PrepareForWorldLogin();
        string initialArea = loginPrep.TargetAreaId;

        if (!_channels.TryJoinOrMoveChannel(
            targetDef.Id, characterId, userId, rec.Name, rec.Archetype,
            rec.SaveModel.Level, initialArea, isPrivateInstance: false, out var joinedDef, out string joinErr))
        {
            bool isFull = joinErr.StartsWith("CHANNEL_FULL", StringComparison.Ordinal);
            return new(false, null, isFull ? 409 : 400, joinErr, isFull ? "err.channel.full" : "err.channel.join_failed", [new(targetDef.Code), new(targetDef.Name)]);
        }

        if (!joinedDef!.Id.Equals(targetDef.Id, StringComparison.OrdinalIgnoreCase))
        {
            session.ChannelAreaSeedResolver = areaId => ChannelDirectory.GetSharedAreaSeed(joinedDef.Id, areaId);
        }

        var instanceId = Guid.NewGuid();
        var actor = new GameInstanceActor(
            instanceId, userId, characterId, session, rec.Archetype, _channels, joinedDef.Id, joinedDef.Name,
            onError: (msg, ex) =>
            {
                try { _logger.LogWarning(ex, "{Message}", msg); }
                catch (ObjectDisposedException) { }
            })
        {
            PersistedRowVersion = rec.RowVersion,
            FieldZoneSnapshotProvider = zoneId => _fieldZones.GetZoneById(zoneId)?.LatestSnapshot,
            OnOccupantMoved = (zoneId, pos) => _fieldZones.GetZoneById(zoneId)?.UpdateOccupantPosition(characterId, pos),
            OnOccupantStateUpdated = (zoneId, pos, alive, immune) => _fieldZones.GetZoneById(zoneId)?.UpdateOccupantState(characterId, pos, alive, immune),
            FieldInstancesProvider = (partyId, charId) => _fieldZones.ListZonesForOwner(FieldZoneRegistry.BuildOwnerKey(partyId, charId)),
            PartyMonstersProvider = (cid, area) => PartyMonstersProvider?.Invoke(cid, area),
            OnVitalsUpdated = (cid, area, hp, maxHp, alive, lvl) => OnMemberVitalsUpdated?.Invoke(cid, area, hp, maxHp, alive, lvl),
            OnMilestoneReached = reason => CheckpointSaveAsync(instanceId, reason, forceImmediate: reason != "loot", _cts.Token)
        };
        _instances[instanceId] = actor;
        _characterToInstance[characterId] = instanceId;

        string groupName = GameHub.GroupName(instanceId);
        actor.StartLoop(
            onTickSnapshot: tick =>
            {
                OnLeaderMonstersPublished?.Invoke(actor.CharacterId, tick.AreaId, tick.Monsters);
                return _hubContext.Clients.Group(groupName).SendAsync("WorldTick", tick);
            },
            onMapChanged: map => _hubContext.Clients.Group(groupName).SendAsync("MapTerrain", map));

        await BindActorToAreaAsync(actor, initialArea, session.WorldMap.CurrentEndgameTier, ct: ct);

        var snap = await actor.ExecuteAsync(s =>
        {
            s.Player.RestoreFullResources();
            s.RefillAllFlaskCharges();
            var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
            var build = BuildEnrichedBuildSnapshot(s, characterId);
            return (pair.Map, pair.Tick, build, areaId: s.WorldMap.CurrentArea?.Id ?? "AR01");
        }, ct);

        if (loginPrep.MovedToTown || loginPrep.WasRevived || !rec.LastChannelId.Equals(joinedDef.Id, StringComparison.OrdinalIgnoreCase))
        {
            actor.MarkDirty();
            await SaveInstanceCoreAsync(actor, ct);
        }

        var summary = _channels.GetChannelSummary(joinedDef.Id)!;
        var chat = _channels.GetRecentChat(joinedDef.Id, snap.areaId);
        return new(true, new EnterWorldResponse(instanceId, snap.Map, snap.Tick, snap.build, summary, chat), 200);
    }

    public async Task<ServiceResult<SwitchChannelResponse>> SwitchChannelAsync(
        Guid userId,
        Guid instanceId,
        string targetChannelId,
        CancellationToken ct = default)
    {
        var owned = GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, null, owned.StatusCode, owned.ErrorMessage, owned.ErrorKey, owned.ErrorArgs);

        var targetDef = _channels.GetDefinition(targetChannelId);
        if (targetDef == null)
            return new(false, null, 404, $"Channel '{targetChannelId}' not found.", "err.channel.not_found", [new(targetChannelId)]);

        var actor = owned.Value;
        string prevChannelId = actor.ChannelId;
        var meta = await actor.ExecuteAsync(s => (
            Name: s.Player.Name,
            Archetype: s.ActiveBuildArchetype,
            Level: s.Progression.Level,
            AreaId: s.WorldMap.CurrentArea?.Id ?? "AR01",
            Tier: s.WorldMap.CurrentEndgameTier), ct);

        if (!_channels.TryJoinOrMoveChannel(
            targetDef.Id, actor.CharacterId, userId, meta.Name, meta.Archetype,
            meta.Level, meta.AreaId, isPrivateInstance: false, out var joinedDef, out string err))
        {
            bool isFull = err.StartsWith("CHANNEL_FULL", StringComparison.Ordinal);
            return new(false, null, isFull ? 409 : 400, err, isFull ? "err.channel.full" : "err.channel.join_failed", [new(targetDef.Code), new(targetDef.Name)]);
        }

        await actor.ExecuteAsync(s => { actor.UpdateChannelBinding(joinedDef!.Id, joinedDef.Name); return true; }, ct);
        var binding = await BindActorToAreaAsync(actor, meta.AreaId, meta.Tier, ct: ct);
        if (binding.CooldownRejected)
            return new(false, null, 429, "A new field instance is on cooldown.", "err.instance.cooldown");
        var result = await actor.ExecuteAsync(s =>
        {
            actor.MarkDirty();
            var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
            return (pair.Map, pair.Tick, build: BuildEnrichedBuildSnapshot(s, actor.CharacterId));
        }, ct);

        await MoveConnectionsChannelAsync(instanceId, prevChannelId, joinedDef!.Id, ct);

        await SaveInstanceAsync(instanceId, ct);
        OnPartyChannelChanged?.Invoke(actor.CharacterId, joinedDef!.Id);

        string groupName = GameHub.GroupName(instanceId);
        await _hubContext.Clients.Group(groupName).SendAsync("MapTerrain", result.Map, ct);
        await _hubContext.Clients.Group(groupName).SendAsync("WorldTick", result.Tick, ct);

        var summary = _channels.GetChannelSummary(joinedDef!.Id)!;
        var chat = _channels.GetRecentChat(joinedDef.Id, meta.AreaId);
        return new(true, new SwitchChannelResponse(
            true,
            $"Switched to {joinedDef.Code} ({joinedDef.Name}).",
            summary,
            result.Map,
            result.Tick,
            result.build,
            chat,
            new StatusToastDto("toast.channel.switched", [new(joinedDef.Code), new(joinedDef.Name)])), 200);
    }

    public ServiceResult<GameInstanceActor> GetOwnedActor(Guid userId, Guid instanceId)
    {
        if (!_instances.TryGetValue(instanceId, out var actor))
            return new(false, null, 404, "Active game instance not found.", "err.instance.not_found");
        if (actor.OwnerUserId != userId)
            return new(false, null, 403, "You do not own this game instance.", "err.instance.not_owner");
        return new(true, actor, 200);
    }

    public InstanceHealthSummaryDto GetHealthSummary()
    {
        var actors = _instances.Values.ToArray();
        return new InstanceHealthSummaryDto(
            actors.Length,
            actors.Sum(a => a.ConnectedClients),
            actors.Length == 0 ? 0 : actors.Average(a => a.LastTickDurationMs),
            actors.Length == 0 ? 0 : actors.Max(a => a.MaxTickDurationMs),
            actors.Sum(a => a.DroppedBroadcasts));
    }

    public bool HasInstance(Guid instanceId) => _instances.ContainsKey(instanceId);

    public int CountActiveInstancesForUser(Guid userId)
    {
        int count = 0;
        foreach (var actor in _instances.Values)
        {
            if (actor.OwnerUserId == userId) count++;
        }
        return count;
    }

    /// <summary>
    /// Captures a live admin view of every active instance. Each actor is probed with its own 2s budget;
    /// actors that are disposed, closed, or unresponsive fall back to lock-free metrics only.
    /// </summary>
    public async Task<IReadOnlyList<AdminInstanceDetailDto>> GetActiveInstanceDetailsAsync(CancellationToken ct = default)
    {
        var actors = _instances.Values.ToArray();
        var results = new List<AdminInstanceDetailDto>(actors.Length);
        foreach (var actor in actors)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await CaptureInstanceDetailAsync(actor, ct).ConfigureAwait(false));
        }
        return results.OrderByDescending(r => r.LastActivityUtc).ToArray();
    }

    private static async Task<AdminInstanceDetailDto> CaptureInstanceDetailAsync(GameInstanceActor actor, CancellationToken ct)
    {
        // Read before ExecuteAsync: the probe itself touches the actor's activity timestamp.
        DateTimeOffset lastActivity = actor.LastActivityUtc;
        (string Name, int Level, string AreaId, string AreaName, int Monsters) live = ("(unavailable)", 0, string.Empty, string.Empty, 0);
        // Never probe idle disconnected actors: ExecuteAsync refreshes activity and would block idle eviction.
        if (actor.ConnectedClients == 0 && DateTimeOffset.UtcNow - lastActivity > AdminProbeIdleSkipAfter)
            return BuildInstanceDetail(actor, ("(idle)", 0, string.Empty, string.Empty, 0), lastActivity);

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        probeCts.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            live = await actor.ExecuteAsync(s => (
                s.Player.Name,
                s.Progression.Level,
                s.WorldMap.CurrentArea?.Id ?? string.Empty,
                s.WorldMap.CurrentArea != null ? Rpg.Core.Common.Loc.Key(s.WorldMap.CurrentArea.Name) : string.Empty,
                s.ActiveMonsters.Count(m => m.Combatant.IsAlive)), probeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
        catch (System.Threading.Channels.ChannelClosedException) { }

        return BuildInstanceDetail(actor, live, lastActivity);
    }

    private static AdminInstanceDetailDto BuildInstanceDetail(
        GameInstanceActor actor,
        (string Name, int Level, string AreaId, string AreaName, int Monsters) live,
        DateTimeOffset lastActivity)
    {
        return new AdminInstanceDetailDto(
            actor.InstanceId, actor.CharacterId, live.Name, actor.OwnerUserId, actor.Archetype,
            live.Level, live.AreaId, live.AreaName, actor.ChannelId, actor.ConnectedClients, live.Monsters,
            actor.LastTickDurationMs, actor.MaxTickDurationMs, actor.DroppedBroadcasts, actor.IsDirty, lastActivity);
    }

    /// <summary>Notifies the instance's clients, saves, and evicts a single instance. Returns false when not found.</summary>
    public async Task<bool> DrainSingleInstanceAsync(Guid instanceId, string? reason = null, CancellationToken ct = default)
    {
        if (!_instances.ContainsKey(instanceId)) return false;
        string message = string.IsNullOrWhiteSpace(reason)
            ? "Your session was closed by an administrator. Progress saved."
            : reason.Trim();
        try
        {
            await _hubContext.Clients.Group(GameHub.GroupName(instanceId)).SendAsync(
                "SystemAnnouncement",
                new { title = "Session Closed", message, sentAtUtc = DateTimeOffset.UtcNow },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to notify instance {InstanceId} before draining.", instanceId);
        }

        await SaveAndEvictAsync(instanceId, ct, saveBeforeEvict: true).ConfigureAwait(false);
        return true;
    }

    /// <summary>Drains every active instance owned by <paramref name="userId"/>. Returns the drained count.</summary>
    public async Task<int> KickUserInstancesAsync(Guid userId, string? reason = null, CancellationToken ct = default)
    {
        Guid[] ids = _instances.Where(kv => kv.Value.OwnerUserId == userId).Select(kv => kv.Key).ToArray();
        int drained = 0;
        foreach (var id in ids)
        {
            if (await DrainSingleInstanceAsync(id, reason, ct).ConfigureAwait(false)) drained++;
        }
        return drained;
    }

    public async Task<bool> SaveInstanceAsync(Guid instanceId, CancellationToken ct = default)
    {
        if (!_instances.TryGetValue(instanceId, out var actor)) return false;
        await using var gate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);
        return await SaveInstanceCoreAsync(actor, ct).ConfigureAwait(false);
    }

    private async Task<bool> SaveInstanceCoreAsync(GameInstanceActor actor, CancellationToken ct)
    {
        var payload = await actor.ExecuteAsync(
            s => (Model: s.CaptureSaveModel(), Archetype: s.ActiveBuildArchetype, Version: actor.MutationVersion), ct);
        int expectedVer = actor.PersistedRowVersion;
        bool saved = await _persistence.SaveCharacterStateCoreAsync(
            actor.CharacterId, payload.Model, payload.Archetype, actor.ChannelId, ct,
            expectedRowVersion: expectedVer,
            onSavedRowVersion: nextVer => actor.PersistedRowVersion = nextVer);
        if (saved) actor.MarkSaved(payload.Version);
        return saved;
    }

    public async Task CheckpointSaveAsync(Guid instanceId, string reason, bool forceImmediate = false, CancellationToken ct = default)
    {
        if (!forceImmediate && _lastCheckpointUtc.TryGetValue(instanceId, out var last) && (DateTimeOffset.UtcNow - last) < TimeSpan.FromSeconds(1.5))
            return;

        bool saved = await SaveInstanceAsync(instanceId, ct).ConfigureAwait(false);
        if (saved) _lastCheckpointUtc[instanceId] = DateTimeOffset.UtcNow;
    }

    public async Task SaveCharacterIfActiveAsync(Guid characterId, CancellationToken ct = default)
        => await EvictCharacterIfActiveAsync(characterId, saveBeforeEvict: true, ct).ConfigureAwait(false);

    public async Task EvictCharacterIfActiveAsync(Guid characterId, bool saveBeforeEvict, CancellationToken ct = default)
    {
        if (_characterToInstance.TryGetValue(characterId, out var instanceId))
        {
            await SaveAndEvictAsync(instanceId, ct, saveBeforeEvict).ConfigureAwait(false);
        }
    }

    public async Task<int> DrainAllInstancesAsync(string? reason = null, CancellationToken ct = default)
    {
        Guid[] ids = _instances.Keys.ToArray();
        if (ids.Length == 0) return 0;

        string message = string.IsNullOrWhiteSpace(reason)
            ? "Server is entering maintenance. Progress saved."
            : reason.Trim();

        try
        {
            await _hubContext.Clients.All.SendAsync(
                "SystemAnnouncement",
                new { title = "Server Maintenance", message, sentAtUtc = DateTimeOffset.UtcNow },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to broadcast maintenance announcement before draining instances.");
        }

        await Parallel.ForEachAsync(
            ids,
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (id, token) => await SaveAndEvictAsync(id, token, saveBeforeEvict: true).ConfigureAwait(false))
            .ConfigureAwait(false);

        return ids.Length;
    }

    private async Task SaveAndEvictAsync(Guid instanceId, CancellationToken ct, bool saveBeforeEvict = true)
    {
        _lastCheckpointUtc.TryRemove(instanceId, out _);
        if (!_instances.TryGetValue(instanceId, out var peekActor)) return;
        await using var gate = await _writeCoordinator.AcquireCharacterAsync(peekActor.CharacterId, ct).ConfigureAwait(false);
        if (!_instances.TryRemove(instanceId, out var actor)) return;
        _characterToInstance.TryRemove(actor.CharacterId, out _);
        _fieldZones.DetachCharacter(actor.CharacterId);
        _characterFieldZones.TryRemove(actor.CharacterId, out _);
        _actorBindLocks.TryRemove(instanceId, out _);
        actor.ActiveFieldZoneId = null;
        _instanceConnections.TryRemove(instanceId, out _);
        _channels.LeaveChannel(actor.CharacterId);

        try
        {
            if (saveBeforeEvict && actor.IsDirty)
            {
                var payload = await actor.ExecuteAsync(
                    s => (Model: s.CaptureSaveModel(), Archetype: s.ActiveBuildArchetype, Version: actor.MutationVersion), ct);
                bool saved = await _persistence.SaveCharacterStateCoreAsync(
                    actor.CharacterId, payload.Model, payload.Archetype, actor.ChannelId, ct,
                    expectedRowVersion: actor.PersistedRowVersion,
                    onSavedRowVersion: nextVer => actor.PersistedRowVersion = nextVer);
                if (saved) actor.MarkSaved(payload.Version);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Expected during forced host shutdown.
        }
        catch (Exception ex)
        {
            try
            {
                _logger.LogWarning(ex, "Failed to save instance {InstanceId} during eviction.", instanceId);
            }
            catch (ObjectDisposedException)
            {
                // Logger provider (e.g. Windows EventLog) may already be disposed during host teardown.
            }
        }
        finally
        {
            await actor.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task RunSweepLoopAsync()
    {
        using var timer = new PeriodicTimer(SweepInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
            {
                await _fieldZones.SweepExpiredZonesAsync().ConfigureAwait(false);
                var now = DateTimeOffset.UtcNow;
                foreach (var kv in _instances.ToArray())
                {
                    var actor = kv.Value;
                    if (actor.IsDirty)
                    {
                        await SaveInstanceAsync(kv.Key, _cts.Token).ConfigureAwait(false);
                    }
                    if (actor.ConnectedClients == 0 && (now - actor.LastActivityUtc) > IdleEvictionAfter)
                    {
                        await SaveAndEvictAsync(kv.Key, _cts.Token).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }
}
