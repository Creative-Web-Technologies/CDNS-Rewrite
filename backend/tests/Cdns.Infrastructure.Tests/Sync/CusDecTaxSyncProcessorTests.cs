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

public class CusDecTaxSyncProcessorTests
{
    // Own range, distinct from CusDec (777777777), CusDecItem (888888888),
    // CusDecContainer/CusDecContainerStatus (999999999) and CusDecInspection
    // (666666666) — xUnit can run test classes in parallel.
    private const long TestExternalId = 555555555L;
    private const int TestItemNumber = 1;
    private const int TestTaxRank = 1;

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
        var taxes = await db.CusDecTaxes
            .Where(t => t.CusDecExternalSystemNumber == TestExternalId)
            .ToListAsync();
        if (taxes.Count > 0)
        {
            db.CusDecTaxes.RemoveRange(taxes);
        }

        var parent = await db.CusDecs.FirstOrDefaultAsync(c => c.CusDecExternalSystemNumber == TestExternalId);
        if (parent is not null)
        {
            db.CusDecs.Remove(parent);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDecTax_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecTaxSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecTaxSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "VAT",
            TaxAmount = 150.00m,
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecTaxes.FirstOrDefaultAsync(
            t => t.CusDecExternalSystemNumber == TestExternalId
              && t.ItemNumber == TestItemNumber
              && t.TaxRank == TestTaxRank);

        Assert.NotNull(inserted);
        Assert.Equal("VAT", inserted!.TaxCode);
        Assert.Equal(150.00m, inserted.TaxAmount);

        // No parent exists yet — FK must stay null.
        Assert.Null(inserted.CusDecId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesTaxCodeAndTaxAmount_WhenTaxAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecTaxSyncProcessor>();

        await CleanupAsync(db);

        db.CusDecTaxes.Add(new Cdns.Domain.Entities.CusdecTables.CusDecTax
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "OLD",
            TaxAmount = 1.00m,
            LastSyncDate = DateTime.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();

        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }

        var row = new CusDecTaxSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "NEW",
            TaxAmount = 99.99m,
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var updated = await db.CusDecTaxes.FirstOrDefaultAsync(
            t => t.CusDecExternalSystemNumber == TestExternalId
              && t.ItemNumber == TestItemNumber
              && t.TaxRank == TestTaxRank);

        Assert.NotNull(updated);
        // Legacy only overwrites TaxCode/TaxAmount on match — narrower than
        // CusDecInspection's full-overwrite. Confirm just these two changed.
        Assert.Equal("NEW", updated!.TaxCode);
        Assert.Equal(99.99m, updated.TaxAmount);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_CoercesNullTaxAmountToZero()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecTaxSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecTaxSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "NULLVAL",
            TaxAmount = null,
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecTaxes.FirstOrDefaultAsync(
            t => t.CusDecExternalSystemNumber == TestExternalId
              && t.ItemNumber == TestItemNumber
              && t.TaxRank == TestTaxRank);

        Assert.NotNull(inserted);
        Assert.Equal(0m, inserted!.TaxAmount);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ResolvesCusDecId_WhenParentAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecTaxSyncProcessor>();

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

        var row = new CusDecTaxSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "VAT",
        };

        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var inserted = await db.CusDecTaxes.FirstOrDefaultAsync(
            t => t.CusDecExternalSystemNumber == TestExternalId
              && t.ItemNumber == TestItemNumber
              && t.TaxRank == TestTaxRank);

        Assert.NotNull(inserted);
        Assert.Equal(parentId, inserted!.CusDecId);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ReconcilesOrphanedTax_WhenParentSyncsLater()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var taxProcessor = scope.ServiceProvider.GetRequiredService<CusDecTaxSyncProcessor>();
        var cusDecProcessor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecTaxSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "ORPHAN",
        };
        await taxProcessor.ProcessAsync(new[] { row }, CancellationToken.None);

        var orphaned = await db.CusDecTaxes.FirstOrDefaultAsync(
            t => t.CusDecExternalSystemNumber == TestExternalId
              && t.ItemNumber == TestItemNumber
              && t.TaxRank == TestTaxRank);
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

        var reconciled = await db.CusDecTaxes.FirstOrDefaultAsync(
            t => t.CusDecExternalSystemNumber == TestExternalId
              && t.ItemNumber == TestItemNumber
              && t.TaxRank == TestTaxRank);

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
        var processor = scope.ServiceProvider.GetRequiredService<CusDecTaxSyncProcessor>();

        await CleanupAsync(db);

        var first = new CusDecTaxSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "OLD",
            TaxAmount = 10.50m,
        };
        var second = new CusDecTaxSyncRow
        {
            CusDecExternalSystemNumber = TestExternalId,
            ItemNumber = TestItemNumber,
            TaxRank = TestTaxRank,
            TaxCode = "NEW",
            TaxAmount = 20.75m,
        };

        await processor.ProcessAsync(new[] { first, second }, CancellationToken.None);

        var rows = await db.CusDecTaxes
            .Where(t => t.CusDecExternalSystemNumber == TestExternalId
                     && t.ItemNumber == TestItemNumber
                     && t.TaxRank == TestTaxRank)
            .ToListAsync();

        Assert.Single(rows);
        Assert.Equal("NEW", rows[0].TaxCode);
        Assert.Equal(20.75m, rows[0].TaxAmount);

        await CleanupAsync(db);
    }
}