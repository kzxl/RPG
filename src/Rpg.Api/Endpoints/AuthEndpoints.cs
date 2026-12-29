using Microsoft.AspNetCore.Mvc;
using Rpg.Api.Auth;

namespace Rpg.Api.Endpoints;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth")
            .WithTags("Auth")
            .RequireRateLimiting("auth");

        group.MapPost("/register", async (
            [FromBody] RegisterRequest req,
            AuthService auth,
            CancellationToken ct) =>
        {
            var res = await auth.RegisterAsync(req, ct);
            return res.Success
                ? Results.Created($"/api/v1/auth/me", res.Response)
                : ApiProblemHelper.Problem("Registration failed", res.ErrorMessage, res.StatusCode, res.ErrorKey, res.ErrorArgs);
        })
        .Produces<AuthResponse>(201)
        .ProducesProblem(400)
        .ProducesProblem(409);

        group.MapPost("/login", async (
            [FromBody] LoginRequest req,
            AuthService auth,
            CancellationToken ct) =>
        {
            var res = await auth.LoginAsync(req, ct);
            return res.Success
                ? Results.Ok(res.Response)
                : ApiProblemHelper.Problem("Authentication failed", res.ErrorMessage, res.StatusCode, res.ErrorKey, res.ErrorArgs);
        })
        .Produces<AuthResponse>(200)
        .ProducesProblem(400)
        .ProducesProblem(401);

        group.MapPost("/refresh", async (
            [FromBody] RefreshRequest req,
            AuthService auth,
            CancellationToken ct) =>
        {
            var res = await auth.RefreshAsync(req.RefreshToken, ct);
            return res.Success
                ? Results.Ok(res.Response)
                : ApiProblemHelper.Problem("Token refresh failed", res.ErrorMessage, res.StatusCode, res.ErrorKey, res.ErrorArgs);
        })
        .Produces<AuthResponse>(200)
        .ProducesProblem(400)
        .ProducesProblem(401);

        group.MapPost("/logout", async (
            [FromBody] LogoutRequest req,
            AuthService auth,
            CancellationToken ct) =>
        {
            await auth.RevokeAsync(req.RefreshToken, ct);
            return Results.NoContent();
        })
        .Produces(204);

        group.MapGet("/me", async (
            System.Security.Claims.ClaimsPrincipal user,
            AuthService auth,
            CancellationToken ct) =>
        {
            if (!user.TryGetUserId(out var userId))
                return Results.Unauthorized();
            var profile = await auth.GetProfileAsync(userId, ct);
            return profile != null ? Results.Ok(profile) : Results.NotFound();
        })
        .RequireAuthorization()
        .Produces<UserProfileDto>(200)
        .Produces(401);

        return group;
    }
}
