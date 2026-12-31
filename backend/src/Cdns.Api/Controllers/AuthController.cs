using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Cdns.Api.Middleware;
using Cdns.Application.Security;
using Cdns.Api.Authentication;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Cdns.Api.Controllers;

[ApiController]
[Route("api/admin/auth")]
public sealed class AuthController(
    CdnsDbContext db,
    IPasswordHasher passwordHasher,
    ICloudflareTurnstileVerifier turnstileVerifier,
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
        var sessionId = Guid.NewGuid();
        var fingerprint = AdminCookieClaims.PasswordFingerprint(user.Password ?? string.Empty);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.EmployeeId.ToString()),
            new("sub", user.EmployeeId.ToString()),
            new(ClaimTypes.Name, user.Employee.Email ?? user.UserName),
            new("email", user.Employee.Email ?? user.UserName),
            new("portal", "Admin"),
            new("session_id", sessionId.ToString()),
            new("login_at", now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("pwd_fingerprint", fingerprint)
        };

        await HttpContext.SignInAsync(
            "Admin",
            new ClaimsPrincipal(new ClaimsIdentity(claims, "Admin")),
            new AuthenticationProperties
            {
                AllowRefresh = true,
                IsPersistent = false,
                IssuedUtc = now,
                ExpiresUtc = now.AddMinutes(60)
            });

        return Ok(new LoginResponse("Admin"));
    }

    [HttpPost("logout")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Logout([FromServices] AdminSessionBlockList blockList)
    {
        var sessionId = User.FindFirstValue("session_id");
        var loginAtValue = User.FindFirstValue("login_at");
        if (!string.IsNullOrWhiteSpace(sessionId)
            && long.TryParse(loginAtValue, out var loginAtUnix))
        {
            var absoluteExpiry = DateTimeOffset.FromUnixTimeSeconds(loginAtUnix).AddHours(8);
            if (absoluteExpiry > DateTimeOffset.UtcNow)
                blockList.Block(sessionId, absoluteExpiry);
        }

        await HttpContext.SignOutAsync("Admin");
        return Ok();
    }

    [Authorize(Policy = "AdminOnly")]
    [HttpGet("me")]
    public async Task<IActionResult> GetCurrentUser(CancellationToken ct)
    {
        var employeeIdValue = User.FindFirstValue("sub")
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!long.TryParse(employeeIdValue, out var employeeId))
            return Unauthorized();

        var roles = await (
            from mapping in db.UserGroupMappings
            join roleGroup in db.Group on mapping.GroupId equals roleGroup.GroupId
            where mapping.EmployeeId == employeeId
                && !roleGroup.IsDeleted
                && roleGroup.GroupName != null
            select roleGroup.GroupName!)
            .Distinct()
            .ToListAsync(ct);

        return Ok(new
        {
            id = employeeIdValue,
            email = User.FindFirstValue("email"),
            userName = User.FindFirstValue("email"),
            portal = "Admin",
            roles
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

public sealed record LoginResponse(string Portal);
