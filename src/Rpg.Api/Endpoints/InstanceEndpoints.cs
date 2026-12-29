using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Rpg.Api.Auth;
using Rpg.Api.Services;
using Rpg.Application.Channels;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Core.Items;

namespace Rpg.Api.Endpoints;

public sealed record EnterInstanceRequest(Guid CharacterId, string? ChannelId = null);
public sealed record SwitchChannelRequest(string ChannelId);
public sealed record EquipItemRequest(Guid ItemInstanceId);
public sealed record UnequipSlotRequest(string Slot);
public sealed record CraftOrbRequest(Guid ItemInstanceId, string OrbType);
public sealed record AttachComponentRequest(Guid ItemInstanceId, string ComponentId);
public sealed record SalvageItemRequest(Guid ItemInstanceId);
public sealed record CrucibleExperimentRequest(IReadOnlyList<string> InputMaterials);
public sealed record CrucibleCraftRequest(string BlueprintId);
public sealed record SpireEnterRequest(bool AdvanceNext = false, ulong? RunSeed = null);
public sealed record CrucibleActionResponse(bool Success, string Message, string Outcome, string? BlueprintId, string? ProducedId, int MatchedMaterials, InventoryAndBuildSnapshot Build, StatusToastDto? MessageStructured = null);
public sealed record TownPortalRequest(bool ReturnToPrevious = false);
public sealed record AllocateAttributeRequest(string Attribute, int Points = 1);
public sealed record AllocateNodeRequest(string NodeId);
public sealed record AssignSkillSlotRequest(int SlotIndex, string SkillId, IReadOnlyList<string> SupportIds);
public sealed record WaypointRequest(string AreaId, int Tier = 1);
public sealed record TurnInQuestRequest(string? NpcId = null);
public sealed record NewMapInstanceRequest(string? AreaId = null, int? Tier = null);

public sealed record ActionBuildResponse(bool Success, string Message, InventoryAndBuildSnapshot Build, StatusToastDto? MessageStructured = null);
public sealed record TalkNpcResponse(bool Success, string Message, InventoryAndBuildSnapshot Build, IReadOnlyList<Rpg.Core.World.NpcDialogueLine> Lines, StatusToastDto? MessageStructured = null);
public sealed record ActionWorldResponse(bool Success, string Message, MapTerrainSnapshot MapTerrain, WorldTickSnapshot WorldTick, InventoryAndBuildSnapshot Build, StatusToastDto? MessageStructured = null);

public static class InstanceEndpoints
{
    public static RouteGroupBuilder MapInstanceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/instances")
            .WithTags("Instances")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        group.MapPost("/enter", async (
            ClaimsPrincipal user,
            [FromBody] EnterInstanceRequest req,
            GameInstanceManager manager,
            CancellationToken ct) =>
        {
            var res = await manager.EnterWorldAsync(user.GetRequiredUserId(), req.CharacterId, req.ChannelId, ct);
            return res.Success
                ? Results.Ok(res.Value)
                : ApiProblemHelper.Problem("Cannot enter world", res.ErrorMessage, res.StatusCode, res.ErrorKey, res.ErrorArgs);
        })
        .Produces<EnterWorldResponse>(200);

        group.MapPost("/{instanceId:guid}/channel/switch", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] SwitchChannelRequest req,
            GameInstanceManager manager,
            CancellationToken ct) =>
        {
            var res = await manager.SwitchChannelAsync(user.GetRequiredUserId(), instanceId, req.ChannelId, ct);
            return res.Success
                ? Results.Ok(res.Value)
                : ApiProblemHelper.Problem("Channel switch failed", res.ErrorMessage, res.StatusCode, res.ErrorKey, res.ErrorArgs);
        })
        .Produces<SwitchChannelResponse>(200)
        .ProducesProblem(404)
        .ProducesProblem(409);

        group.MapGet("/{instanceId:guid}/chat", async (
            Guid instanceId,
            ClaimsPrincipal user,
            GameInstanceManager manager,
            ChannelDirectory channels,
            CancellationToken ct) =>
        {
            var owned = manager.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            string areaId = await actor.ExecuteAsync(s => s.WorldMap.CurrentArea?.Id ?? "AR01", ct);
            return Results.Ok(channels.GetRecentChat(actor.ChannelId, areaId));
        })
        .Produces<IReadOnlyList<ChannelChatMessageDto>>(200);

        group.MapGet("/{instanceId:guid}/state", async (
            Guid instanceId,
            ClaimsPrincipal user,
            GameInstanceManager manager,
            ChannelDirectory channels,
            CancellationToken ct) =>
        {
            var owned = manager.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var snap = await actor.ExecuteAsync(s =>
            {
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                var build = manager.BuildEnrichedBuildSnapshot(s, actor.CharacterId);
                return (pair.Map, pair.Tick, build, areaId: s.WorldMap.CurrentArea?.Id ?? "AR01");
            }, ct);
            var ch = channels.GetChannelSummary(actor.ChannelId)
                ?? channels.GetChannelSummary(channels.GetDefaultChannelId())!;
            var chat = channels.GetRecentChat(actor.ChannelId, snap.areaId);
            return Results.Ok(new EnterWorldResponse(actor.InstanceId, snap.Map, snap.Tick, snap.build, ch, chat));
        });

        group.MapPost("/{instanceId:guid}/save", async (
            Guid instanceId,
            ClaimsPrincipal user,
            GameInstanceManager manager,
            CancellationToken ct) =>
        {
            var owned = manager.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            bool ok = await manager.SaveInstanceAsync(instanceId, ct);
            return ok ? Results.Ok(new { saved = true }) : ApiProblemHelper.Problem("Save failed", "Could not save character progress.", 500, "err.instance.save_failed");
        });

        group.MapPost("/{instanceId:guid}/inventory/equip", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] EquipItemRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.EquipFromInventory(req.ItemInstanceId);
                return (r.Success, r.Reason);
            }, ct));

        group.MapPost("/{instanceId:guid}/inventory/unequip", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] UnequipSlotRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                if (!Enum.TryParse<ItemSlot>(req.Slot, ignoreCase: true, out var slot))
                {
                    s.SetStatusToast($"Invalid slot '{req.Slot}'.", new StatusToastDto("err.item.invalid_slot", [new(req.Slot)]));
                    return (false, s.LastStatusToast);
                }
                bool ok = s.UnequipToInventory(slot);
                return (ok, s.LastStatusToast);
            }, ct));

        group.MapPost("/{instanceId:guid}/inventory/auto-equip", (
            Guid instanceId, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                s.AutoEquipBest();
                return (true, s.LastStatusToast);
            }, ct));

        group.MapPost("/{instanceId:guid}/inventory/craft-orb", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] CraftOrbRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                if (!CurrencyAliasResolver.TryResolveLegacyOrb(req.OrbType, out var orb))
                {
                    s.SetStatusToast($"Invalid currency '{req.OrbType}'.", new StatusToastDto("err.economy.invalid_currency", [new(req.OrbType)]));
                    return (false, s.LastStatusToast);
                }
                var r = s.CraftItemWithOrb(req.ItemInstanceId, orb);
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/inventory/attach-component", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] AttachComponentRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.AttachComponentToItem(req.ItemInstanceId, req.ComponentId);
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/inventory/salvage", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] SalvageItemRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.SalvageInventoryItem(req.ItemInstanceId);
                return r != null ? (true, r.Summary) : (false, s.LastStatusToast);
            }, ct));

        group.MapPost("/{instanceId:guid}/crafting/crucible/experiment", async (
            Guid instanceId, ClaimsPrincipal user, [FromBody] CrucibleExperimentRequest req, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            if (req.InputMaterials == null || req.InputMaterials.Count == 0 || req.InputMaterials.Count > 4)
                return ApiProblemHelper.Problem("Invalid experiment", "Provide 1 to 4 material IDs.", 400, "err.crucible.invalid_material_count");

            var actor = owned.Value;
            var response = await actor.ExecuteAsync(s =>
            {
                var r = s.ExperimentInCrucible(req.InputMaterials);
                bool ok = !string.IsNullOrEmpty(r.ProducedMaterialOrComponentId) || r.Outcome == CrucibleOutcomeKind.PartialClue;
                if (ok) actor.MarkDirty();
                return new CrucibleActionResponse(ok, s.LastStatusToast, r.Outcome.ToString(), r.BlueprintId, r.ProducedMaterialOrComponentId, r.MatchedMaterials, GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), s.LastStatusToastStructured);
            }, ct);

            if (response.Success)
            {
                await m.CheckpointSaveAsync(instanceId, "build_action", forceImmediate: true, ct);
                return Results.Ok(response);
            }
            return ApiProblemHelper.Problem("Experiment rejected", response.Message, 400, response.MessageStructured);
        })
        .Produces<CrucibleActionResponse>(200);

        group.MapPost("/{instanceId:guid}/crafting/crucible/craft", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] CrucibleCraftRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.CraftKnownBlueprint(req.BlueprintId);
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/spire/enter", async (
            Guid instanceId, ClaimsPrincipal user, [FromBody] SpireEnterRequest req, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            await m.DetachCharacterFromFieldZoneAsync(actor, ct);
            var response = await actor.ExecuteAsync(s =>
            {
                s.EnterEndlessSpireFloor(req.AdvanceNext, req.RunSeed);
                actor.MarkDirty();
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                return new ActionWorldResponse(true, s.LastStatusToast, pair.Map, pair.Tick, m.BuildEnrichedBuildSnapshot(s, actor.CharacterId), s.LastStatusToastStructured);
            }, ct);
            await m.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            await m.PushSnapshotsAsync(actor, ct);
            return Results.Ok(response);
        });

        group.MapPost("/{instanceId:guid}/spire/abandon", async (
            Guid instanceId, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var outcome = await actor.ExecuteAsync(s =>
            {
                s.AbandonSpireAndReturnToHub();
                actor.MarkDirty();
                return (Msg: s.LastStatusToast, Structured: s.LastStatusToastStructured, AreaId: s.WorldMap.CurrentArea?.Id ?? "AR04", Tier: s.WorldMap.CurrentEndgameTier);
            }, ct);

            await m.BindActorToAreaAsync(actor, outcome.AreaId, outcome.Tier, ct: ct);
            var response = await actor.ExecuteAsync(s =>
            {
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                return new ActionWorldResponse(true, outcome.Msg, pair.Map, pair.Tick, m.BuildEnrichedBuildSnapshot(s, actor.CharacterId), outcome.Structured);
            }, ct);
            await m.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            await m.PushSnapshotsAsync(actor, ct);
            return Results.Ok(response);
        });

        group.MapPost("/{instanceId:guid}/progression/allocate-attribute", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] AllocateAttributeRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                bool ok = s.AllocateAttribute(req.Attribute, Math.Max(1, req.Points));
                return (ok, s.LastStatusToast);
            }, ct));

        group.MapPost("/{instanceId:guid}/progression/allocate-passive", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] AllocateNodeRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.AllocatePassive(req.NodeId);
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/progression/refund-passive", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] AllocateNodeRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.RefundPassive(req.NodeId);
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/progression/undo-passive", (
            Guid instanceId, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.UndoLastPassive();
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/progression/allocate-fishbone", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] AllocateNodeRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.AllocateFishboneNode(req.NodeId);
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/progression/refund-fishbone", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] AllocateNodeRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                var r = s.RefundFishboneNode(req.NodeId);
                return (r.Success, r.Message);
            }, ct));

        group.MapPost("/{instanceId:guid}/skills/slot", (
            Guid instanceId, ClaimsPrincipal user, [FromBody] AssignSkillSlotRequest req, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s =>
            {
                bool ok = s.AssignSkillBarSlot(req.SlotIndex, req.SkillId, req.SupportIds);
                return (ok, s.LastStatusToast);
            }, ct));

        group.MapGet("/{instanceId:guid}/world/field-instances", (
            Guid instanceId, ClaimsPrincipal user, GameInstanceManager m) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            return Results.Ok(m.GetActiveFieldInstances(owned.Value.CharacterId));
        })
        .Produces<IReadOnlyList<ActiveFieldInstanceDto>>(200);

        group.MapPost("/{instanceId:guid}/world/waypoint", async (
            Guid instanceId, ClaimsPrincipal user, [FromBody] WaypointRequest req, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var check = await actor.ExecuteAsync(s =>
            {
                bool ok = s.TravelToWaypoint(req.AreaId, req.Tier);
                if (ok) actor.MarkDirty();
                return (Ok: ok, Msg: s.LastStatusToast, Structured: s.LastStatusToastStructured);
            }, ct);
            if (!check.Ok)
                return ApiProblemHelper.Problem("World action rejected", check.Msg, 400, check.Structured);

            var binding = await m.BindActorToAreaAsync(actor, req.AreaId, req.Tier, ct: ct);
            if (binding.CooldownRejected)
                return ApiProblemHelper.Problem("New instance cooldown", "Please wait before opening a new field instance.", 429, "err.instance.cooldown");

            var response = await actor.ExecuteAsync(s =>
            {
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                return new ActionWorldResponse(true, check.Msg, pair.Map, pair.Tick, m.BuildEnrichedBuildSnapshot(s, actor.CharacterId), check.Structured);
            }, ct);
            await m.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            await m.PushSnapshotsAsync(actor, ct);
            return Results.Ok(response);
        });

        group.MapPost("/{instanceId:guid}/world/new-instance", async (
            Guid instanceId, ClaimsPrincipal user, [FromBody] NewMapInstanceRequest req, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var check = await actor.ExecuteAsync(s =>
            {
                string targetArea = string.IsNullOrWhiteSpace(req.AreaId) ? (s.WorldMap.CurrentArea?.Id ?? "AR01") : req.AreaId;
                int targetTier = req.Tier ?? s.WorldMap.CurrentEndgameTier;
                if (!s.Catalog.Maps.ContainsKey(targetArea) && !s.UnlockedWaypointIds.Contains(targetArea))
                    return (Ok: false, Msg: $"Unknown area '{targetArea}'.", ErrKey: (string?)"err.world.unknown_area", AreaId: targetArea, Tier: targetTier);
                if (s.IsTownArea(targetArea))
                    return (Ok: false, Msg: "Cannot force a private instance of a Town sanctuary.", ErrKey: (string?)"err.world.town_no_private", AreaId: targetArea, Tier: targetTier);
                return (Ok: true, Msg: string.Empty, ErrKey: (string?)null, AreaId: targetArea, Tier: targetTier);
            }, ct);
            if (!check.Ok)
                return ApiProblemHelper.Problem("World action rejected", check.Msg, 400, check.ErrKey, check.ErrKey == "err.world.unknown_area" ? [new(check.AreaId)] : null);

            var binding = await m.BindActorToAreaAsync(actor, check.AreaId, check.Tier, forceNew: true, ct: ct);
            if (binding.CooldownRejected)
                return ApiProblemHelper.Problem("New instance cooldown", "Please wait 3 seconds before opening another new field instance.", 429, "err.instance.cooldown_3s");

            var response = await actor.ExecuteAsync(s =>
            {
                actor.MarkDirty();
                string areaKey = s.Catalog.Maps.TryGetValue(check.AreaId, out var areaDef)
                    ? areaDef.Name
                    : $"loc.map.{check.AreaId.ToLowerInvariant()}.name";
                string areaName = Rpg.Core.Common.Loc.Key(areaKey);
                string seedHex = $"{s.WorldMap.CurrentAreaSeed:X8}";
                s.SetStatusToast(
                    $"Opened new instance of {check.AreaId} (Seed 0x{seedHex})",
                    new StatusToastDto("toast.map.new_instance", [new(areaName, areaKey), new(seedHex)]));
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                return new ActionWorldResponse(true, s.LastStatusToast, pair.Map, pair.Tick, m.BuildEnrichedBuildSnapshot(s, actor.CharacterId), s.LastStatusToastStructured);
            }, ct);
            await m.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            await m.PushSnapshotsAsync(actor, ct);
            return Results.Ok(response);
        });

        group.MapPost("/{instanceId:guid}/world/respawn", async (
            Guid instanceId, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var local = await actor.ExecuteAsync(s =>
            {
                s.RespawnAtCheckpoint();
                actor.MarkDirty();
                return (Msg: s.LastStatusToast, Structured: s.LastStatusToastStructured, Pos: s.Player.Position, Checkpoint: s.WorldMap.ActiveCheckpoint);
            }, ct);

            if (actor.ActiveFieldZoneId is { } zoneId && m.FieldZones.GetZoneById(zoneId) is { } zone)
            {
                zone.UpdateOccupantState(actor.CharacterId, local.Pos, isAlive: true, isImmuneToDamage: true);
                await zone.PushMonstersFromCheckpointAsync(local.Checkpoint, fullReset: zone.OccupantCount <= 1, ct: ct);
            }

            var response = await actor.ExecuteAsync(s =>
            {
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                return new ActionWorldResponse(true, local.Msg, pair.Map, pair.Tick, m.BuildEnrichedBuildSnapshot(s, actor.CharacterId), local.Structured);
            }, ct);
            await m.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            return Results.Ok(response);
        });

        group.MapPost("/{instanceId:guid}/world/respawn-town", async (
            Guid instanceId, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var outcome = await actor.ExecuteAsync(s =>
            {
                var r = s.RespawnInTown();
                if (r.Success) actor.MarkDirty();
                return (r.Success, r.AreaId, r.Message, Structured: s.LastStatusToastStructured, Tier: s.WorldMap.CurrentEndgameTier);
            }, ct);
            if (!outcome.Success)
                return ApiProblemHelper.Problem("World action rejected", outcome.Message, 400, outcome.Structured);

            await m.BindActorToAreaAsync(actor, outcome.AreaId, outcome.Tier, ct: ct);

            var response = await actor.ExecuteAsync(s =>
            {
                s.Player.RestoreFullResources();
                s.RefillAllFlaskCharges();
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                return new ActionWorldResponse(true, outcome.Message, pair.Map, pair.Tick, m.BuildEnrichedBuildSnapshot(s, actor.CharacterId), outcome.Structured);
            }, ct);
            await m.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            await m.PushSnapshotsAsync(actor, ct);
            return Results.Ok(response);
        });

        group.MapPost("/{instanceId:guid}/world/town-portal", async (
            Guid instanceId, ClaimsPrincipal user, [FromBody] TownPortalRequest req, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var outcome = await actor.ExecuteAsync(s =>
            {
                Guid? returnZoneId = req.ReturnToPrevious ? s.TownReturnFieldZoneId : null;
                var destPos = req.ReturnToPrevious ? s.TownReturnPosition : null;
                bool ok = req.ReturnToPrevious ? s.TryReturnFromHubPortal() : s.TryReturnToHub();
                if (ok) actor.MarkDirty();
                return (Ok: ok, Msg: s.LastStatusToast, Structured: s.LastStatusToastStructured, AreaId: s.WorldMap.CurrentArea?.Id ?? "AR04", Tier: s.WorldMap.CurrentEndgameTier, ReturnZoneId: returnZoneId, DestPos: destPos);
            }, ct);
            if (!outcome.Ok)
                return ApiProblemHelper.Problem("World action rejected", outcome.Msg, 400, outcome.Structured);

            var binding = await m.BindActorToAreaAsync(actor, outcome.AreaId, outcome.Tier, preferredZoneId: outcome.ReturnZoneId, ct: ct);
            if (req.ReturnToPrevious && binding.RejoinedExisting && outcome.DestPos.HasValue)
            {
                await actor.ExecuteAsync(s =>
                {
                    s.Player.Position = s.ResolveMapMovement(s.Player.Position, outcome.DestPos.Value);
                    s.WorldMap.CurrentMapInstance?.RevealAround(s.Player.Position);
                    return true;
                }, ct);
            }

            var response = await actor.ExecuteAsync(s =>
            {
                var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
                return new ActionWorldResponse(true, outcome.Msg, pair.Map, pair.Tick, m.BuildEnrichedBuildSnapshot(s, actor.CharacterId), outcome.Structured);
            }, ct);
            await m.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            await m.PushSnapshotsAsync(actor, ct);
            return Results.Ok(response);
        });

        group.MapPost("/{instanceId:guid}/npcs/{npcId}/talk", async (
            Guid instanceId, string npcId, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
        {
            var owned = m.GetOwnedActor(user.GetRequiredUserId(), instanceId);
            if (!owned.Success || owned.Value == null)
                return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

            var actor = owned.Value;
            var result = await actor.ExecuteAsync(s =>
            {
                var r = s.TalkToNpc(npcId);
                if (r.Success) actor.MarkDirty();
                string npcSlug = npcId.Trim().ToLowerInvariant();
                var enrichedLines = r.Lines
                    .Select(l => l.TextKey != null ? l : l with { TextKey = $"loc.npc.{npcSlug}.line.{l.Id.ToLowerInvariant()}" })
                    .ToList();
                return new TalkNpcResponse(r.Success, r.Message, GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), enrichedLines, s.LastStatusToastStructured);
            }, ct);

            if (result.Success)
            {
                await m.CheckpointSaveAsync(instanceId, "build_action", forceImmediate: true, ct);
                return Results.Ok(result);
            }
            return ApiProblemHelper.Problem("Action rejected", result.Message, 400, result.MessageStructured ?? new StatusToastDto("err.npc.not_found"));
        });

        group.MapPost("/{instanceId:guid}/quests/{questId}/accept", (
            Guid instanceId, string questId, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
            RunBuildAction(instanceId, user, m, s => s.AcceptQuest(questId), ct));

        group.MapPost("/{instanceId:guid}/quests/{questId}/turn-in", async (
            Guid instanceId, string questId, HttpContext http, ClaimsPrincipal user, GameInstanceManager m, CancellationToken ct) =>
        {
            string? reqNpcId = http.Request.Query.TryGetValue("npcId", out var qNpc) ? qNpc.ToString() : null;
            if (string.IsNullOrWhiteSpace(reqNpcId) && http.Request.ContentLength > 0 &&
                (http.Request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                var body = await http.Request.ReadFromJsonAsync<TurnInQuestRequest>(cancellationToken: ct);
                reqNpcId = body?.NpcId;
            }
            return await RunBuildAction(instanceId, user, m, s =>
            {
                string? effectiveNpcId = !string.IsNullOrWhiteSpace(reqNpcId) ? reqNpcId.Trim() : s.LastTalkedNpcId;
                return s.TurnInQuest(questId, effectiveNpcId);
            }, ct);
        });

        return group;
    }

    private static async Task<IResult> RunBuildAction(
        Guid instanceId,
        ClaimsPrincipal user,
        GameInstanceManager manager,
        Func<GameSessionController, (bool Ok, string Msg)> action,
        CancellationToken ct)
    {
        var owned = manager.GetOwnedActor(user.GetRequiredUserId(), instanceId);
        if (!owned.Success || owned.Value == null)
            return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);

        var actor = owned.Value;
        var result = await actor.ExecuteAsync(s =>
        {
            var (ok, msg) = action(s);
            if (ok) actor.MarkDirty();
            return new ActionBuildResponse(ok, msg, manager.BuildEnrichedBuildSnapshot(s, actor.CharacterId), s.LastStatusToastStructured);
        }, ct);

        if (result.Success)
        {
            await manager.CheckpointSaveAsync(instanceId, "build_action", forceImmediate: true, ct);
            return Results.Ok(result);
        }
        return ApiProblemHelper.Problem("Action rejected", result.Message, 400, result.MessageStructured);
    }

    private static async Task<IResult> RunWorldAction(
        Guid instanceId,
        ClaimsPrincipal user,
        GameInstanceManager manager,
        Func<GameSessionController, (bool Ok, string Msg)> action,
        CancellationToken ct)
    {
        var owned = manager.GetOwnedActor(user.GetRequiredUserId(), instanceId);
        if (!owned.Success || owned.Value == null)
            return ApiProblemHelper.Problem("Instance error", owned.ErrorMessage, owned.StatusCode, owned.ErrorKey, owned.ErrorArgs);

        var actor = owned.Value;
        var result = await actor.ExecuteAsync(s =>
        {
            var (ok, msg) = action(s);
            if (ok) actor.MarkDirty();
            var pair = actor.BuildCurrentSnapshots(s, includeExplored: true);
            return new ActionWorldResponse(
                ok,
                msg,
                pair.Map,
                pair.Tick,
                manager.BuildEnrichedBuildSnapshot(s, actor.CharacterId),
                s.LastStatusToastStructured);
        }, ct);

        if (result.Success)
        {
            await manager.CheckpointSaveAsync(instanceId, "world_action", forceImmediate: true, ct);
            return Results.Ok(result);
        }
        return ApiProblemHelper.Problem("World action rejected", result.Message, 400, result.MessageStructured);
    }
}
