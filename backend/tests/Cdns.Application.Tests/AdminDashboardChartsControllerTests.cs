using Cdns.Api.Controllers;
using Cdns.Application.Dtos.AdminDashboard;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Cdns.Application.Tests;

public sealed class AdminDashboardChartsControllerTests
{
    [Fact]
    public async Task DashboardChartEndpoints_ReturnEmptyDataWithValidShapes()
    {
        var options = new DbContextOptionsBuilder<CdnsDbContext>()
            .UseInMemoryDatabase($"AdminDashboardCharts_{Guid.NewGuid()}")
            .Options;
        await using var db = new CdnsDbContext(options);
        var controller = new AdminDashboardChartsController(db);

        var subscriptionStatus = Assert.IsType<OkObjectResult>(
            (await controller.GetSubscriptionStatus()).Result);
        var disclaimedTrend = Assert.IsType<OkObjectResult>(
            (await controller.GetDisclaimedTrend(3)).Result);

        Assert.Equal(
            new AdminDashboardSubscriptionStatusDto(),
            Assert.IsType<AdminDashboardSubscriptionStatusDto>(subscriptionStatus.Value));

        var months = Assert.IsType<List<AdminDashboardDisclaimedTrendDto>>(disclaimedTrend.Value);
        Assert.Equal(3, months.Count);
        Assert.All(months, month => Assert.Equal(0, month.Count));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task GetDisclaimedTrend_RejectsOutOfRangeMonthCounts(int months)
    {
        var options = new DbContextOptionsBuilder<CdnsDbContext>()
            .UseInMemoryDatabase($"AdminDashboardChartsInvalid_{Guid.NewGuid()}")
            .Options;
        await using var db = new CdnsDbContext(options);
        var controller = new AdminDashboardChartsController(db);

        var result = await controller.GetDisclaimedTrend(months);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }
}
