using System.Security.Claims;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Api.Authorization;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class UserAuthorizeAttribute : TypeFilterAttribute
{
    public UserAuthorizeAttribute() : base(typeof(UserAuthorizeFilter))
    {
    }
}

public sealed class UserAuthorizeFilter(CdnsDbContext db) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var principal = context.HttpContext.User;
        if (principal.Identity?.IsAuthenticated != true
            || !long.TryParse(
                principal.FindFirstValue("sub")
                    ?? principal.FindFirstValue(ClaimTypes.NameIdentifier),
                out var employeeId))
        {
            context.Result = new UnauthorizedObjectResult(new
            {
                success = false,
                message = "Authentication is required."
            });
            return;
        }

        var isActive = await db.User
            .AsNoTracking()
            .AnyAsync(user => user.EmployeeId == employeeId
                && user.IsActive
                && !user.IsSuspended
                && !user.Employee.IsDeleted,
                context.HttpContext.RequestAborted);

        if (!isActive)
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                message = "The account is inactive or suspended."
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }
    }
}
