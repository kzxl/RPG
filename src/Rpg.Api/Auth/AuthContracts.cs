using System.Security.Claims;

namespace Rpg.Api.Auth;

public sealed record RegisterRequest(string Username, string Email, string Password);
public sealed record LoginRequest(string UsernameOrEmail, string Password);
public sealed record RefreshRequest(string RefreshToken);
public sealed record LogoutRequest(string RefreshToken);

public sealed record UserProfileDto(Guid Id, string Username, string Email, string Role, DateTimeOffset CreatedAtUtc);

public sealed record AuthResponse(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    UserProfileDto User);

public sealed record AuthOperationResult(
    bool Success,
    AuthResponse? Response,
    int StatusCode,
    string ErrorMessage = "",
    string? ErrorKey = null,
    IReadOnlyList<Rpg.Application.Contracts.StatusToastArgDto>? ErrorArgs = null);

public static class ClaimsPrincipalExtensions
{
    public static Guid GetRequiredUserId(this ClaimsPrincipal user)
    {
        string? raw = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id)
            ? id
            : throw new UnauthorizedAccessException("Missing or invalid user ID claim.");
    }

    public static bool TryGetUserId(this ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }
}
