using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Rpg.Api.Auth;
using Rpg.Api.Services;
using Rpg.Application.Party;

namespace Rpg.Api.Endpoints;

public sealed record PartyInstanceRequest(Guid InstanceId);
public sealed record PartyInviteRequest(Guid InstanceId, Guid TargetCharacterId);
public sealed record PartyRespondRequest(Guid InstanceId, Guid InviteId, bool Accept);
public sealed record PartyKickRequest(Guid InstanceId, Guid TargetCharacterId);
public sealed record PartyLootModeRequest(Guid InstanceId, PartyLootMode LootMode);

public static class PartyEndpoints
{
    public static RouteGroupBuilder MapPartyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/party")
            .WithTags("Party")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        group.MapGet("/me", (
            [FromQuery] Guid? instanceId,
            ClaimsPrincipal user,
            GameInstanceManager instances,
            PartyCombatCoordinator coordinator) =>
        {
            var userId = user.GetRequiredUserId();
            Guid charId = Guid.Empty;
            if (instanceId.HasValue)
            {
                var owned = instances.GetOwnedActor(userId, instanceId.Value);
                if (!owned.Success || owned.Value == null)
                    return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);
                charId = owned.Value.CharacterId;
            }
            else
            {
                var active = instances.FindFirstActorForUser(userId);
                if (active != null) charId = active.CharacterId;
            }

            if (charId == Guid.Empty)
                return Results.Ok(new PartyStateDto(null, []));

            return Results.Ok(coordinator.Directory.GetStateForCharacter(charId));
        })
        .Produces<PartyStateDto>(200);

        group.MapPost("/create", async (
            ClaimsPrincipal user,
            [FromBody] PartyInstanceRequest req,
            GameInstanceManager instances,
            PartyCombatCoordinator coordinator,
            CancellationToken ct) =>
        {
            var owned = instances.GetOwnedActor(user.GetRequiredUserId(), req.InstanceId);
            if (!owned.Success || owned.Value == null)
                return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);

            var member = await BuildMemberDtoAsync(owned.Value, isLeader: true, ct);
            var res = coordinator.Directory.CreateParty(member, owned.Value.ChannelId);
            if (!res.Success || res.Value == null)
                return Results.Problem(title: "Party error", detail: res.ErrorMessage, statusCode: res.StatusCode);

            if (owned.Value.ActiveFieldZoneId is { } soloZoneId)
                instances.FieldZones.TransferOwnerToParty(soloZoneId, res.Value.PartyId);

            await coordinator.BroadcastPartyUpdatedAsync(res.Value);
            return Results.Ok(res.Value);
        });

        group.MapPost("/invite", async (
            ClaimsPrincipal user,
            [FromBody] PartyInviteRequest req,
            GameInstanceManager instances,
            PartyCombatCoordinator coordinator,
            CancellationToken ct) =>
        {
            var owned = instances.GetOwnedActor(user.GetRequiredUserId(), req.InstanceId);
            if (!owned.Success || owned.Value == null)
                return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);

            var targetActor = instances.GetActorByCharacterId(req.TargetCharacterId);
            if (targetActor == null)
                return Results.Problem(title: "Player offline", detail: "Target character is not currently online.", statusCode: 404);

            var senderDto = await BuildMemberDtoAsync(owned.Value, isLeader: false, ct);
            var res = coordinator.Directory.InvitePlayer(senderDto, req.TargetCharacterId, owned.Value.ChannelId);
            if (!res.Success || res.Value == null)
                return Results.Problem(title: "Invite rejected", detail: res.ErrorMessage, statusCode: res.StatusCode);

            var party = coordinator.Directory.GetPartyById(res.Value.PartyId);
            await coordinator.BroadcastPartyUpdatedAsync(party);
            await coordinator.BroadcastPartyInviteAsync(targetActor.OwnerUserId, res.Value);
            return Results.Ok(res.Value);
        });

        group.MapPost("/respond", async (
            ClaimsPrincipal user,
            [FromBody] PartyRespondRequest req,
            GameInstanceManager instances,
            PartyCombatCoordinator coordinator,
            CancellationToken ct) =>
        {
            var owned = instances.GetOwnedActor(user.GetRequiredUserId(), req.InstanceId);
            if (!owned.Success || owned.Value == null)
                return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);

            if (!req.Accept)
            {
                var dec = coordinator.Directory.DeclineInvite(req.InviteId, owned.Value.CharacterId);
                return dec.Success
                    ? Results.Ok(new { accepted = false })
                    : Results.Problem(title: "Decline failed", detail: dec.ErrorMessage, statusCode: dec.StatusCode);
            }

            var accepterDto = await BuildMemberDtoAsync(owned.Value, isLeader: false, ct);
            var acc = coordinator.Directory.AcceptInvite(req.InviteId, accepterDto);
            if (!acc.Success || acc.Value == null)
                return Results.Problem(title: "Accept failed", detail: acc.ErrorMessage, statusCode: acc.StatusCode);

            await coordinator.BroadcastPartyUpdatedAsync(acc.Value);
            return Results.Ok(acc.Value);
        });

        group.MapPost("/leave", async (
            ClaimsPrincipal user,
            [FromBody] PartyInstanceRequest req,
            GameInstanceManager instances,
            PartyCombatCoordinator coordinator) =>
        {
            var owned = instances.GetOwnedActor(user.GetRequiredUserId(), req.InstanceId);
            if (!owned.Success || owned.Value == null)
                return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);

            var leavingParty = coordinator.Directory.GetPartyForCharacter(owned.Value.CharacterId);
            bool wasInPartyZone = owned.Value.ActiveFieldZoneId is { } leavingZoneId &&
                instances.FieldZones.GetZoneById(leavingZoneId)?.PartyId != null;
            var res = coordinator.Directory.LeaveParty(owned.Value.CharacterId);
            if (!res.Result.Success)
                return Results.Problem(title: "Leave failed", detail: res.Result.ErrorMessage, statusCode: res.Result.StatusCode);

            if (res.Result.Value == null && leavingParty != null)
                coordinator.SharedZones.ClearParty(leavingParty.PartyId);

            if (wasInPartyZone)
            {
                var town = await owned.Value.ExecuteAsync(s =>
                {
                    string candidate = s.ResolveTownForArea(s.WorldMap.CurrentArea?.Id);
                    if (!s.UnlockedWaypointIds.Contains(candidate)) candidate = "AR04";
                    return (AreaId: candidate, Tier: s.WorldMap.CurrentEndgameTier);
                });
                await instances.BindActorToAreaAsync(owned.Value, town.AreaId, town.Tier);
                await instances.PushSnapshotsAsync(owned.Value);
            }

            await coordinator.BroadcastPartyUpdatedAsync(res.Result.Value, res.AffectedUserIds);
            return Results.Ok(new { left = true, party = res.Result.Value });
        });

        group.MapPost("/kick", async (
            ClaimsPrincipal user,
            [FromBody] PartyKickRequest req,
            GameInstanceManager instances,
            PartyCombatCoordinator coordinator) =>
        {
            var owned = instances.GetOwnedActor(user.GetRequiredUserId(), req.InstanceId);
            if (!owned.Success || owned.Value == null)
                return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);

            var targetActor = instances.GetActorByCharacterId(req.TargetCharacterId);
            bool wasInPartyZone = targetActor?.ActiveFieldZoneId is { } kickedZoneId &&
                instances.FieldZones.GetZoneById(kickedZoneId)?.PartyId != null;
            var res = coordinator.Directory.KickMember(owned.Value.CharacterId, req.TargetCharacterId);
            if (!res.Success || res.Value == null)
                return Results.Problem(title: "Kick failed", detail: res.ErrorMessage, statusCode: res.StatusCode);

            if (wasInPartyZone && targetActor != null)
            {
                var town = await targetActor.ExecuteAsync(s =>
                {
                    string candidate = s.ResolveTownForArea(s.WorldMap.CurrentArea?.Id);
                    if (!s.UnlockedWaypointIds.Contains(candidate)) candidate = "AR04";
                    return (AreaId: candidate, Tier: s.WorldMap.CurrentEndgameTier);
                });
                await instances.BindActorToAreaAsync(targetActor, town.AreaId, town.Tier);
                await instances.PushSnapshotsAsync(targetActor);
            }

            var extra = targetActor != null ? new[] { targetActor.OwnerUserId } : Array.Empty<Guid>();
            await coordinator.BroadcastPartyUpdatedAsync(res.Value, extra);
            return Results.Ok(res.Value);
        });

        group.MapPut("/{partyId:guid}/loot-mode", async (
            Guid partyId,
            ClaimsPrincipal user,
            [FromBody] PartyLootModeRequest req,
            GameInstanceManager instances,
            PartyCombatCoordinator coordinator) =>
        {
            var owned = instances.GetOwnedActor(user.GetRequiredUserId(), req.InstanceId);
            if (!owned.Success || owned.Value == null)
                return Results.Problem(title: "Instance error", detail: owned.ErrorMessage, statusCode: owned.StatusCode);

            var res = coordinator.Directory.SetLootMode(partyId, owned.Value.CharacterId, req.LootMode);
            if (!res.Success || res.Value == null)
                return Results.Problem(title: "Loot mode update failed", detail: res.ErrorMessage, statusCode: res.StatusCode);

            await coordinator.BroadcastPartyUpdatedAsync(res.Value);
            return Results.Ok(res.Value);
        });

        group.MapPost("/warp-to-leader", async (
            ClaimsPrincipal user,
            [FromBody] PartyInstanceRequest req,
            PartyCombatCoordinator coordinator,
            CancellationToken ct) =>
        {
            var res = await coordinator.WarpToLeaderAsync(user.GetRequiredUserId(), req.InstanceId, ct);
            return res.Success
                ? Results.Ok(res.Value)
                : Results.Problem(title: "Warp failed", detail: res.ErrorMessage, statusCode: res.StatusCode);
        });

        return group;
    }

    private static Task<PartyMemberDto> BuildMemberDtoAsync(
        Rpg.Application.Runtime.GameInstanceActor actor,
        bool isLeader,
        CancellationToken ct)
        => actor.ExecuteAsync(s => new PartyMemberDto(
            actor.CharacterId,
            actor.OwnerUserId,
            s.Player.Name,
            s.ActiveBuildArchetype,
            s.Progression.Level,
            s.WorldMap.CurrentArea?.Id ?? "AR01",
            s.Player.Health,
            s.Player.MaxHealth,
            s.Player.IsAlive,
            isLeader), ct);
}
