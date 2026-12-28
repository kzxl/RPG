using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Rpg.Api.Data;

namespace Rpg.Api.Auth;

public sealed partial class AuthService
{
    private readonly RpgDbContext _db;
    private readonly JwtOptions _jwt;
    private readonly PasswordHasher<UserEntity> _passwordHasher = new();

    public AuthService(RpgDbContext db, IOptions<JwtOptions> jwtOptions)
    {
        _db = db;
        _jwt = jwtOptions.Value;
    }

    public async Task<AuthOperationResult> RegisterAsync(RegisterRequest req, CancellationToken ct)
    {
        string username = (req.Username ?? string.Empty).Trim();
        string email = (req.Email ?? string.Empty).Trim();
        string password = req.Password ?? string.Empty;

        if (!UsernameRegex().IsMatch(username))
            return new AuthOperationResult(false, null, 400, "Username must be 3-24 characters using letters, digits, or underscore.", "err.auth.invalid_username");
        if (!IsValidEmail(email))
            return new AuthOperationResult(false, null, 400, "Please provide a valid email address.", "err.auth.invalid_email");
        if (password.Length < 8 || password.Length > 128)
            return new AuthOperationResult(false, null, 400, "Password must be between 8 and 128 characters.", "err.auth.invalid_password");

        string normUser = username.ToUpperInvariant();
        string normEmail = email.ToUpperInvariant();

        bool exists = await _db.Users.AnyAsync(
            u => u.NormalizedUsername == normUser || u.NormalizedEmail == normEmail, ct);
        if (exists)
            return new AuthOperationResult(false, null, 409, "Username or email is already registered.", "err.auth.already_registered");

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Username = username,
            NormalizedUsername = normUser,
            Email = email,
            NormalizedEmail = normEmail,
            Role = "Player",
            CreatedAtUtc = DateTime.UtcNow
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, password);

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);

        var response = await IssueTokensAsync(user, ct);
        return new AuthOperationResult(true, response, 201);
    }

    public async Task<AuthOperationResult> LoginAsync(LoginRequest req, CancellationToken ct)
    {
        string key = (req.UsernameOrEmail ?? string.Empty).Trim().ToUpperInvariant();
        string password = req.Password ?? string.Empty;
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(password))
            return new AuthOperationResult(false, null, 400, "Username/email and password are required.", "err.auth.credentials_required");

        var user = await _db.Users.FirstOrDefaultAsync(
            u => u.NormalizedUsername == key || u.NormalizedEmail == key, ct);
        if (user == null)
            return new AuthOperationResult(false, null, 401, "Invalid credentials.", "err.auth.invalid_credentials");

        var verify = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verify == PasswordVerificationResult.Failed)
            return new AuthOperationResult(false, null, 401, "Invalid credentials.", "err.auth.invalid_credentials");

        if (verify == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = _passwordHasher.HashPassword(user, password);
            await _db.SaveChangesAsync(ct);
        }

        var response = await IssueTokensAsync(user, ct);
        return new AuthOperationResult(true, response, 200);
    }

    public async Task<AuthOperationResult> RefreshAsync(string rawRefreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawRefreshToken))
            return new AuthOperationResult(false, null, 400, "Refresh token is required.", "err.auth.refresh_required");

        string hash = HashToken(rawRefreshToken.Trim());
        var now = DateTime.UtcNow;

        var tokenRow = await _db.RefreshTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (tokenRow == null || tokenRow.RevokedAtUtc != null || tokenRow.ExpiresAtUtc <= now)
            return new AuthOperationResult(false, null, 401, "Refresh token is invalid or expired.", "err.auth.refresh_invalid");

        int revoked = await _db.RefreshTokens
            .Where(t => t.Id == tokenRow.Id && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, (DateTime?)now), ct);
        if (revoked != 1)
            return new AuthOperationResult(false, null, 401, "Refresh token is invalid or expired.", "err.auth.refresh_invalid");

        var response = await IssueTokensAsync(tokenRow.User, ct);
        return new AuthOperationResult(true, response, 200);
    }

    public async Task RevokeAsync(string rawRefreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawRefreshToken)) return;
        string hash = HashToken(rawRefreshToken.Trim());
        var tokenRow = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (tokenRow != null && tokenRow.RevokedAtUtc == null)
        {
            tokenRow.RevokedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<UserProfileDto?> GetProfileAsync(Guid userId, CancellationToken ct)
    {
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct);
        return u == null ? null : new UserProfileDto(u.Id, u.Username, u.Email, u.Role, UtcTime.ToOffset(u.CreatedAtUtc));
    }

    private async Task<AuthResponse> IssueTokensAsync(UserEntity user, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var accessExpires = now.AddMinutes(Math.Max(5, _jwt.AccessTokenMinutes));
        var refreshExpires = now.AddDays(Math.Max(1, _jwt.RefreshTokenDays));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Role, user.Role)
        };

        var jwtToken = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            notBefore: now,
            expires: accessExpires,
            signingCredentials: creds);

        string accessToken = new JwtSecurityTokenHandler().WriteToken(jwtToken);
        string rawRefresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        _db.RefreshTokens.Add(new RefreshTokenEntity
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashToken(rawRefresh),
            ExpiresAtUtc = refreshExpires,
            CreatedAtUtc = now
        });
        await _db.SaveChangesAsync(ct);

        var profile = new UserProfileDto(user.Id, user.Username, user.Email, user.Role, UtcTime.ToOffset(user.CreatedAtUtc));
        return new AuthResponse(accessToken, rawRefresh, UtcTime.ToOffset(accessExpires), profile);
    }

    private static string HashToken(string raw)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes);
    }

    private static bool IsValidEmail(string email)
    {
        try
        {
            var addr = new MailAddress(email);
            return addr.Address.Equals(email, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_]{3,24}$")]
    private static partial Regex UsernameRegex();
}
