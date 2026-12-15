using Cdns.Application.DTOs.Sync;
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

public class CusDecInspectionSyncProcessorTests
{
    // Own range, distinct from CusDec (777777777), CusDecItem (888888888) and
    // CusDecContainer/CusDecContainerStatus (999999999) — xUnit can run test
    // classes in parallel.
    private const long TestExternalId = 666666666L;
    private const long TestInspectionInstanceId = 1L;
    private const int TestKeyFrdNumber = 1;

    private static readonly string TestConnectionString =
        Environment.GetEnvironmentVariable("CDNS_TEST_CONNECTION")
        ?? "Server=localhost;Database=cdns_test;Trusted_Connection=True;TrustServerCertificate=True";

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
        var inspections = await db.CusDecInspections
            .Where(i => i.CusDecExternalSystemNumber == TestExternalId)
            .ToListAsync();
        if (inspections.Count > 0)
        {
            db.CusDecInspections.RemoveRange(inspections);
        }

        var parent = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        if (parent is not null)
        {
            db.CusDecs.Remove(parent);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDecInspection_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecInspectionSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "ISSUE-A",
            Description = "Test finding",
            Value = 123.45m,
            FrdNfr = "NFR-1",
            FrdUni = "UNI-1",
            FrdUbr = "UBR-1",
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecInspections.FirstOrDefaultAsync(
            i => i.CusDecExternalSystemNumber == TestExternalId
              && i.InspectionInstanceId == TestInspectionInstanceId
              && i.KeyFrdNumber == TestKeyFrdNumber);

        Assert.NotNull(inserted);
        Assert.Equal("ISSUE-A", inserted!.IssueCode);
        Assert.Equal("Test finding", inserted.Description);
        Assert.Equal(123.45m, inserted.Value);
        Assert.Equal("NFR-1", inserted.FrdNfr);
        Assert.Equal("UNI-1", inserted.FrdUni);
        Assert.Equal("UBR-1", inserted.FrdUbr);

        // No parent exists yet — FK must stay null.
        Assert.Null(inserted.CusDecId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesAllNonKeyFields_WhenInspectionAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSyncProcessor>();

        await CleanupAsync(db);

        db.CusDecInspections.Add(new Cdns.Domain.Entities.CusdecTables.CusDecInspection
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "OLD-ISSUE",
            Description = "Old finding",
            Value = 1.00m,
            FrdNfr = "OLD-NFR",
            FrdUni = "OLD-UNI",
            FrdUbr = "OLD-UBR",
            LastSyncDateTime = DateTime.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecInspectionSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "NEW-ISSUE",
            Description = "New finding",
            Value = 99.99m,
            FrdNfr = "NEW-NFR",
            FrdUni = "NEW-UNI",
            FrdUbr = "NEW-UBR",
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var updated = await db.CusDecInspections.FirstOrDefaultAsync(
            i => i.CusDecExternalSystemNumber == TestExternalId
              && i.InspectionInstanceId == TestInspectionInstanceId
              && i.KeyFrdNumber == TestKeyFrdNumber);

        Assert.NotNull(updated);
        // Unlike CusDecContainer's narrow update, legacy overwrites every
        // non-key column on match for CusDecInspection — confirm all changed.
        Assert.Equal("NEW-ISSUE", updated!.IssueCode);
        Assert.Equal("New finding", updated.Description);
        Assert.Equal(99.99m, updated.Value);
        Assert.Equal("NEW-NFR", updated.FrdNfr);
        Assert.Equal("NEW-UNI", updated.FrdUni);
        Assert.Equal("NEW-UBR", updated.FrdUbr);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_CoercesNullValueToZero()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecInspectionSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "NULLVAL",
            Value = null,
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecInspections.FirstOrDefaultAsync(
            i => i.CusDecExternalSystemNumber == TestExternalId
              && i.InspectionInstanceId == TestInspectionInstanceId
              && i.KeyFrdNumber == TestKeyFrdNumber);

        Assert.NotNull(inserted);
        Assert.Equal(0m, inserted!.Value);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ResolvesCusDecId_WhenParentAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSyncProcessor>();

        await CleanupAsync(db);

        db.CusDecs.Add(new Cdns.Domain.Entities.CusdecTables.CusDec
        {
            CusDecExternalSystemNumber = TestExternalId,
            GlobalIdentity = Guid.NewGuid(),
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

        var row = new CusDecInspectionSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "ISSUE-A",
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecInspections.FirstOrDefaultAsync(
            i => i.CusDecExternalSystemNumber == TestExternalId
              && i.InspectionInstanceId == TestInspectionInstanceId
              && i.KeyFrdNumber == TestKeyFrdNumber);

        Assert.NotNull(inserted);
        Assert.Equal(parentId, inserted!.CusDecId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ReconcilesOrphanedInspection_WhenParentSyncsLater()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var inspectionProcessor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSyncProcessor>();
        var cusDecProcessor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecInspectionSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "ORPHAN",
        };
        await inspectionProcessor.ProcessAsync(new[] { row }, CancellationToken.None);

        var orphaned = await db.CusDecInspections.FirstOrDefaultAsync(
            i => i.CusDecExternalSystemNumber == TestExternalId
              && i.InspectionInstanceId == TestInspectionInstanceId
              && i.KeyFrdNumber == TestKeyFrdNumber);
        Assert.NotNull(orphaned);
        Assert.Null(orphaned!.CusDecId);

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var parentRow = new CusDecSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            GlobalIdentity = Guid.NewGuid(),
        };
        await cusDecProcessor.ProcessAsync(new[] { parentRow }, CancellationToken.None);

        var parent = await db.CusDecs.FirstAsync(c => c.CusDecExternalSystemNumber == TestExternalId);

        var reconciled = await db.CusDecInspections.FirstOrDefaultAsync(
            i => i.CusDecExternalSystemNumber == TestExternalId
              && i.InspectionInstanceId == TestInspectionInstanceId
              && i.KeyFrdNumber == TestKeyFrdNumber);

        Assert.NotNull(reconciled);
        Assert.Equal(parent.CusDecId, reconciled!.CusDecId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_KeepsLatestRow_WhenDuplicateKeysInSameBatch()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSyncProcessor>();

        await CleanupAsync(db);

        var first = new CusDecInspectionSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "OLD",
            Description = "first version",
            Value = 10.50m,
        };
        var second = new CusDecInspectionSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InspectionInstanceId = TestInspectionInstanceId,
            KeyFrdNumber = TestKeyFrdNumber,
            IssueCode = "NEW",
            Description = "second version (should win)",
            Value = 20.75m,
        };

        await processor.ProcessAsync(new[] { first, second }, CancellationToken.None);

        var rows = await db.CusDecInspections
            .Where(i => i.CusDecExternalSystemNumber == TestExternalId
                     && i.InspectionInstanceId == TestInspectionInstanceId
                     && i.KeyFrdNumber == TestKeyFrdNumber)
            .ToListAsync();

        Assert.Single(rows);
        Assert.Equal("NEW", rows[0].IssueCode);
        Assert.Equal("second version (should win)", rows[0].Description);
        Assert.Equal(20.75m, rows[0].Value);

        await CleanupAsync(db);
    }
}