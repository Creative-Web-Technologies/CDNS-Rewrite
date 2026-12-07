using System.Text.Json;
using Cdns.Api.Controllers;
using Cdns.Application.Dashboard;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using Xunit.Abstractions;

namespace Cdns.Application.Tests;

/// <summary>
/// Runs a test only when CDNS_TEST_DB_CONNECTION is set to a connection string
/// that does not point at cdns_dev. Otherwise the test is reported as skipped.
/// </summary>
public sealed class LiveDbFactAttribute : FactAttribute
{
    public const string EnvVar = "CDNS_TEST_DB_CONNECTION";

    public LiveDbFactAttribute()
    {
        var connectionString = Environment.GetEnvironmentVariable(EnvVar);
        if (string.IsNullOrWhiteSpace(connectionString))
            Skip = $"Live-DB test skipped: set {EnvVar} to a throwaway test database connection string to run it.";
        else if (connectionString.Contains("cdns_dev", StringComparison.OrdinalIgnoreCase))
            Skip = $"Live-DB test refused: {EnvVar} points at cdns_dev. Tests must never connect to the dev database.";
    }
}

public class DashboardControllerLiveDbTests
{
    private readonly ITestOutputHelper _output;

    public DashboardControllerLiveDbTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [LiveDbFact]
    public async Task Verify_LiveDb_DashboardEndpoints()
    {
        // LiveDbFact already skips when the variable is missing or names cdns_dev;
        // this re-check guards against the attribute being swapped back to [Fact].
        var connectionString = Environment.GetEnvironmentVariable(LiveDbFactAttribute.EnvVar);
        if (string.IsNullOrWhiteSpace(connectionString) ||
            connectionString.Contains("cdns_dev", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Refusing to run: {LiveDbFactAttribute.EnvVar} must be set and must not point at cdns_dev.");

        var optionsBuilder = new DbContextOptionsBuilder<CdnsDbContext>();
        optionsBuilder.UseNpgsql(connectionString)
                      .UseSnakeCaseNamingConvention();

        using var db = new CdnsDbContext(optionsBuilder.Options);
        var controller = new DashboardController(db);

        // 1. Subscription Status
        var subResult = await controller.GetSubscriptionStatus();
        var subOk = Assert.IsType<OkObjectResult>(subResult.Result);
        var subDto = Assert.IsType<SubscriptionStatusDto>(subOk.Value);
        _output.WriteLine($"Subscription Status: {JsonSerializer.Serialize(subDto)}");
        Assert.Equal(subDto.All, subDto.Pending + subDto.Active + subDto.Expired);
        Assert.InRange(subDto.PendingPercentage, 0, 100);
        Assert.InRange(subDto.ActivePercentage, 0, 100);
        Assert.InRange(subDto.ExpiredPercentage, 0, 100);

        // 2. Member Details
        var memberResult = await controller.GetMemberDetails();
        var memberOk = Assert.IsType<OkObjectResult>(memberResult.Result);
        var memberDto = Assert.IsType<MemberDetailsDto>(memberOk.Value);
        _output.WriteLine($"Member Details: {JsonSerializer.Serialize(memberDto)}");
        Assert.Equal(memberDto.TotalMembers, memberDto.CompanyMembers + memberDto.OtherMembers);
        Assert.Equal(memberDto.CompanyMembers, memberDto.ByStatus["Company Members"]);
        Assert.Equal(memberDto.OtherMembers, memberDto.ByStatus["Other Members"]);
        Assert.Equal(memberDto.TotalMembers, memberDto.ByStatus["Total Members"]);

        // 3. CusDec Acknowledgement
        var cusdecResult = await controller.GetCusDecAcknowledgement();
        var cusdecOk = Assert.IsType<OkObjectResult>(cusdecResult.Result);
        var cusdecDto = Assert.IsType<CusDecAcknowledgementDto>(cusdecOk.Value);
        _output.WriteLine($"CusDec Acknowledgement: {JsonSerializer.Serialize(cusdecDto)}");
        Assert.Equal(
            cusdecDto.TotalCusDecs,
            cusdecDto.AcknowledgedCusDecs + cusdecDto.DisclaimedCusDecs + cusdecDto.PendingCusDecs);

        // 4. Sync Status
        var syncResult = await controller.GetSyncStatus();
        var syncOk = Assert.IsType<OkObjectResult>(syncResult.Result);
        var syncList = Assert.IsAssignableFrom<IEnumerable<SyncStatusItemDto>>(syncOk.Value);
        _output.WriteLine($"Sync Status: {JsonSerializer.Serialize(syncList)}");
        Assert.All(syncList, item => Assert.False(string.IsNullOrWhiteSpace(item.AppName)));
    }
}

