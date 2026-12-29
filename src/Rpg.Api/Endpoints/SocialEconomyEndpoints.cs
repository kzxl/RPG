using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Rpg.Api.Auth;
using Rpg.Api.Services;

namespace Rpg.Api.Endpoints;

public sealed record StashDepositRequest(Guid ItemInstanceId);
public sealed record StashWithdrawRequest(Guid StashItemId);
public sealed record CreateMarketListingRequest(Guid ItemInstanceId, string OrbType, int PriceAmount);
public sealed record BuyMarketListingRequest(Guid ListingId);
public sealed record CancelMarketListingRequest(Guid ListingId);

public static class SocialEconomyEndpoints
{
    public static void MapSocialEconomyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/leaderboard", async (
            [FromQuery] string? sort,
            [FromQuery] int? limit,
            SocialEconomyService svc,
            CancellationToken ct) =>
            Results.Ok(await svc.GetLeaderboardAsync(sort ?? "level", limit ?? 25, ct)))
            .WithTags("Social")
            .RequireRateLimiting("api");

        app.MapGet("/api/v1/stash", async (
            ClaimsPrincipal user,
            SocialEconomyService svc,
            CancellationToken ct) =>
            Results.Ok(await svc.ListStashAsync(user.GetRequiredUserId(), ct)))
            .WithTags("Stash")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/stash/deposit", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] StashDepositRequest req,
            SocialEconomyService svc,
            CancellationToken ct) =>
        {
            var res = await svc.DepositToStashAsync(user.GetRequiredUserId(), instanceId, req.ItemInstanceId, ct);
            return res.Success
                ? Results.Ok(res)
                : ApiProblemHelper.Problem("Stash deposit failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Stash")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/stash/withdraw", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] StashWithdrawRequest req,
            SocialEconomyService svc,
            CancellationToken ct) =>
        {
            var res = await svc.WithdrawFromStashAsync(user.GetRequiredUserId(), instanceId, req.StashItemId, ct);
            return res.Success
                ? Results.Ok(res)
                : ApiProblemHelper.Problem("Stash withdraw failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Stash")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapGet("/api/v1/market", async (
            [FromQuery] string? rarity,
            [FromQuery] string? slot,
            [FromQuery] string? q,
            [FromQuery] string? status,
            SocialEconomyService svc,
            CancellationToken ct) =>
            Results.Ok(await svc.BrowseMarketAsync(rarity, slot, q, status ?? "Active", ct)))
            .WithTags("Market")
            .RequireRateLimiting("api");

        app.MapGet("/api/v1/market/payouts", async (
            ClaimsPrincipal user,
            SocialEconomyService svc,
            CancellationToken ct) =>
            Results.Ok(await svc.ListPendingPayoutsAsync(user.GetRequiredUserId(), ct)))
            .WithTags("Market")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/market/list", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] CreateMarketListingRequest req,
            SocialEconomyService svc,
            CancellationToken ct) =>
        {
            var res = await svc.ListOnMarketAsync(user.GetRequiredUserId(), instanceId, req.ItemInstanceId, req.OrbType, req.PriceAmount, ct);
            return res.Success
                ? Results.Created("/api/v1/market", res)
                : ApiProblemHelper.Problem("Listing failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Market")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/market/buy", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] BuyMarketListingRequest req,
            SocialEconomyService svc,
            CancellationToken ct) =>
        {
            var res = await svc.BuyMarketListingAsync(user.GetRequiredUserId(), instanceId, req.ListingId, ct);
            return res.Success
                ? Results.Ok(res)
                : ApiProblemHelper.Problem("Purchase failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Market")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/market/cancel", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] CancelMarketListingRequest req,
            SocialEconomyService svc,
            CancellationToken ct) =>
        {
            var res = await svc.CancelMarketListingAsync(user.GetRequiredUserId(), instanceId, req.ListingId, ct);
            return res.Success
                ? Results.Ok(res)
                : ApiProblemHelper.Problem("Cancel failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Market")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/market/claim-payouts", async (
            Guid instanceId,
            ClaimsPrincipal user,
            SocialEconomyService svc,
            CancellationToken ct) =>
        {
            var res = await svc.ClaimPayoutsAsync(user.GetRequiredUserId(), instanceId, ct);
            return res.Success
                ? Results.Ok(res)
                : ApiProblemHelper.Problem("Claim failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Market")
        .RequireAuthorization()
        .RequireRateLimiting("api");
    }
}
