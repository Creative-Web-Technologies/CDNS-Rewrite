using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Cdns.Api.Configuration;
using Cdns.Api.Middleware;
using Cdns.Application.Security;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Cdns.Api.Controllers;

[ApiController]
[Route("api/admin/auth")]
public sealed class AuthController(
    CdnsDbContext db,
    IPasswordHasher passwordHasher,
    ICloudflareTurnstileVerifier turnstileVerifier,
    JwtSettings jwtSettings,
    LoginAttemptTracker loginAttemptTracker) : ControllerBase
{
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        if (!await turnstileVerifier.VerifyAsync(
                request.TurnstileToken,
                GetClientIpAddress(),
                ct))
        {
            return BadRequest(new { message = "Human verification failed." });
        }

        var normalizedUserName = request.UserName.Trim().ToLowerInvariant();
        var matchingUsers = await db.User
            .Include(candidate => candidate.Employee)
            .Where(candidate => candidate.UserName.ToLower() == normalizedUserName)
            .OrderBy(candidate => candidate.EmployeeId)
            .Take(2)
            .ToListAsync(ct);
        var user = matchingUsers.Count == 1 ? matchingUsers[0] : null;

        if (user?.Password is null
            || string.IsNullOrWhiteSpace(user.PasswordSalt)
            || !passwordHasher.Verify(request.Password, user.Password, user.PasswordSalt))
        {
            loginAttemptTracker.RecordFailure(GetClientIpAddress());
            return Unauthorized(new { message = "Invalid credentials" });
        }

        if (!user.IsActive || user.IsSuspended || user.Employee.IsDeleted)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "This account is inactive or locked."
            });
        }

        var roles = await (
            from mapping in db.UserGroupMappings
            join roleGroup in db.Group on mapping.GroupId equals roleGroup.GroupId
            where mapping.EmployeeId == user.EmployeeId
                && !roleGroup.IsDeleted
                && roleGroup.GroupName != null
            select roleGroup.GroupName!)
            .Distinct()
            .ToListAsync();

        if (roles.Count == 0)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "This account has no active role assigned."
            });
        }

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddMinutes(jwtSettings.ExpiryMinutes);
        var claims = new List<Claim>
        {
            new("sub", user.EmployeeId.ToString()),
            new("email", user.Employee.Email ?? user.UserName)
        };
        claims.AddRange(roles.Select(role => new Claim("role", role)));

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Secret));
        var token = new JwtSecurityToken(
            issuer: jwtSettings.Issuer,
            audience: jwtSettings.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

        return Ok(new LoginResponse(new JwtSecurityTokenHandler().WriteToken(token), expiresAt));
    }

    [Authorize]
    [HttpGet("me")]
    public IActionResult GetCurrentUser()
    {
        return Ok(new
        {
            id = User.FindFirstValue("sub"),
            email = User.FindFirstValue("email"),
            userName = User.FindFirstValue("email"),
            portal = "Admin",
            roles = User.FindAll("role").Select(claim => claim.Value).ToArray()
        });
    }

    private string GetClientIpAddress()
    {
        return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}

public sealed class LoginRequest
{
    [Required]
    [EmailAddress]
    [StringLength(200)]
    public string UserName { get; init; } = string.Empty;

    [Required]
    public string Password { get; init; } = string.Empty;

    public string TurnstileToken { get; init; } = string.Empty;
}

public sealed record LoginResponse(string Token, DateTimeOffset ExpiresAt);
