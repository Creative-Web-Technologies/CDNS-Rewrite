using Cdns.Api.Controllers;
using Cdns.Application.Feature.EmployeeAccounts;
using Cdns.Domain.Entities.AdminPortal;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Claims;

namespace Cdns.Application.Tests;

public sealed class AdminPortalControllerTests
{
    private sealed class UnusedEmployeeAccountService : IEmployeeAccountService
    {
        private static Task<EmployeeAccountActionResult> NotUsed() =>
            Task.FromResult(EmployeeAccountActionResult.Failed("Unused", "Unused", "Unused"));

        public Task<EmployeeAccountActionResult> CreateUserAsync(
            long employeeId, long createdByEmployeeId, CancellationToken ct = default) => NotUsed();

        public Task<EmployeeAccountActionResult> SendPasswordResetAsync(
            long employeeId, long requestedByEmployeeId, CancellationToken ct = default) => NotUsed();

        public Task<EmployeeAccountActionResult> ResendActivationEmailAsync(
            long employeeId, long requestedByEmployeeId, CancellationToken ct = default) => NotUsed();

        public Task<EmployeeAccountActionResult> ActivateUserAsync(
            string activationKey, string activationCode, string password, CancellationToken ct = default) => NotUsed();

        public Task<EmployeeAccountActionResult> ResetPasswordAsync(
            string activationKey, string activationCode, string password, CancellationToken ct = default) => NotUsed();
    }

    private static CdnsDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<CdnsDbContext>()
            .UseInMemoryDatabase($"CdnsAdminPortalTest_{Guid.NewGuid()}")
            .Options;

        return new CdnsDbContext(options);
    }

    private static AdminPortalController CreateController(CdnsDbContext db)
        => new(
            db,
            new TestPasswordHasher(),
            new UnusedEmployeeAccountService(),
            new TestWebHostEnvironment(),
            NullLogger<AdminPortalController>.Instance);

    [Fact]
    public async Task SetDeclarationStatus_RejectRequiresReason()
    {
        using var db = CreateInMemoryDbContext();
        var declaration = new CusDec
        {
            CusDecId = 1,
            IsReadyToProcess = true
        };
        db.CusDecs.Add(declaration);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var result = await controller.SetDeclarationStatus(
            1,
            new DeclarationStatusRequest { Status = "rejected" },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.False(declaration.CanNotProcess);
        Assert.Null(declaration.CanNotProcessReason);
    }

    [Fact]
    public async Task SetDeclarationStatus_RejectsRecordsThatAreNotPending()
    {
        using var db = CreateInMemoryDbContext();
        db.CusDecs.Add(new CusDec
        {
            CusDecId = 1,
            IsReadyToProcess = true,
            CanProcess = true
        });
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var result = await controller.SetDeclarationStatus(
            1,
            new DeclarationStatusRequest { Status = "rejected", Reason = "Incorrect data" },
            CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task GetDeclarationStatusCounts_UsesProcessingStatusPredicates()
    {
        using var db = CreateInMemoryDbContext();
        const long employeeId = 1;
        const int groupId = 1;
        db.Employees.Add(new Employee { EmployeeId = employeeId });
        db.Group.Add(new Group { GroupId = groupId, GroupName = "Test" });
        db.UserGroupMappings.Add(new UserGroupMapping
        {
            UserGroupMappingId = 1,
            EmployeeId = employeeId,
            GroupId = groupId
        });
        db.MenuItemFunction.AddRange(
            new MenuItemFunction
            {
                MenuItemFunctionId = 1,
                MenuItemFunctionName = "View Ready to Process CusDecs"
            },
            new MenuItemFunction
            {
                MenuItemFunctionId = 2,
                MenuItemFunctionName = "View Disclaimed CusDec Details Report"
            });
        db.AccessControl.AddRange(
            new AccessControl { AccessControlId = 1, GroupId = groupId, MenuItemFunctionId = 1 },
            new AccessControl { AccessControlId = 2, GroupId = groupId, MenuItemFunctionId = 2 });
        db.CusDecs.AddRange(
            new CusDec { CusDecId = 1, IsReadyToProcess = true },
            new CusDec { CusDecId = 2, IsReadyToProcess = true, CanProcess = true },
            new CusDec { CusDecId = 3, CanNotProcess = true },
            new CusDec { CusDecId = 4 },
            new CusDec { CusDecId = 5, CanProcess = true, CanNotProcess = true });
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim("sub", employeeId.ToString()) },
                authenticationType: "Test"))
        };
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        var result = Assert.IsType<OkObjectResult>(
            await controller.GetDeclarationStatusCounts(CancellationToken.None));
        var counts = result.Value!;
        var countType = counts.GetType();

        Assert.Equal(1, countType.GetProperty("pending")!.GetValue(counts));
        Assert.Equal(1, countType.GetProperty("inProgress")!.GetValue(counts));
        Assert.Equal(2, countType.GetProperty("rejected")!.GetValue(counts));
    }

    [Fact]
    public async Task DeleteDepartment_RefusesDepartmentsAssignedToEmployees()
    {
        using var db = CreateInMemoryDbContext();
        db.Department.Add(new Department
        {
            DepartmentId = 1,
            DepartmentName = "Operations"
        });
        db.Employees.Add(new Employee
        {
            EmployeeId = 1,
            DepartmentId = 1,
            IsDeleted = false
        });
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var result = await controller.DeleteDepartment(1, CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.False(db.Department.Single().IsDeleted);
        var message = conflict.Value!.GetType().GetProperty("message")!.GetValue(conflict.Value);
        Assert.Contains("assigned to 1 employee", Assert.IsType<string>(message));
    }

    [Fact]
    public async Task CreateDepartment_RejectsDuplicateNamesIgnoringCaseAndOuterWhitespace()
    {
        using var db = CreateInMemoryDbContext();
        db.Department.Add(new Department
        {
            DepartmentId = 1,
            DepartmentName = "Operations"
        });
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var result = await controller.CreateDepartment(
            new NamedRecordWriteRequest { Name = " operations " },
            CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Single(db.Department);
    }

    [Fact]
    public async Task GetUserGroupMappings_ExcludesDeletedGroupsAndReturnsEmployeeCode()
    {
        using var db = CreateInMemoryDbContext();
        db.Employees.Add(new Employee
        {
            EmployeeId = 12,
            FirstName = "Alex",
            LastName = "Morgan",
            EmployeeCode = "EMP-012"
        });
        db.Group.AddRange(
            new Group { GroupId = 4, GroupName = "Operations" },
            new Group { GroupId = 5, GroupName = "Legacy", IsDeleted = true });
        db.UserGroupMappings.AddRange(
            new UserGroupMapping { UserGroupMappingId = 1, EmployeeId = 12, GroupId = 4 },
            new UserGroupMapping { UserGroupMappingId = 2, EmployeeId = 12, GroupId = 5 });
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var result = Assert.IsType<OkObjectResult>(
            await controller.GetUserGroupMappings(CancellationToken.None));
        var row = Assert.Single(Assert.IsAssignableFrom<IEnumerable<object>>(result.Value));
        var rowType = row.GetType();

        Assert.Equal("EMP-012", rowType.GetProperty("employeeCode")!.GetValue(row));
        Assert.Equal(
            new[] { 4 },
            Assert.IsType<int[]>(rowType.GetProperty("groupIds")!.GetValue(row)));
        Assert.Equal(
            new[] { "Operations" },
            Assert.IsType<string[]>(rowType.GetProperty("groups")!.GetValue(row)));
    }

    [Fact]
    public async Task UpdateGroup_AllowsRenamingAdminGroup()
    {
        using var db = CreateInMemoryDbContext();
        var group = new Group { GroupId = 1, GroupName = "ADMIN" };
        db.Group.Add(group);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        var result = await controller.UpdateGroup(
            1,
            new NamedRecordWriteRequest { Name = "System Administrators" },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("System Administrators", group.GroupName);
    }

    [Fact]
    public async Task DeleteGroup_AllowsSoftDeletingAdminGroup()
    {
        using var db = CreateInMemoryDbContext();
        var group = new Group { GroupId = 1, GroupName = "ADMIN" };
        db.Group.Add(group);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        var result = await controller.DeleteGroup(1, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.True(group.IsDeleted);
    }

    private sealed class TestPasswordHasher : IPasswordHasher
    {
        public (string Hash, string Salt) HashNewPassword(string plainPassword)
            => throw new NotSupportedException();

        public bool Verify(string plainPassword, string storedHash, string storedSalt)
            => throw new NotSupportedException();
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = nameof(AdminPortalControllerTests);
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public string EnvironmentName { get; set; } = "Development";
        public string WebRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
