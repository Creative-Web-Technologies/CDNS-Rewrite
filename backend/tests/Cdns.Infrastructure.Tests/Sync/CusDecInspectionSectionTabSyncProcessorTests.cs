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

public class CusDecInspectionSectionTabSyncProcessorTests
{
    // Own range, distinct from CusDec (777777777), CusDecItem (888888888),
    // CusDecContainer/CusDecContainerStatus (999999999), CusDecInspection
    // (666666666) and CusDecTax (555555555) — xUnit can run test classes
    // in parallel.
    private const long TestExternalId = 444444444L;
    private const long TestInsTabExternalSystemNumber = 1L;
    private const int TestKeySecNumber = 1;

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
        var sections = await db.CusDecInspectionSectionTabs
            .Where(s => s.CusDecExternalSystemNumber == TestExternalId)
            .ToListAsync();
        if (sections.Count > 0)
        {
            db.CusDecInspectionSectionTabs.RemoveRange(sections);
        }

        var parent = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        if (parent is not null)
        {
            db.CusDecs.Remove(parent);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDecInspectionSectionTab_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSectionTabSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecInspectionSectionTabSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InsTabExternalSystemNumber = TestInsTabExternalSystemNumber,
            KeySecNumber = TestKeySecNumber,
            SectionName = "General",
            SectionDate = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecInspectionSectionTabs.FirstOrDefaultAsync(
            s => s.CusDecExternalSystemNumber == TestExternalId
              && s.InsTabExternalSystemNumber == TestInsTabExternalSystemNumber
              && s.KeySecNumber == TestKeySecNumber);

        Assert.NotNull(inserted);
        Assert.Equal("General", inserted!.SectionName);
        Assert.Equal(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc), inserted.SectionDate!.Value.ToUniversalTime());

        // No parent exists yet — FK must stay null.
        Assert.Null(inserted.CusDecId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesSectionNameAndSectionDate_WhenRowAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSectionTabSyncProcessor>();

        await CleanupAsync(db);

        db.CusDecInspectionSectionTabs.Add(new Cdns.Domain.Entities.CusdecTables.CusDecInspectionSectionTab
        {
            CusDecExternalSystemNumber = TestExternalId,
            InsTabExternalSystemNumber = TestInsTabExternalSystemNumber,
            KeySecNumber = TestKeySecNumber,
            SectionName = "Old Section",
            SectionDate = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc),
            LastSyncDateTime = DateTime.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecInspectionSectionTabSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InsTabExternalSystemNumber = TestInsTabExternalSystemNumber,
            KeySecNumber = TestKeySecNumber,
            SectionName = "Updated Section",
            SectionDate = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc),
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var updated = await db.CusDecInspectionSectionTabs.FirstOrDefaultAsync(
            s => s.CusDecExternalSystemNumber == TestExternalId
              && s.InsTabExternalSystemNumber == TestInsTabExternalSystemNumber
              && s.KeySecNumber == TestKeySecNumber);

        Assert.NotNull(updated);
        Assert.Equal("Updated Section", updated!.SectionName);
        Assert.Equal(new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), updated.SectionDate!.Value.ToUniversalTime());

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ResolvesCusDecId_WhenParentAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSectionTabSyncProcessor>();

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

        var row = new CusDecInspectionSectionTabSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InsTabExternalSystemNumber = TestInsTabExternalSystemNumber,
            KeySecNumber = TestKeySecNumber,
            SectionName = "General",
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecInspectionSectionTabs.FirstOrDefaultAsync(
            s => s.CusDecExternalSystemNumber == TestExternalId
              && s.InsTabExternalSystemNumber == TestInsTabExternalSystemNumber
              && s.KeySecNumber == TestKeySecNumber);

        Assert.NotNull(inserted);
        Assert.Equal(parentId, inserted!.CusDecId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ReconcilesOrphanedSectionTab_WhenParentSyncsLater()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var sectionProcessor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSectionTabSyncProcessor>();
        var cusDecProcessor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecInspectionSectionTabSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InsTabExternalSystemNumber = TestInsTabExternalSystemNumber,
            KeySecNumber = TestKeySecNumber,
            SectionName = "Orphan",
        };
        await sectionProcessor.ProcessAsync(new[] { row }, CancellationToken.None);

        var orphaned = await db.CusDecInspectionSectionTabs.FirstOrDefaultAsync(
            s => s.CusDecExternalSystemNumber == TestExternalId
              && s.InsTabExternalSystemNumber == TestInsTabExternalSystemNumber
              && s.KeySecNumber == TestKeySecNumber);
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

        var reconciled = await db.CusDecInspectionSectionTabs.FirstOrDefaultAsync(
            s => s.CusDecExternalSystemNumber == TestExternalId
              && s.InsTabExternalSystemNumber == TestInsTabExternalSystemNumber
              && s.KeySecNumber == TestKeySecNumber);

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
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectionSectionTabSyncProcessor>();

        await CleanupAsync(db);

        var first = new CusDecInspectionSectionTabSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InsTabExternalSystemNumber = TestInsTabExternalSystemNumber,
            KeySecNumber = TestKeySecNumber,
            SectionName = "First",
        };
        var second = new CusDecInspectionSectionTabSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            InsTabExternalSystemNumber = TestInsTabExternalSystemNumber,
            KeySecNumber = TestKeySecNumber,
            SectionName = "Second",
        };

        await processor.ProcessAsync(new[] { first, second }, CancellationToken.None);

        var rows = await db.CusDecInspectionSectionTabs
            .Where(s => s.CusDecExternalSystemNumber == TestExternalId
                     && s.InsTabExternalSystemNumber == TestInsTabExternalSystemNumber
                     && s.KeySecNumber == TestKeySecNumber)
            .ToListAsync();

        Assert.Single(rows);
        Assert.Equal("Second", rows[0].SectionName);

        await CleanupAsync(db);
    }
}