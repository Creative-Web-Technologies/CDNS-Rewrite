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

public class CusDecContainerSyncProcessorTests
{
    // Own range, distinct from CusDec (777777777), CusDecItem (888888888) and the
    // status tests below — xUnit can run test classes in parallel.
    private const long TestExternalId = 999999999L;
    private const int TestContainerKey = 1;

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
            .Where(s => s.CusDecExternalSystemNumber == TestExternalId)
            .ToListAsync();
        if (statuses.Count > 0)
        {
            db.CusDecContainerStatuses.RemoveRange(statuses);
        }

        var container = await db.CusDecContainers.FirstOrDefaultAsync(
            c => c.CusDecExternalSystemNumber == TestExternalId && c.ContainerKey == TestContainerKey);
        if (container is not null)
        {
            db.CusDecContainers.Remove(container);
        }

        var parent = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        if (parent is not null)
        {
            db.CusDecs.Remove(parent);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDecContainer_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecContainerSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ContainerKey = TestContainerKey,
            Source = CusDecContainerSources.Main,
            Container = "TCLU1234567",
            Location = "CMB",
            CurrentStatus = "ARRIVED",
            Type = "40HC",
            Vessel = "MV TEST",
            ArrivalDate = DateTime.UtcNow.AddDays(-1),
            ContainerPassNumber = 3,
            GlobalIdentity = Guid.NewGuid(),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecContainers.FirstOrDefaultAsync(
            c => c.CusDecExternalSystemNumber == TestExternalId && c.ContainerKey == TestContainerKey);

        Assert.NotNull(inserted);
        Assert.Equal("TCLU1234567", inserted!.Container);
        Assert.Equal("CMB", inserted.Location);
        Assert.Equal("ARRIVED", inserted.CurrentStatus);
        Assert.Equal("40HC", inserted.Type);
        Assert.Equal("MV TEST", inserted.Vessel);
        Assert.Equal(3, inserted.ContainerPassNumber);

        // No parent exists yet — both FK-resolution columns must stay null.
        Assert.Null(inserted.CusDecId);
        Assert.Null(inserted.CusDecGlobalIdentity);

        // Never touched by sync — must stay null.
        Assert.Null(inserted.Size);
        Assert.Null(inserted.Voyage);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesOnlySpecificFields_WhenContainerAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();

        await CleanupAsync(db);

        var originalContainer = "ORIGINAL-CNT";
        var originalType = "20GP";

        db.CusDecContainers.Add(new Cdns.Domain.Entities.CusdecTables.CusDecContainer
        {
            CusDecExternalSystemNumber = TestExternalId,
            ContainerKey = TestContainerKey,
            Source = CusDecContainerSources.Main,
            Container = originalContainer,
            Location = "OLD-LOC",
            CurrentStatus = "OLD-STATUS",
            Type = originalType,
            Vessel = "OLD VESSEL",
            ArrivalDate = DateTime.UtcNow.AddDays(-5),
            ContainerPassNumber = 1,
            GlobalIdentity = Guid.NewGuid(),
            LastSyncDate = DateTime.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecContainerSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ContainerKey = TestContainerKey,
            Source = CusDecContainerSources.Main,
            Container = "SHOULD-NOT-OVERWRITE",
            Location = "NEW-LOC",
            CurrentStatus = "NEW-STATUS",
            Type = "SHOULD-NOT-OVERWRITE",
            Vessel = "NEW VESSEL",
            ArrivalDate = DateTime.UtcNow,
            ContainerPassNumber = 2,
            GlobalIdentity = Guid.NewGuid(),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var updated = await db.CusDecContainers.FirstOrDefaultAsync(
            c => c.CusDecExternalSystemNumber == TestExternalId && c.ContainerKey == TestContainerKey);

        Assert.NotNull(updated);

        // Should have changed:
        Assert.Equal("NEW-LOC", updated!.Location);
        Assert.Equal("NEW-STATUS", updated.CurrentStatus);
        Assert.Equal("NEW VESSEL", updated.Vessel);
        Assert.Equal(2, updated.ContainerPassNumber);

        // Should NOT have changed (legacy's intentional narrow-update behavior):
        Assert.Equal(originalContainer, updated.Container);
        Assert.Equal(originalType, updated.Type);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ResolvesCusDecId_WhenParentAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();

        await CleanupAsync(db);

        var parentGlobalIdentity = Guid.NewGuid();
        db.CusDecs.Add(new Cdns.Domain.Entities.CusdecTables.CusDec
        {
            CusDecExternalSystemNumber = TestExternalId,
            GlobalIdentity = parentGlobalIdentity,
            LastSyncDateTime = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var parentId = await db.CusDecs
            .Where(c => c.CusDecExternalSystemNumber == TestExternalId)
            .Select(c => c.CusDecId)
            .FirstAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecContainerSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ContainerKey = TestContainerKey,
            Source = CusDecContainerSources.Main,
            Container = "TCLU1234567",
            GlobalIdentity = Guid.NewGuid(),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecContainers.FirstOrDefaultAsync(
            c => c.CusDecExternalSystemNumber == TestExternalId && c.ContainerKey == TestContainerKey);

        Assert.NotNull(inserted);
        Assert.Equal(parentId, inserted!.CusDecId);
        Assert.Equal(parentGlobalIdentity, inserted.CusDecGlobalIdentity);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ReconcilesOrphanedContainer_WhenParentSyncsLater()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var containerProcessor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();
        var cusDecProcessor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        await CleanupAsync(db);

        // Sync the container FIRST, with no parent present — must insert with CusDecId = null.
        var containerRow = new CusDecContainerSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ContainerKey = TestContainerKey,
            Source = CusDecContainerSources.Main,
            Container = "TCLU1234567",
            GlobalIdentity = Guid.NewGuid(),
        };
        await containerProcessor.ProcessAsync(new[] { containerRow }, CancellationToken.None);

        var orphaned = await db.CusDecContainers.FirstOrDefaultAsync(
            c => c.CusDecExternalSystemNumber == TestExternalId && c.ContainerKey == TestContainerKey);
        Assert.NotNull(orphaned);
        Assert.Null(orphaned!.CusDecId);

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        // Now sync the parent — its own sync's reconciliation step should link the orphan.
        var parentRow = new CusDecSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            GlobalIdentity = Guid.NewGuid(),
        };
        await cusDecProcessor.ProcessAsync(new[] { parentRow }, CancellationToken.None);

        var parent = await db.CusDecs.FirstAsync(c => c.CusDecExternalSystemNumber == TestExternalId);

        var reconciled = await db.CusDecContainers.FirstOrDefaultAsync(
            c => c.CusDecExternalSystemNumber == TestExternalId && c.ContainerKey == TestContainerKey);

        Assert.NotNull(reconciled);
        Assert.Equal(parent.CusDecId, reconciled!.CusDecId);
        Assert.Equal(parent.GlobalIdentity, reconciled.CusDecGlobalIdentity);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ReconcilesOrphanedContainerStatus_WhenContainerSyncsLater()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var containerProcessor = scope.ServiceProvider.GetRequiredService<CusDecContainerSyncProcessor>();
        var statusProcessor = scope.ServiceProvider.GetRequiredService<CusDecContainerStatusSyncProcessor>();

        await CleanupAsync(db);

        const string containerNumber = "TCLU1234567";

        // Sync a status event FIRST, with no container present — must insert with
        // CusDecContainerId = null.
        var statusRow = new CusDecContainerStatusSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ContainerNumber = containerNumber,
            Status = "ARRIVED",
            Description = "Arrival",
            ExternalSystemNumber = TestExternalId, // reusing as a simple distinct IED_ID for this test
            ContainerStatusNumber = 1,
        };
        await statusProcessor.ProcessAsync(new[] { statusRow }, CancellationToken.None);

        var orphaned = await db.CusDecContainerStatuses.FirstOrDefaultAsync(
            s => s.CusDecExternalSystemNumber == TestExternalId && s.ContainerNumber == containerNumber);
        Assert.NotNull(orphaned);
        Assert.Null(orphaned!.CusDecContainerId);

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        // Now sync the container — its own sync's reconciliation step should link the orphan.
        var containerRow = new CusDecContainerSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ContainerKey = TestContainerKey,
            Source = CusDecContainerSources.Main,
            Container = containerNumber,
            GlobalIdentity = Guid.NewGuid(),
        };
        await containerProcessor.ProcessAsync(new[] { containerRow }, CancellationToken.None);

        var container = await db.CusDecContainers.FirstAsync(
            c => c.CusDecExternalSystemNumber == TestExternalId && c.ContainerKey == TestContainerKey);

        var reconciled = await db.CusDecContainerStatuses.FirstOrDefaultAsync(
            s => s.CusDecExternalSystemNumber == TestExternalId && s.ContainerNumber == containerNumber);

        Assert.NotNull(reconciled);
        Assert.Equal(container.CusDecContainerId, reconciled!.CusDecContainerId);

        await CleanupAsync(db);
    }
}