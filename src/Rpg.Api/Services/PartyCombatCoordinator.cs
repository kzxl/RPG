using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Rpg.Api.Hubs;
using Rpg.Application.Contracts;
using Rpg.Application.Party;
using Rpg.Application.Runtime;
using Rpg.Core.Common;

namespace Rpg.Api.Services;

/// <summary>
/// Coordinates Co-op Party combat, shared monsters cache, vitals updates, warps, and real-time SignalR push.
/// CRITICAL: Never awaits another actor's channel from inside an actor channel callback.
/// </summary>
public sealed class PartyCombatCoordinator
{
    private readonly PartyDirectory _parties;
    private readonly GameInstanceManager _instances;
    private readonly IHubContext<GameHub> _hubContext;
    private readonly SharedZoneRegistry _sharedZones;
    private readonly ConcurrentDictionary<Guid, (DateTimeOffset LastSentUtc, string LastSignature)> _vitalsBroadcastState = new();

    public PartyCombatCoordinator(
        PartyDirectory parties,
        GameInstanceManager instances,
        IHubContext<GameHub> hubContext,
        SharedZoneRegistry? sharedZones = null)
    {
        _parties = parties;
        _instances = instances;
        _hubContext = hubContext;
        _sharedZones = sharedZones ?? new SharedZoneRegistry();
    }

    public PartyDirectory Directory => _parties;
    public SharedZoneRegistry SharedZones => _sharedZones;

    public void PublishLeaderMonsters(Guid characterId, string areaId, IReadOnlyList<MonsterTickDto> monsters)
    {
        var party = _parties.GetPartyForCharacter(characterId);
        if (party != null && party.LeaderCharacterId == characterId)
        {
            _sharedZones.TryPublishMonsters(party.PartyId, party.ChannelId, areaId, characterId, monsters, out _);
        }
    }

    public IReadOnlyList<MonsterTickDto>? GetSharedMonstersForMember(Guid characterId, string areaId)
    {
        var party = _parties.GetPartyForCharacter(characterId);
        if (party == null || party.LeaderCharacterId == characterId) return null;

        var leader = party.Members.FirstOrDefault(m => m.CharacterId == party.LeaderCharacterId);
        if (leader == null || !leader.AreaId.Equals(areaId, StringComparison.OrdinalIgnoreCase)) return null;

        return _sharedZones.GetMonsters(party.PartyId, party.ChannelId, areaId, party.LeaderCharacterId)?.Monsters;
    }

    public void UpdateMemberVitals(Guid characterId, string areaId, float health, float maxHealth, bool isAlive, int level)
    {
        _parties.UpdateMemberVitals(characterId, areaId, health, maxHealth, isAlive, level);
        var party = _parties.GetPartyForCharacter(characterId);
        if (party == null) return;

        string sig = $"{areaId}|{isAlive}|{level}|{Math.Round(health / Math.Max(1f, maxHealth) * 20)}";
        var now = DateTimeOffset.UtcNow;
        bool stateChanged = true;
        if (_vitalsBroadcastState.TryGetValue(characterId, out var prev))
        {
            if (prev.LastSignature == sig && (now - prev.LastSentUtc) < TimeSpan.FromSeconds(1))
                return;
            stateChanged = prev.LastSignature.Split('|').Take(3).SequenceEqual(sig.Split('|').Take(3)) == false;
            if (!stateChanged && (now - prev.LastSentUtc) < TimeSpan.FromSeconds(1))
                return;
        }
        _vitalsBroadcastState[characterId] = (now, sig);
        _ = BroadcastPartyUpdatedAsync(party);
    }

    public void OnLeaderChannelChanged(Guid characterId, string channelId)
    {
        var party = _parties.GetPartyForCharacter(characterId);
        if (party != null && party.LeaderCharacterId == characterId)
        {
            _sharedZones.ClearParty(party.PartyId);
            _parties.SetPartyChannel(party.PartyId, channelId);
            var updated = _parties.GetPartyForCharacter(characterId);
            _ = BroadcastPartyUpdatedAsync(updated);
        }
    }

    public async Task BroadcastPartyUpdatedAsync(PartyDto? party, IEnumerable<Guid>? extraUserIds = null)
    {
        var targets = new HashSet<Guid>();
        if (party != null)
        {
            foreach (var m in party.Members) targets.Add(m.UserId);
        }
        if (extraUserIds != null)
        {
            foreach (var uid in extraUserIds) targets.Add(uid);
        }

        foreach (var uid in targets)
        {
            await _hubContext.Clients.Group(GameHub.UserGroupName(uid)).SendAsync("PartyUpdated", party);
        }
    }

    public Task BroadcastPartyInviteAsync(Guid targetUserId, PartyInviteDto invite)
        => _hubContext.Clients.Group(GameHub.UserGroupName(targetUserId)).SendAsync("PartyInvite", invite);

    public async Task HandlePartyCastSkillAsync(
        GameInstanceActor casterActor,
        int slotIndex,
        float? targetX,
        float? targetY,
        bool standStill = false,
        Guid? targetMonsterId = null)
    {
        var party = _parties.GetPartyForCharacter(casterActor.CharacterId);

        // Primary SharedFieldZoneActor path (solo or party in any wild/field map)
        if (casterActor.ActiveFieldZoneId is { } zoneId &&
            _instances.FieldZones.GetZoneById(zoneId) is { } zone)
        {
            System.Numerics.Vector2? aimOverride = targetX.HasValue && targetY.HasValue
                ? new System.Numerics.Vector2(targetX.Value, targetY.Value)
                : null;
            if (targetMonsterId.HasValue && zone.LatestSnapshot?.Monsters is { Count: > 0 } snapMonsters)
            {
                var explicitMon = snapMonsters.FirstOrDefault(m => m.Id == targetMonsterId.Value);
                if (explicitMon != null)
                {
                    aimOverride = new System.Numerics.Vector2(explicitMon.Position.X, explicitMon.Position.Y);
                }
            }

            var prep = await casterActor.ExecuteAsync(session =>
            {
                string areaId = session.WorldMap.CurrentArea?.Id ?? "AR01";
                if (session.IsTownArea(areaId))
                    return new Rpg.Application.Session.GameSessionController.MirroredSkillCastPrep(false, "Cannot cast in town.", null, null, null, default, 0f);
                var result = session.PrepareAndConsumeMirroredSkillCast(slotIndex, aimOverride, standStill, targetIsMonster: targetMonsterId.HasValue);
                if (result.Success) casterActor.MarkDirty();
                return result;
            });

            if (!prep.Success || prep.CasterSnapshot == null || prep.Skill == null || prep.Composed == null)
                return;

            await zone.ExecutePlayerSkillAsync(
                prep.CasterSnapshot,
                prep.Skill,
                prep.Composed,
                prep.AimPosition,
                prep.WeaponAverageDamage,
                targetMonsterId);
            return;
        }

        if (party == null || party.LeaderCharacterId == casterActor.CharacterId)
        {
            casterActor.EnqueueCommand(session =>
            {
                System.Numerics.Vector2? target = targetX.HasValue && targetY.HasValue
                    ? new System.Numerics.Vector2(targetX.Value, targetY.Value)
                    : null;
                session.CastSlotSkillOnTarget(slotIndex, targetMonsterId, target, standStill);
            });
            return;
        }

        var leaderActor = _instances.GetActorByCharacterId(party.LeaderCharacterId);
        if (leaderActor == null ||
            !leaderActor.ChannelId.Equals(casterActor.ChannelId, StringComparison.OrdinalIgnoreCase))
        {
            casterActor.EnqueueCommand(session =>
            {
                System.Numerics.Vector2? target = targetX.HasValue && targetY.HasValue
                    ? new System.Numerics.Vector2(targetX.Value, targetY.Value)
                    : null;
                session.CastSlotSkillOnTarget(slotIndex, targetMonsterId, target, standStill);
            });
            return;
        }

        // Step 1: Validate & consume skill on caster actor (never calling leader actor inside)
        var castInfo = await casterActor.ExecuteAsync(session =>
        {
            if (session.IsPrivateMapInstance) return (CanShare: false, AreaId: "", Name: "", BaseDmg: 0f, DmgType: "Physical", AimX: 0f, AimY: 0f, Radius: 2.5f);
            string areaId = session.WorldMap.CurrentArea?.Id ?? "AR01";
            if (!session.TryResolveSlotSkill(slotIndex, out var skill, out _))
                return (CanShare: false, AreaId: areaId, Name: session.Player.Name, BaseDmg: 0f, DmgType: "Physical", AimX: 0f, AimY: 0f, Radius: 2.5f);

            var composed = session.GetComposedSlotSkill(slotIndex);
            var aim = targetX.HasValue && targetY.HasValue
                ? new System.Numerics.Vector2(targetX.Value, targetY.Value)
                : session.Player.Position + new System.Numerics.Vector2(3f, 0f);

            // Execute local mana/cooldown/ping bookkeeping via CastSlotSkillAtTarget
            var localRes = session.CastSlotSkillAtTarget(slotIndex, aim, standStill);
            if (!localRes.Success)
                return (CanShare: false, AreaId: areaId, Name: session.Player.Name, BaseDmg: 0f, DmgType: "Physical", AimX: aim.X, AimY: aim.Y, Radius: 2.5f);

            float hitDamage = MathF.Max(15f, (composed?.PreviewEstimatedDps ?? 25f) * 0.65f);
            float radius = MathF.Max(2.4f, composed?.EffectiveAreaOfEffect ?? skill.AreaOfEffect);
            string dmgType = (composed?.EffectiveDamageType ?? skill.DamageType).ToString();
            casterActor.MarkDirty();
            return (CanShare: true, AreaId: areaId, Name: session.Player.Name, BaseDmg: hitDamage, DmgType: dmgType, AimX: aim.X, AimY: aim.Y, Radius: radius);
        });

        if (!castInfo.CanShare) return;

        // Check leader is in same area
        var leaderArea = await leaderActor.ExecuteAsync(s => s.WorldMap.CurrentArea?.Id ?? "AR01");
        if (!leaderArea.Equals(castInfo.AreaId, StringComparison.OrdinalIgnoreCase)) return;

        // Step 2: Apply cooperative damage onto Leader's authoritative monsters
        var hitResult = await leaderActor.ApplyCooperativeSkillDamageAsync(
            castInfo.BaseDmg,
            castInfo.DmgType,
            castInfo.AimX,
            castInfo.AimY,
            castInfo.Radius,
            casterActor.CharacterId,
            castInfo.Name);

        // Step 3: Distribute shared XP (+15% bonus + LiveEvent multiplier) & boss kill credit to nearby party members in same area
        if (hitResult.Kills.Count > 0)
        {
            foreach (var member in party.Members)
            {
                // Leader receives normal kill XP/loot/quest credit from their own HandleDefeatedMonsters tick.
                if (member.CharacterId == party.LeaderCharacterId) continue;
                if (!member.AreaId.Equals(castInfo.AreaId, StringComparison.OrdinalIgnoreCase)) continue;
                var memberActor = _instances.GetActorByCharacterId(member.CharacterId);
                if (memberActor == null) continue;
                var memberPos = await memberActor.ExecuteAsync(s => s.Player.Position);
                foreach (var kill in hitResult.Kills)
                {
                    if (kill.IsBoss || SharedZoneRegistry.IsWithinShareRadius(kill.Position, memberPos))
                    {
                        await memberActor.GrantPartyShareAsync(kill);
                    }
                }
            }
        }
    }

    public async Task<ServiceResult<SwitchChannelResponse>> WarpToLeaderAsync(
        Guid userId,
        Guid instanceId,
        CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, null, owned.StatusCode, owned.ErrorMessage, owned.ErrorKey, owned.ErrorArgs);

        var memberActor = owned.Value;
        var party = _parties.GetPartyForCharacter(memberActor.CharacterId);
        if (party == null)
            return new(false, null, 400, "You are not in a party.", "err.party.not_in_party");
        if (party.LeaderCharacterId == memberActor.CharacterId)
            return new(false, null, 400, "You are the party leader.", "err.party.already_leader");

        var leaderActor = _instances.GetActorByCharacterId(party.LeaderCharacterId);
        if (leaderActor == null)
            return new(false, null, 404, "Party leader is currently offline.", "err.party.leader_offline");

        var leaderPos = await leaderActor.ExecuteAsync(s => (
            AreaId: s.WorldMap.CurrentArea?.Id ?? "AR01",
            Tier: s.WorldMap.CurrentEndgameTier,
            ChannelId: leaderActor.ChannelId,
            LeaderZoneId: leaderActor.ActiveFieldZoneId), ct);

        if (!memberActor.ChannelId.Equals(leaderPos.ChannelId, StringComparison.OrdinalIgnoreCase))
        {
            var sw = await _instances.SwitchChannelAsync(userId, instanceId, leaderPos.ChannelId, ct);
            if (!sw.Success || sw.Value == null) return sw;
        }

        await _instances.BindActorToAreaAsync(
            memberActor,
            leaderPos.AreaId,
            leaderPos.Tier,
            preferredZoneId: leaderPos.LeaderZoneId,
            ct: ct);

        var warped = await memberActor.ExecuteAsync(s =>
        {
            memberActor.MarkDirty();
            var pair = memberActor.BuildCurrentSnapshots(s, includeExplored: true);
            var build = _instances.BuildEnrichedBuildSnapshot(s, memberActor.CharacterId);
            return (pair.Map, pair.Tick, build);
        }, ct);

        await _instances.SaveInstanceAsync(instanceId, ct);
        await _instances.PushSnapshotsAsync(memberActor, ct);

        var summary = new Rpg.Application.Channels.ChannelSummaryDto(
            leaderPos.ChannelId,
            leaderPos.ChannelId.ToUpperInvariant(),
            warped.Map.ChannelName,
            "SEA",
            "Standard",
            string.Empty,
            0, 100, "Smooth", new Dictionary<string, int>());

        return new(true, new SwitchChannelResponse(
            true,
            $"Warped to party leader in {warped.Map.AreaName}.",
            summary,
            warped.Map,
            warped.Tick,
            warped.build,
            [],
            new StatusToastDto("toast.party.warped_to_leader", [new(warped.Map.AreaName, warped.Map.AreaNameKey)])), 200);
    }
}
