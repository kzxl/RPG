using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Rpg.Api.Auth;
using Rpg.Api.Services;
using Rpg.Api.Services.Economy;

namespace Rpg.Api.Endpoints;

public sealed record TownTradeRequest(string TownAreaId, string MaterialId, int Quantity, bool IsBuy);
public sealed record CraftWorldRecipeRequest(string RecipeId);
public sealed record UseElixirRequest(string ElixirId);
public sealed record PostCommissionRequest(string TownAreaId, string MaterialId, int Quantity, long RewardDust);
public sealed record CreateStackableMarketListingRequest(string MaterialId, int Quantity, string CurrencyId, int PriceAmount);

public static class WorldEconomyEndpoints
{
    public static void MapWorldEconomyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/world-economy/town-trade/{townAreaId}", (
            string townAreaId,
            CommissionAndTradeService svc) =>
            Results.Ok(svc.GetTownTradeBoard(townAreaId)))
            .WithTags("WorldEconomy")
            .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/world-economy/town-trade", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] TownTradeRequest req,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
        {
            var res = await svc.ExecuteTownTradeAsync(user.GetRequiredUserId(), instanceId, req.TownAreaId, req.MaterialId, req.Quantity, req.IsBuy, ct);
            return res.Success ? Results.Ok(res) : ApiProblemHelper.Problem("Town trade failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("WorldEconomy")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/world-economy/craft-recipe", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] CraftWorldRecipeRequest req,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
        {
            var res = await svc.CraftWorldRecipeAsync(user.GetRequiredUserId(), instanceId, req.RecipeId, ct);
            return res.Success ? Results.Ok(res) : ApiProblemHelper.Problem("Recipe craft failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("WorldEconomy")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/world-economy/use-elixir", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] UseElixirRequest req,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
        {
            var res = await svc.UseElixirAsync(user.GetRequiredUserId(), instanceId, req.ElixirId, ct);
            return res.Success ? Results.Ok(res) : ApiProblemHelper.Problem("Elixir activation failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("WorldEconomy")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapGet("/api/v1/commissions", async (
            [FromQuery] string? townAreaId,
            [FromQuery] string? status,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
            Results.Ok(await svc.ListCommissionsAsync(townAreaId, status ?? "Open", ct)))
            .WithTags("Commissions")
            .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/commissions/post", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] PostCommissionRequest req,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
        {
            var res = await svc.PostCommissionAsync(user.GetRequiredUserId(), instanceId, req.TownAreaId, req.MaterialId, req.Quantity, req.RewardDust, ct);
            return res.Success ? Results.Created("/api/v1/commissions", res) : ApiProblemHelper.Problem("Commission post failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Commissions")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/commissions/{commissionId:guid}/fulfill", async (
            Guid instanceId,
            Guid commissionId,
            ClaimsPrincipal user,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
        {
            var res = await svc.FulfillCommissionAsync(user.GetRequiredUserId(), instanceId, commissionId, ct);
            return res.Success ? Results.Ok(res) : ApiProblemHelper.Problem("Commission fulfill failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Commissions")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/commissions/{commissionId:guid}/cancel", async (
            Guid instanceId,
            Guid commissionId,
            ClaimsPrincipal user,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
        {
            var res = await svc.CancelCommissionAsync(user.GetRequiredUserId(), instanceId, commissionId, ct);
            return res.Success ? Results.Ok(res) : ApiProblemHelper.Problem("Commission cancel failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Commissions")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/commissions/claim-deliveries", async (
            Guid instanceId,
            ClaimsPrincipal user,
            CommissionAndTradeService svc,
            CancellationToken ct) =>
        {
            var res = await svc.ClaimCommissionDeliveriesAsync(user.GetRequiredUserId(), instanceId, ct);
            return res.Success ? Results.Ok(res) : ApiProblemHelper.Problem("Claim deliveries failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Commissions")
        .RequireAuthorization()
        .RequireRateLimiting("api");

        app.MapPost("/api/v1/instances/{instanceId:guid}/market/list-stackable", async (
            Guid instanceId,
            ClaimsPrincipal user,
            [FromBody] CreateStackableMarketListingRequest req,
            SocialEconomyService svc,
            CancellationToken ct) =>
        {
            var res = await svc.ListStackableOnMarketAsync(user.GetRequiredUserId(), instanceId, req.MaterialId, req.Quantity, req.CurrencyId, req.PriceAmount, ct);
            return res.Success ? Results.Created("/api/v1/market", res) : ApiProblemHelper.Problem("Stackable listing failed", res.Message, res.StatusCode, res.MessageStructured);
        })
        .WithTags("Market")
        .RequireAuthorization()
        .RequireRateLimiting("api");
    }
}
