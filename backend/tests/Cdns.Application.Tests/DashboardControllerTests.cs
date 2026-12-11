using Cdns.Api.Controllers;
using Cdns.Application.Dashboard;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cdns.Application.Tests;

public class DashboardControllerTests
{
    private static CdnsDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<CdnsDbContext>()
            .UseInMemoryDatabase(databaseName: $"CdnsDashboardTest_{Guid.NewGuid()}")
            .Options;

        return new CdnsDbContext(options);
    }

    [Fact]
    public async Task GetSubscriptionStatus_ReturnsExpectedShape()
    {
        using var db = CreateInMemoryDbContext();
        var controller = new DashboardController(db);

        // Seed sample data for shape testing
        db.SubscriptionRequests.Add(new SubscriptionRequest
        {
            SubscriptionRequestId = 1,
            MemberId = 101,
            SubscriptionRequestStatusEnum = 0,
            IsDeleted = false
        });

        db.MemberSubscriptions.Add(new MemberSubscription
        {
            MemberSubscriptionId = 1,
            MemberId = 102,
            SubscriptionId = 1,
            SubscriptionRequestId = 1,
            MemberSubscriptionStatusEnum = 1,
            StartDate = DateTimeOffset.UtcNow.AddMonths(-1),
            ExpiryDate = DateTimeOffset.UtcNow.AddMonths(1),
            SubscriptionName = "Active Plan"
        });

        db.MemberSubscriptions.Add(new MemberSubscription
        {
            MemberSubscriptionId = 2,
            MemberId = 103,
            SubscriptionId = 1,
            SubscriptionRequestId = 1,
            MemberSubscriptionStatusEnum = 4,
            StartDate = DateTimeOffset.UtcNow.AddMonths(-6),
            ExpiryDate = DateTimeOffset.UtcNow.AddMonths(-1),
            SubscriptionName = "Expired Plan"
        });

        await db.SaveChangesAsync();

        var actionResult = await controller.GetSubscriptionStatus(CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var dto = Assert.IsType<SubscriptionStatusDto>(okResult.Value);

        Assert.True(dto.All >= 0);
        Assert.True(dto.Pending >= 0);
        Assert.True(dto.Active >= 0);
        Assert.True(dto.Expired >= 0);
        Assert.InRange(dto.PendingPercentage, 0, 100);
        Assert.InRange(dto.ActivePercentage, 0, 100);
        Assert.InRange(dto.ExpiredPercentage, 0, 100);
    }

    [Fact]
    public async Task GetMemberDetails_ReturnsExpectedShape()
    {
        using var db = CreateInMemoryDbContext();
        var controller = new DashboardController(db);

        var member1 = new Member
        {
            MemberId = 201,
            FirstName = "Alice",
            LastName = "Smith",
            Email = "alice@example.com",
            MemberType = MemberType.Member
        };
        var memberUser1 = new MemberUser
        {
            MemberId = 201,
            UserName = "alice@example.com",
            Password = "hash",
            PasswordSalt = "salt",
            UserStatusType = UserStatusType.Active,
            RequiredEregVerification = false
        };

        var member2 = new Member
        {
            MemberId = 202,
            FirstName = "Bob",
            LastName = "Corp",
            Email = "bob@example.com",
            MemberType = MemberType.CompanyMasterMember
        };
        var memberWithoutActiveUser = new Member
        {
            MemberId = 203,
            FirstName = "Charlie",
            LastName = "Member",
            Email = "charlie@example.com",
            MemberType = MemberType.Member
        };
        var deletedMember = new Member
        {
            MemberId = 204,
            FirstName = "Deleted",
            LastName = "Member",
            Email = "deleted@example.com",
            IsDeleted = true,
            MemberType = MemberType.Member
        };
        var memberUser2 = new MemberUser
        {
            MemberId = 202,
            UserName = "bob@example.com",
            Password = "hash",
            PasswordSalt = "salt",
            UserStatusType = UserStatusType.Active,
            RequiredEregVerification = false
        };

        db.Members.AddRange(member1, member2, memberWithoutActiveUser, deletedMember);
        db.MemberUsers.AddRange(memberUser1, memberUser2);
        await db.SaveChangesAsync();

        var actionResult = await controller.GetMemberDetails(CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var dto = Assert.IsType<MemberDetailsDto>(okResult.Value);

        Assert.Equal(3, dto.TotalMembers);
        Assert.Equal(1, dto.CompanyMembers);
        Assert.Equal(2, dto.OtherMembers);
        Assert.NotNull(dto.ByStatus);
        Assert.True(dto.ByStatus.ContainsKey("Company Members"));
        Assert.True(dto.ByStatus.ContainsKey("Other Members"));
        Assert.True(dto.ByStatus.ContainsKey("Total Members"));
    }

    [Fact]
    public async Task GetCusDecAcknowledgement_ReturnsExpectedShape()
    {
        using var db = CreateInMemoryDbContext();
        var controller = new DashboardController(db);

        db.CusDecs.Add(new CusDec
        {
            CusDecId = 301,
            CusDecNumber = "CD-001",
            DeclarantClaimedById = 501
        });
        db.CusDecs.Add(new CusDec
        {
            CusDecId = 302,
            CusDecNumber = "CD-002",
            ConsigneeDisclaimedById = 502
        });
        db.CusDecs.Add(new CusDec
        {
            CusDecId = 303,
            CusDecNumber = "CD-003"
        });
        db.CusDecs.Add(new CusDec
        {
            CusDecId = 304,
            CusDecNumber = "CD-004",
            DeclarantClaimedById = 503,
            ConsigneeDisclaimedById = 504
        });
        await db.SaveChangesAsync();

        var actionResult = await controller.GetCusDecAcknowledgement(CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var dto = Assert.IsType<CusDecAcknowledgementDto>(okResult.Value);

        Assert.Equal(4, dto.TotalCusDecs);
        Assert.Equal(2, dto.AcknowledgedCusDecs);
        Assert.Equal(2, dto.DisclaimedCusDecs);
        Assert.Equal(1, dto.PendingCusDecs);
    }

    [Fact]
    public async Task GetSyncStatus_ReturnsExpectedShape()
    {
        using var db = CreateInMemoryDbContext();
        var controller = new DashboardController(db);

        db.TaskScheduleAppDetails.Add(new TaskScheduleAppDetail
        {
            TaskScheduleAppDetailId = 1,
            AppId = Guid.NewGuid(),
            AppName = "ASYCUDA WORLD CORE",
            LastRunDateTime = DateTimeOffset.UtcNow.AddHours(-1),
            IsSuccess = true
        });
        db.TaskScheduleAppDetails.Add(new TaskScheduleAppDetail
        {
            TaskScheduleAppDetailId = 2,
            AppId = Guid.NewGuid(),
            AppName = "EREG REGISTRY GATEWAY",
            LastRunDateTime = DateTimeOffset.UtcNow.AddMinutes(-30),
            IsSuccess = false,
            Errors = "Test sync failure"
        });
        await db.SaveChangesAsync();

        var actionResult = await controller.GetSyncStatus(CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<SyncStatusItemDto>>(okResult.Value);

        Assert.NotNull(items);
        var asycuda = Assert.Single(items, item => item.AppName == "ASYCUDA WORLD CORE");
        Assert.True(asycuda.SuccessStatus);
        Assert.NotNull(asycuda.LastRunTime);
        Assert.Null(asycuda.ErrorText);

        var ereg = Assert.Single(items, item => item.AppName == "EREG REGISTRY GATEWAY");
        Assert.False(ereg.SuccessStatus);
        Assert.NotNull(ereg.LastRunTime);
        Assert.Equal("Test sync failure", ereg.ErrorText);
    }
}

