using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Rpg.Api.Auth;
using Rpg.Api.Services;
using Rpg.Application.Channels;

namespace Rpg.Api.Hubs;

[Authorize]
public sealed class GameHub : Hub
{
    private const string InstanceKey = "ActiveInstanceId";
    private const string ChannelKey = "ActiveChannelId";

    private readonly GameInstanceManager _instances;
    private readonly ChannelDirectory _channels;
    private readonly PartyCombatCoordinator _partyCombat;
    private readonly ILogger<GameHub> _logger;

    public GameHub(
        GameInstanceManager instances,
        ChannelDirectory channels,
        PartyCombatCoordinator partyCombat,
        ILogger<GameHub> logger)
    {
        _instances = instances;
        _channels = channels;
        _partyCombat = partyCombat;
        _logger = logger;
    }

    public static string GroupName(Guid instanceId) => $"instance:{instanceId:N}";
    public static string ChannelGroupName(string channelId) => $"channel:{channelId.Trim().ToLowerInvariant()}";
    public static string UserGroupName(Guid userId) => $"user:{userId:N}";

    public async Task JoinInstance(Guid instanceId)
    {
        var userId = Context.User?.GetRequiredUserId()
            ?? throw new HubException("Unauthorized.");

        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            throw new HubException(owned.ErrorMessage);

        bool alreadyJoinedSame = Context.Items.TryGetValue(InstanceKey, out var prevObj) && prevObj is Guid prevId && prevId == instanceId;
        if (prevObj is Guid otherId && otherId != instanceId)
        {
            await LeaveInstance(otherId);
        }

        var actor = owned.Value;
        Context.Items[InstanceKey] = instanceId;
        _instances.RegisterConnection(instanceId, Context.ConnectionId);
        Context.Items[ChannelKey] = actor.ChannelId;
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(instanceId));
        await Groups.AddToGroupAsync(Context.ConnectionId, ChannelGroupName(actor.ChannelId));
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroupName(userId));
        if (!alreadyJoinedSame)
        {
            actor.OnClientConnected();
        }
        if (actor.ActiveFieldZoneId is { } joinZoneId && _instances.FieldZones.GetZoneById(joinZoneId) is { } joinZone)
        {
            joinZone.SetCharacterPaused(actor.CharacterId, false);
        }

        var initial = await actor.ExecuteAsync(session =>
        {
            session.SetPaused(false);
            return actor.BuildCurrentSnapshots(session, includeExplored: true);
        });
        await Clients.Caller.SendAsync("MapTerrain", initial.Map);
        await Clients.Caller.SendAsync("WorldTick", initial.Tick);
    }

    public async Task SyncChannelGroup(Guid instanceId)
    {
        var userId = Context.User?.GetRequiredUserId() ?? throw new HubException("Unauthorized.");
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        string nextChannel = owned.Value.ChannelId;
        if (Context.Items.TryGetValue(ChannelKey, out var prevChObj) && prevChObj is string prevCh &&
            !string.IsNullOrWhiteSpace(prevCh) && !prevCh.Equals(nextChannel, StringComparison.OrdinalIgnoreCase))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, ChannelGroupName(prevCh));
        }

        Context.Items[ChannelKey] = nextChannel;
        await Groups.AddToGroupAsync(Context.ConnectionId, ChannelGroupName(nextChannel));
    }

    public async Task SendChat(Guid instanceId, string message, string scope = "Channel")
    {
        var userId = Context.User?.GetRequiredUserId() ?? throw new HubException("Unauthorized.");
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        var sender = await actor.ExecuteAsync(s => (
            Name: s.Player.Name,
            Archetype: s.ActiveBuildArchetype,
            AreaId: s.WorldMap.CurrentArea?.Id ?? "AR01"));

        if (string.Equals(scope, "Party", StringComparison.OrdinalIgnoreCase))
        {
            var party = _partyCombat.Directory.GetPartyForCharacter(actor.CharacterId);
            if (party == null) return;
            string clean = (message ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return;
            if (clean.Length > 240) clean = clean[..240];
            var partyMsg = new ChannelChatMessageDto(
                Guid.NewGuid(),
                actor.ChannelId,
                "Party",
                sender.AreaId,
                actor.CharacterId,
                sender.Name,
                sender.Archetype,
                clean,
                DateTimeOffset.UtcNow);
            foreach (var member in party.Members)
            {
                await Clients.Group(UserGroupName(member.UserId)).SendAsync("ChatMessage", partyMsg);
            }
            return;
        }

        var recorded = _channels.RecordChat(
            actor.ChannelId, scope, sender.AreaId, actor.CharacterId, sender.Name, sender.Archetype, message);
        if (recorded == null) return;

        await Clients.Group(ChannelGroupName(actor.ChannelId)).SendAsync("ChatMessage", recorded);
    }

    public async Task LeaveInstance(Guid instanceId)
    {
        if (!Context.Items.TryGetValue(InstanceKey, out var activeObj) || activeObj is not Guid activeId || activeId != instanceId)
            return;

        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(instanceId));
        _instances.UnregisterConnection(instanceId, Context.ConnectionId);
        if (Context.Items.TryGetValue(ChannelKey, out var chObj) && chObj is string chId && !string.IsNullOrWhiteSpace(chId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, ChannelGroupName(chId));
        }
        if (Context.User != null && Context.User.TryGetUserId(out var userId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, UserGroupName(userId));
            var owned = _instances.GetOwnedActor(userId, instanceId);
            if (owned.Success && owned.Value != null)
            {
                if (owned.Value.ActiveFieldZoneId is { } leaveZoneId && _instances.FieldZones.GetZoneById(leaveZoneId) is { } leaveZone)
                {
                    leaveZone.SetCharacterPaused(owned.Value.CharacterId, false);
                }
                await owned.Value.ExecuteAsync(s => { s.SetPaused(false); return true; });
                owned.Value.OnClientDisconnected();
                if (owned.Value.ConnectedClients == 0)
                {
                    _channels.LeaveChannel(owned.Value.CharacterId);
                    await _instances.DetachCharacterFromFieldZoneAsync(owned.Value);
                }
                if (owned.Value.IsDirty || owned.Value.ConnectedClients == 0)
                {
                    try { await _instances.CheckpointSaveAsync(instanceId, "disconnect", forceImmediate: true); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Disconnect checkpoint failed for instance {InstanceId}.", instanceId); }
                }
            }
        }
        Context.Items.Remove(InstanceKey);
        Context.Items.Remove(ChannelKey);
    }

    public async Task MoveTo(Guid instanceId, float x, float y)
    {
        var userId = Context.User?.GetRequiredUserId() ?? throw new HubException("Unauthorized.");
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        await owned.Value.ExecuteAsync(session =>
        {
            session.MoveTargetWorld = new System.Numerics.Vector2(x, y);
            owned.Value.MarkDirty();
            return true;
        });
    }

    public async Task ForceMove(Guid instanceId, float x, float y)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        await owned.Value.ExecuteAsync(session =>
        {
            session.MoveTargetWorld = new System.Numerics.Vector2(x, y);
            owned.Value.MarkDirty();
            return true;
        });
    }

    public async Task QuickInteract(Guid instanceId, string minLootRarity = "Common", string? lootFilterMode = null)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        var parsedRarity = Enum.TryParse<Rpg.Core.Items.ItemRarity>(minLootRarity, ignoreCase: true, out var r)
            ? r
            : Rpg.Core.Items.ItemRarity.Common;

        if (actor.ActiveFieldZoneId is { } zoneId && _instances.FieldZones.GetZoneById(zoneId) is { } zone)
        {
            var (playerPos, playerVigor) = await actor.ExecuteAsync(s => (s.Player.Position, s.Vigor));
            var zRes = await zone.TryQuickInteractAsync(
                playerPos,
                Rpg.Core.Common.RuntimeConfig.GroundLootPickupRangeMeters,
                parsedRarity,
                lootFilterMode,
                Rpg.Core.Common.RuntimeConfig.WorldInteractRangeMeters,
                actor.CharacterId,
                availableVigor: playerVigor);

            if (zRes.ClaimedItem != null)
            {
                await actor.ExecuteAsync(s =>
                {
                    bool stowed = s.Inventory.TryAddItem(zRes.ClaimedItem);
                    s.RecordAudioVfx("SFX_LOOT_PICKUP");
                    var itemArg = new Rpg.Application.Contracts.StatusToastArgDto(
                        zRes.ClaimedItem.DisplayName,
                        null,
                        Rpg.Application.Contracts.GameSnapshotMapper.BuildItemNameParts(zRes.ClaimedItem, s.Catalog));
                    s.SetStatusToast(
                        stowed
                            ? $"Picked up {zRes.ClaimedItem.DisplayName}"
                            : $"Picked up {zRes.ClaimedItem.DisplayName} -> Overflow Tray",
                        new Rpg.Application.Contracts.StatusToastDto(
                            stowed ? "toast.loot.picked_up" : "toast.loot.picked_up_overflow",
                            [itemArg]));
                    actor.MarkDirty();
                    return true;
                });
                return;
            }

            if (zRes.Interacted)
            {
                if (zRes.PersonalCredit != null || !string.IsNullOrEmpty(zRes.Toast))
                {
                    await actor.ExecuteAsync(s =>
                    {
                        if (zRes.PersonalCredit != null)
                            s.ApplyInteractivePersonalCredit(zRes.PersonalCredit, zRes.Toast, zRes.ToastStructured);
                        else if (!string.IsNullOrEmpty(zRes.Toast))
                            s.SetStatusToast(zRes.Toast, zRes.ToastStructured);
                        actor.MarkDirty();
                        return true;
                    });
                }
                if (!string.IsNullOrEmpty(zRes.NavigateScreen))
                {
                    await Clients.Caller.SendAsync("NavigateScreen", zRes.NavigateScreen);
                }
                return;
            }

            var exitOutcome = await actor.ExecuteAsync(s =>
            {
                bool used = s.TryUseExitPortalAt(s.Player.Position, Rpg.Core.Common.RuntimeConfig.WorldInteractRangeMeters);
                if (used) actor.MarkDirty();
                return (Used: used, NewArea: s.WorldMap.CurrentArea?.Id ?? "AR01", Tier: s.WorldMap.CurrentEndgameTier);
            });
            if (exitOutcome.Used)
            {
                await _instances.BindActorToAreaAsync(actor, exitOutcome.NewArea, exitOutcome.Tier);
                await _instances.PushSnapshotsAsync(actor);
            }
            return;
        }

        var navScreen = await actor.ExecuteAsync(session =>
        {
            string? nav = null;
            if (!session.TryPickupNearestLoot(Rpg.Core.Common.RuntimeConfig.GroundLootPickupRangeMeters, parsedRarity, lootFilterMode) &&
                !session.TryInteractWorldObjectAt(session.Player.Position, out nav, Rpg.Core.Common.RuntimeConfig.WorldInteractRangeMeters))
            {
                session.TryUseExitPortalAt(session.Player.Position, Rpg.Core.Common.RuntimeConfig.WorldInteractRangeMeters);
            }
            actor.MarkDirty();
            return nav;
        });

        if (!string.IsNullOrEmpty(navScreen))
        {
            await Clients.Caller.SendAsync("NavigateScreen", navScreen);
        }
    }

    public async Task CastSkill(Guid instanceId, int slotIndex, float? targetX, float? targetY)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        await _partyCombat.HandlePartyCastSkillAsync(owned.Value, slotIndex, targetX, targetY);
    }

    public Task<long> Ping(long clientTimestampMs) => Task.FromResult(clientTimestampMs);

    public async Task PickupLoot(Guid instanceId, Guid itemInstanceId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        if (actor.ActiveFieldZoneId is { } zoneId && _instances.FieldZones.GetZoneById(zoneId) is { } zone)
        {
            var playerPos = await actor.ExecuteAsync(s => s.Player.Position);
            var claimed = await zone.ClaimGroundLootAsync(itemInstanceId, playerPos, actor.CharacterId);
            if (claimed != null) await actor.ExecuteAsync(session =>
            {
                bool stowed = session.Inventory.TryAddItem(claimed);
                session.RecordAudioVfx("SFX_LOOT_PICKUP");
                var itemArg = new Rpg.Application.Contracts.StatusToastArgDto(
                    claimed.DisplayName,
                    null,
                    Rpg.Application.Contracts.GameSnapshotMapper.BuildItemNameParts(claimed, session.Catalog));
                session.SetStatusToast(
                    stowed
                        ? $"Picked up {claimed.DisplayName}"
                        : $"Picked up {claimed.DisplayName} -> Overflow Tray",
                    new Rpg.Application.Contracts.StatusToastDto(
                        stowed ? "toast.loot.picked_up" : "toast.loot.picked_up_overflow",
                        [itemArg]));
                actor.MarkDirty();
                return true;
            });
            return;
        }
        await owned.Value.ExecuteAsync(session =>
        {
            session.TryPickupGroundLootById(itemInstanceId);
            owned.Value.MarkDirty();
            return true;
        });
    }

    public async Task InteractObject(Guid instanceId, string interactiveId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var zone = owned.Value.ActiveFieldZoneId is { } zoneId ? _instances.FieldZones.GetZoneById(zoneId) : null;
        if (zone != null)
        {
            var (playerPos, playerVigor) = await owned.Value.ExecuteAsync(s => (s.Player.Position, s.Vigor));
            var res = await zone.InteractByIdAsync(interactiveId, playerPos, availableVigor: playerVigor);
            await owned.Value.ExecuteAsync(s =>
            {
                if (res.Success && res.PersonalCredit != null)
                    s.ApplyInteractivePersonalCredit(res.PersonalCredit, res.Toast, res.ToastStructured);
                else
                    s.SetStatusToast(res.Toast, res.ToastStructured);
                owned.Value.MarkDirty();
                return true;
            });
            if (!string.IsNullOrEmpty(res.NavigateScreen))
            {
                await Clients.Caller.SendAsync("NavigateScreen", res.NavigateScreen);
            }
            return;
        }
        var navScreen = await owned.Value.ExecuteAsync(session =>
        {
            session.TryInteractById(interactiveId, out var nav);
            owned.Value.MarkDirty();
            return nav;
        });

        if (!string.IsNullOrEmpty(navScreen))
        {
            await Clients.Caller.SendAsync("NavigateScreen", navScreen);
        }
    }

    public async Task UseExitPortal(Guid instanceId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        var outcome = await actor.ExecuteAsync(session =>
        {
            var exit = session.GetExitPortalWorldPosition();
            if (!exit.HasValue) return (Used: false, NewArea: string.Empty, Tier: 1);
            float distSq = System.Numerics.Vector2.DistanceSquared(session.Player.Position, exit.Value);
            if (distSq > 4.2f * 4.2f)
            {
                session.MoveTargetWorld = exit.Value;
                return (Used: false, NewArea: string.Empty, Tier: 1);
            }
            bool used = session.TryUseExitPortalAt(exit.Value, 3.0f);
            if (used) actor.MarkDirty();
            return (Used: used, NewArea: session.WorldMap.CurrentArea?.Id ?? "AR01", Tier: session.WorldMap.CurrentEndgameTier);
        });

        if (outcome.Used)
        {
            await _instances.BindActorToAreaAsync(actor, outcome.NewArea, outcome.Tier);
            await _instances.PushSnapshotsAsync(actor);
        }
    }

    public async Task ReturnToHub(Guid instanceId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        var outcome = await actor.ExecuteAsync(session =>
        {
            bool ok = session.TryReturnToHub();
            if (!ok) return (Ok: false, TownArea: string.Empty, Tier: 1);
            actor.MarkDirty();
            return (Ok: true, TownArea: session.WorldMap.CurrentArea?.Id ?? "AR04", Tier: session.WorldMap.CurrentEndgameTier);
        });
        if (outcome.Ok)
        {
            await _instances.BindActorToAreaAsync(actor, outcome.TownArea, outcome.Tier);
            await _instances.PushSnapshotsAsync(actor);
        }
    }

    public async Task ReturnFromHubPortal(Guid instanceId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        var outcome = await actor.ExecuteAsync(session =>
        {
            Guid? returnZoneId = session.TownReturnFieldZoneId;
            var destPos = session.TownReturnPosition;
            bool ok = session.TryReturnFromHubPortal();
            if (!ok) return (Ok: false, DestArea: string.Empty, Tier: 1, ReturnZoneId: (Guid?)null, DestPos: (System.Numerics.Vector2?)null);
            actor.MarkDirty();
            return (Ok: true, DestArea: session.WorldMap.CurrentArea?.Id ?? "AR01", Tier: session.WorldMap.CurrentEndgameTier, ReturnZoneId: returnZoneId, DestPos: destPos);
        });
        if (outcome.Ok)
        {
            var binding = await _instances.BindActorToAreaAsync(actor, outcome.DestArea, outcome.Tier, preferredZoneId: outcome.ReturnZoneId);
            if (binding.RejoinedExisting && outcome.DestPos.HasValue)
            {
                await actor.ExecuteAsync(s =>
                {
                    s.Player.Position = s.ResolveMapMovement(s.Player.Position, outcome.DestPos.Value);
                    s.WorldMap.CurrentMapInstance?.RevealAround(s.Player.Position);
                    return true;
                });
            }
            await _instances.PushSnapshotsAsync(actor);
        }
    }

    public async Task<bool> SetPaused(Guid instanceId, bool paused)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return false;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return false;

        var actor = owned.Value;
        var zone = actor.ActiveFieldZoneId is { } zoneId ? _instances.FieldZones.GetZoneById(zoneId) : null;
        if (zone != null)
        {
            if (paused)
            {
                if (!zone.CanPauseSolo(actor.CharacterId))
                {
                    await actor.ExecuteAsync(s => { s.SetPaused(false); return true; });
                    return false;
                }
                bool zonePaused = zone.SetCharacterPaused(actor.CharacterId, true);
                await actor.ExecuteAsync(s => { s.SetPaused(zonePaused); return true; });
                return zonePaused;
            }
            zone.SetCharacterPaused(actor.CharacterId, false);
            await actor.ExecuteAsync(s => { s.SetPaused(false); return true; });
            return false;
        }

        await actor.ExecuteAsync(s => { s.SetPaused(paused); return true; });
        return paused;
    }

    public Task StopAction(Guid instanceId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return Task.CompletedTask;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return Task.CompletedTask;

        owned.Value.EnqueueCommand(session => session.MoveTargetWorld = null);
        return Task.CompletedTask;
    }

    public async Task CastSkillOnTarget(Guid instanceId, int slotIndex, Guid? targetMonsterId, float? targetX, float? targetY, bool standStill = false)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        await _partyCombat.HandlePartyCastSkillAsync(owned.Value, slotIndex, targetX, targetY, standStill, targetMonsterId);
    }

    public async Task CastSkillWithOptions(Guid instanceId, int slotIndex, float? targetX, float? targetY, bool standStill)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        await _partyCombat.HandlePartyCastSkillAsync(owned.Value, slotIndex, targetX, targetY, standStill);
    }

    public Task UseFlask(Guid instanceId, string flaskName)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return Task.CompletedTask;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return Task.CompletedTask;

        owned.Value.EnqueueCommand(session => session.TryUseUtilityFlask(flaskName));
        return Task.CompletedTask;
    }

    public async Task Respawn(Guid instanceId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        var local = await actor.ExecuteAsync(session =>
        {
            session.RespawnAtCheckpoint();
            actor.MarkDirty();
            return (Pos: session.Player.Position, Checkpoint: session.WorldMap.ActiveCheckpoint);
        });

        if (actor.ActiveFieldZoneId is { } zoneId && _instances.FieldZones.GetZoneById(zoneId) is { } zone)
        {
            zone.UpdateOccupantState(actor.CharacterId, local.Pos, isAlive: true, isImmuneToDamage: true);
            await zone.PushMonstersFromCheckpointAsync(local.Checkpoint, fullReset: zone.OccupantCount <= 1);
        }
    }

    public async Task RespawnInTown(Guid instanceId)
    {
        if (Context.User == null || !Context.User.TryGetUserId(out var userId)) return;
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null) return;

        var actor = owned.Value;
        var outcome = await actor.ExecuteAsync(session =>
        {
            var r = session.RespawnInTown();
            if (r.Success) actor.MarkDirty();
            return (r.Success, r.AreaId, Tier: session.WorldMap.CurrentEndgameTier);
        });
        if (!outcome.Success) return;

        await _instances.BindActorToAreaAsync(actor, outcome.AreaId, outcome.Tier);
        await actor.ExecuteAsync(session =>
        {
            session.Player.RestoreFullResources();
            session.RefillAllFlaskCharges();
            return true;
        });
        await _instances.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true);
        await _instances.PushSnapshotsAsync(actor);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User != null && Context.User.TryGetUserId(out var userId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, UserGroupName(userId));
            if (Context.Items.TryGetValue(InstanceKey, out var obj) && obj is Guid instanceId)
            {
                var owned = _instances.GetOwnedActor(userId, instanceId);
                if (owned.Success && owned.Value != null)
                {
                    if (owned.Value.ActiveFieldZoneId is { } discZoneId && _instances.FieldZones.GetZoneById(discZoneId) is { } discZone)
                    {
                        discZone.SetCharacterPaused(owned.Value.CharacterId, false);
                    }
                    await owned.Value.ExecuteAsync(s => { s.SetPaused(false); return true; });
                    _instances.UnregisterConnection(instanceId, Context.ConnectionId);
                    owned.Value.OnClientDisconnected();
                    if (owned.Value.ConnectedClients == 0)
                    {
                        _channels.LeaveChannel(owned.Value.CharacterId);
                        await _instances.DetachCharacterFromFieldZoneAsync(owned.Value);
                    }
                    if (owned.Value.IsDirty || owned.Value.ConnectedClients == 0)
                    {
                        try { await _instances.CheckpointSaveAsync(instanceId, "disconnect", forceImmediate: true); }
                        catch (Exception ex) { _logger.LogWarning(ex, "OnDisconnected checkpoint failed for instance {InstanceId}.", instanceId); }
                    }
                }
            }
        }
        await base.OnDisconnectedAsync(exception);
    }
}
