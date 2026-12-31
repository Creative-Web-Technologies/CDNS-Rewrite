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

public class CusDecContainerStatusSyncProcessorTests
{
    // Own range, distinct from every other test class's identifiers.
    private const long TestCusDecExternalId = 444444444L;
    private const long TestExternalSystemNumber = 555555555L; // IED_ID
    private const int TestContainerStatusNumber = 1;           // DOC_VER
    private const string TestContainerNumberA = "TCLU0000001";
    private const string TestContainerNumberB = "TCLU0000002";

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

    private static async Task CleanupAsync(CdnsDbContext db)
    {
        var statuses = await db.CusDecContainerStatuses
            .Where(s => s.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ToListAsync();
        if (statuses.Count > 0)
        {
            db.CusDecContainerStatuses.RemoveRange(statuses);
        }

        var containers = await db.CusDecContainers
            .Where(c => c.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ToListAsync();
        if (containers.Count > 0)
        {
            db.CusDecContainers.RemoveRange(containers);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDecContainerStatus_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerStatusSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecContainerStatusSyncRow
        {
            CusDecExternalSystemNumber = TestCusDecExternalId,
            ContainerNumber = TestContainerNumberA,
            Status = "ARRIVED",
            Description = "Arrival operation",
            StatusDateTime = DateTime.UtcNow.AddHours(-2),
            ExternalSystemNumber = TestExternalSystemNumber,
            ContainerStatusNumber = TestContainerStatusNumber,
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecContainerStatuses.FirstOrDefaultAsync(
            s => s.ExternalSystemNumber == TestExternalSystemNumber
              && s.ContainerStatusNumber == TestContainerStatusNumber
              && s.ContainerNumber == TestContainerNumberA);

        Assert.NotNull(inserted);
        Assert.Equal("ARRIVED", inserted!.Status);
        Assert.Equal("Arrival operation", inserted.Description);
        Assert.NotNull(inserted.StatusDateTime);

        // No container exists yet — FK-resolution column must stay null.
        Assert.Null(inserted.CusDecContainerId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesStatusFields_WhenStatusAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerStatusSyncProcessor>();

        await CleanupAsync(db);

        db.CusDecContainerStatuses.Add(new Cdns.Domain.Entities.CusdecTables.CusDecContainerStatus
        {
            CusDecExternalSystemNumber = TestCusDecExternalId,
            ContainerNumber = TestContainerNumberA,
            Status = "OLD-STATUS",
            Description = "Old description",
            StatusDateTime = DateTime.UtcNow.AddDays(-2),
            ExternalSystemNumber = TestExternalSystemNumber,
            ContainerStatusNumber = TestContainerStatusNumber,
            LastSyncDate = DateTime.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecContainerStatusSyncRow
        {
            CusDecExternalSystemNumber = TestCusDecExternalId,
            ContainerNumber = TestContainerNumberA,
            Status = "NEW-STATUS",
            Description = "New description",
            StatusDateTime = DateTime.UtcNow,
            ExternalSystemNumber = TestExternalSystemNumber,
            ContainerStatusNumber = TestContainerStatusNumber,
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var updated = await db.CusDecContainerStatuses.FirstOrDefaultAsync(
            s => s.ExternalSystemNumber == TestExternalSystemNumber
              && s.ContainerStatusNumber == TestContainerStatusNumber
              && s.ContainerNumber == TestContainerNumberA);

        Assert.NotNull(updated);
        Assert.Equal("NEW-STATUS", updated!.Status);
        Assert.Equal("New description", updated.Description);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ResolvesCusDecContainerId_WhenParentContainerAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var statusProcessor = scope.ServiceProvider.GetRequiredService<CusDecContainerStatusSyncProcessor>();

        await CleanupAsync(db);

        db.CusDecContainers.Add(new Cdns.Domain.Entities.CusdecTables.CusDecContainer
        {
            CusDecExternalSystemNumber = TestCusDecExternalId,
            ContainerKey = 1,
            Container = TestContainerNumberA,
            GlobalIdentity = Guid.NewGuid(),
        });
        await db.SaveChangesAsync();

        var containerId = await db.CusDecContainers
            .Where(c => c.CusDecExternalSystemNumber == TestCusDecExternalId && c.Container == TestContainerNumberA)
            .Select(c => c.CusDecContainerId)
            .FirstAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecContainerStatusSyncRow
        {
            CusDecExternalSystemNumber = TestCusDecExternalId,
            ContainerNumber = TestContainerNumberA,
            Status = "ARRIVED",
            ExternalSystemNumber = TestExternalSystemNumber,
            ContainerStatusNumber = TestContainerStatusNumber,
        };

        await statusProcessor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecContainerStatuses.FirstOrDefaultAsync(
            s => s.ExternalSystemNumber == TestExternalSystemNumber
              && s.ContainerStatusNumber == TestContainerStatusNumber
              && s.ContainerNumber == TestContainerNumberA);

        Assert.NotNull(inserted);
        Assert.Equal(containerId, inserted!.CusDecContainerId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_KeepsDistinctRows_WhenSameEventCoversDifferentContainers()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerStatusSyncProcessor>();

        await CleanupAsync(db);

        // Same ExternalSystemNumber/ContainerStatusNumber (same ASYCUDA event), but two
        // different containers — this is exactly the legacy bug: one dispatch event
        // covering several containers used to silently keep only one, arbitrarily.
        var rows = new[]
        {
            new CusDecContainerStatusSyncRow
            {
                CusDecExternalSystemNumber = TestCusDecExternalId,
                ContainerNumber = TestContainerNumberA,
                Status = "DISPATCHED",
                ExternalSystemNumber = TestExternalSystemNumber,
                ContainerStatusNumber = TestContainerStatusNumber,
            },
            new CusDecContainerStatusSyncRow
            {
                CusDecExternalSystemNumber = TestCusDecExternalId,
                ContainerNumber = TestContainerNumberB,
                Status = "DISPATCHED",
                ExternalSystemNumber = TestExternalSystemNumber,
                ContainerStatusNumber = TestContainerStatusNumber,
            },
        };

        await processor.ProcessAsync(rows, CancellationToken.None);

        var both = await db.CusDecContainerStatuses
            .Where(s => s.ExternalSystemNumber == TestExternalSystemNumber
                     && s.ContainerStatusNumber == TestContainerStatusNumber
                     && s.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ToListAsync();

        Assert.Equal(2, both.Count);
        Assert.Contains(both, s => s.ContainerNumber == TestContainerNumberA);
        Assert.Contains(both, s => s.ContainerNumber == TestContainerNumberB);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_LinksToTheMainRow_WhenTheContainerIsInBothSources()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerStatusSyncProcessor>();

        await CleanupAsync(db);

        // Dispatch is stored first, so it has the lower id: 'main' must win by source, not by age.
        await AddContainerAsync(db, CusDecContainerSources.Dispatch, 1100001);
        var mainId = await AddContainerAsync(db, CusDecContainerSources.Main, 1);

        // Used to fail with 21000 "cannot affect row a second time", which stopped the sync.
        await processor.ProcessAsync(new[] { StatusRow("DISPATCHED") }, CancellationToken.None);
        await processor.ProcessAsync(new[] { StatusRow("RELEASED") }, CancellationToken.None);

        var stored = Assert.Single(await StoredStatusesAsync(db));
        Assert.Equal(mainId, stored.CusDecContainerId);
        Assert.Equal("RELEASED", stored.Status);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_LinksToTheOldestRow_WhenThereIsNoMainRow_ThenMovesToMain()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerStatusSyncProcessor>();

        await CleanupAsync(db);

        var oldestId = await AddContainerAsync(db, CusDecContainerSources.Dispatch, 1100002);
        await AddContainerAsync(db, CusDecContainerSources.Dispatch, 1100001);

        await processor.ProcessAsync(new[] { StatusRow("DISPATCHED") }, CancellationToken.None);
        Assert.Equal(oldestId, Assert.Single(await StoredStatusesAsync(db)).CusDecContainerId);

        await processor.ProcessAsync(new[] { StatusRow("DISPATCHED") }, CancellationToken.None);
        Assert.Equal(oldestId, Assert.Single(await StoredStatusesAsync(db)).CusDecContainerId);

        var mainId = await AddContainerAsync(db, CusDecContainerSources.Main, 1);
        await processor.ProcessAsync(new[] { StatusRow("DISPATCHED") }, CancellationToken.None);
        Assert.Equal(mainId, Assert.Single(await StoredStatusesAsync(db)).CusDecContainerId);

        await CleanupAsync(db);
    }

    private static async Task<long> AddContainerAsync(CdnsDbContext db, string source, int key)
    {
        var container = new CusDecContainer
        {
            CusDecExternalSystemNumber = TestCusDecExternalId,
            Source = source,
            ContainerKey = key,
            Container = TestContainerNumberA,
            GlobalIdentity = Guid.NewGuid(),
        };
        db.CusDecContainers.Add(container);
        await db.SaveChangesAsync();
        return container.CusDecContainerId;
    }

    private static CusDecContainerStatusSyncRow StatusRow(string status) => new()
    {
        CusDecExternalSystemNumber = TestCusDecExternalId,
        ContainerNumber = TestContainerNumberA,
        Status = status,
        ExternalSystemNumber = TestExternalSystemNumber,
        ContainerStatusNumber = TestContainerStatusNumber,
    };

    private static Task<List<CusDecContainerStatus>> StoredStatusesAsync(CdnsDbContext db) =>
        db.CusDecContainerStatuses.AsNoTracking()
            .Where(s => s.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ToListAsync();
}
