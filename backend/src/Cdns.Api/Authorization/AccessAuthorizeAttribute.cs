using System.Security.Claims;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Api.Authorization;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AccessAuthorizeAttribute : TypeFilterAttribute
{
    public AccessAuthorizeAttribute(string permission) : base(typeof(AccessAuthorizeFilter))
    {
        Arguments = [permission];
    }
}

public sealed class AccessAuthorizeFilter(CdnsDbContext db, string permission) : IAsyncAuthorizationFilter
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
            return;
        }

        context.ActionDescriptor.RouteValues.TryGetValue("controller", out var controllerName);
        context.ActionDescriptor.RouteValues.TryGetValue("action", out var actionName);
        var endpointFunctionIds = await (
            from function in db.MenuItemFunction.AsNoTracking()
            join item in db.MenuItems.AsNoTracking()
                on function.MenuItemId equals (int?)item.MenuItemId
            join menu in db.Menus.AsNoTracking()
                on item.MenuId equals (int?)menu.MenuId
            join module in db.Module.AsNoTracking()
                on menu.ModuleId equals (int?)module.ModuleId
            where !function.IsDeleted
                && !item.IsDeleted
                && !menu.IsDeleted
                && !module.IsDeleted
                && module.ModuleName != null
                && module.ModuleName.ToLower() == "admin portal"
                && function.Controller == controllerName
                && function.Action == actionName
            select function.MenuItemFunctionId)
            .ToListAsync(context.HttpContext.RequestAborted);

        var assignedFunctions =
            from mapping in db.UserGroupMappings.AsNoTracking()
            join roleGroup in db.Group.AsNoTracking()
                on mapping.GroupId equals roleGroup.GroupId
            from access in db.AccessControl.AsNoTracking()
            join function in db.MenuItemFunction.AsNoTracking()
                on access.MenuItemFunctionId equals (int?)function.MenuItemFunctionId
            where mapping.EmployeeId == employeeId
                && !roleGroup.IsDeleted
                && access.GroupId == roleGroup.GroupId
                && !access.IsDeleted
                && !function.IsDeleted
            select function;

        assignedFunctions = endpointFunctionIds.Count > 0
            ? assignedFunctions.Where(function =>
                endpointFunctionIds.Contains(function.MenuItemFunctionId))
            : assignedFunctions.Where(function =>
                function.MenuItemFunctionName == permission);

        var permitted = await assignedFunctions.AnyAsync(
            context.HttpContext.RequestAborted);

        if (!permitted)
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                message = "The account does not have permission to perform this action."
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }
    }
}
