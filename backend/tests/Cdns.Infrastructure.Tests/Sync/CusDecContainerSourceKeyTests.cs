using Cdns.Application.DTOs.Sync;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Cdns.Infrastructure.Tests.Sync;

public class CusDecContainerSourceKeyTests
{
    // Own range, distinct from the other sync test classes (xUnit runs classes in parallel).
    private const long TestExternalId = 111111111L;

    private static readonly string TestConnectionString =
        Environment.GetEnvironmentVariable("CDNS_TEST_CONNECTION")
        ?? "Host=localhost;Port=5432;Database=cdns_test;Username=postgres;Password=postgres";

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Cdns.Infrastructure.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ServiceProvider BuildServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = TestConnectionString,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, new TestHostEnvironment());
        return services.BuildServiceProvider();
    }

    private static Task CleanupAsync(CdnsDbContext db) =>
        db.CusDecContainers
            .Where(c => c.CusDecExternalSystemNumber == TestExternalId)
            .ExecuteDeleteAsync();

    private static CusDecContainerSyncRow NewRow(
        string source, int key, string status, int passNumber = 0, string container = "TCLU7654321") => new()
    {
        CusDecExternalSystemNumber = TestExternalId,
        Source = source,
        ContainerKey = key,
        Container = container,
        CurrentStatus = status,
        ContainerPassNumber = passNumber,
        GlobalIdentity = Guid.NewGuid(),
    };

    [Fact]
    public async Task ProcessAsync_KeepsTwoRows_WhenSameKeyArrivesFromDifferentSources()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            NewRow(CusDecContainerSources.Main, 1, "DEST", 7),
            NewRow(CusDecContainerSources.Dispatch, 1, "ULD", 9),
        }, CancellationToken.None);

        var rows = await db.CusDecContainers.AsNoTracking()
            .Where(c => c.CusDecExternalSystemNumber == TestExternalId)
            .OrderBy(c => c.Source)
            .ToListAsync();

        Assert.Equal(2, rows.Count);
        Assert.Equal(CusDecContainerSources.Dispatch, rows[0].Source);
        Assert.Equal("ULD", rows[0].CurrentStatus);
        Assert.Equal(9, rows[0].ContainerPassNumber);
        Assert.Equal(CusDecContainerSources.Main, rows[1].Source);
        Assert.Equal("DEST", rows[1].CurrentStatus);
        Assert.Equal(7, rows[1].ContainerPassNumber);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesOnlyTheRowOfItsOwnSource_WhenRerun()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            NewRow(CusDecContainerSources.Main, 1, "DEST", 7),
            NewRow(CusDecContainerSources.Dispatch, 1, "ULD", 9),
        }, CancellationToken.None);

        // The main feed re-sends its row with a new status. The dispatch row must not flip.
        await processor.ProcessAsync(new[] { NewRow(CusDecContainerSources.Main, 1, "DEST2", 7) }, CancellationToken.None);

        var rows = await db.CusDecContainers.AsNoTracking()
            .Where(c => c.CusDecExternalSystemNumber == TestExternalId)
            .ToDictionaryAsync(c => c.Source);

        Assert.Equal(2, rows.Count);
        Assert.Equal("DEST2", rows[CusDecContainerSources.Main].CurrentStatus);
        Assert.Equal("ULD", rows[CusDecContainerSources.Dispatch].CurrentStatus);
        Assert.Equal(9, rows[CusDecContainerSources.Dispatch].ContainerPassNumber);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_KeepsEveryRepeatDispatch_WhenKeysDiffer()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            NewRow(CusDecContainerSources.Dispatch, 1100001, "A"),
            NewRow(CusDecContainerSources.Dispatch, 1100002, "B"),
            NewRow(CusDecContainerSources.Dispatch, 1100003, "C"),
        }, CancellationToken.None);

        var count = await db.CusDecContainers.AsNoTracking()
            .CountAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        Assert.Equal(3, count);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_Throws_AndStoresNothing_WhenSourceIsNotKnown()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();

        await CleanupAsync(db);

        await Assert.ThrowsAnyAsync<Exception>(() => processor.ProcessAsync(new[]
        {
            NewRow("Main", 1, "X"), // wrong case: only 'main' and 'dispatch' are allowed
        }, CancellationToken.None));

        var count = await db.CusDecContainers.AsNoTracking()
            .CountAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        Assert.Equal(0, count);

        await CleanupAsync(db);
    }
}