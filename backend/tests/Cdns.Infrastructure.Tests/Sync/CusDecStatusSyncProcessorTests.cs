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

public class CusDecStatusSyncProcessorTests
{
    // Own range, distinct from CusDec (777777777), CusDecItem (888888888),
    // CusDecContainer/CusDecContainerStatus (999999999), CusDecInspection (666666666),
    // CusDecTax (555555555), CusDecInspectionSectionTab (444444444) and
    // CusDecInspectStatus (222222222).
    private const long TestCusDecExternalId = 333333333L;
    private const long TestExternalSystemNumber = 1L;
    private const int TestStatusNumber = 1;
    private const string TestTableName = "TEST_TABLE";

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
        await db.CusDecStatuses
            .Where(s => s.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ExecuteDeleteAsync();
        await db.CusDecs
            .Where(c => c.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ExecuteDeleteAsync();
    }

    private static CusDecStatusSyncRow NewRow(string status, string? description = null, DateTime? statusDateTime = null) => new()
    {
        ExternalSystemNumber = TestExternalSystemNumber,
        CusDecStatusNumber = TestStatusNumber,
        CusDecExternalSystemNumber = TestCusDecExternalId,
        TableName = TestTableName,
        Status = status,
        Description = description,
        StatusDateTime = statusDateTime,
    };

    private static IQueryable<Cdns.Domain.Entities.CusdecTables.CusDecStatus> ForTestKey(CdnsDbContext db) =>
        db.CusDecStatuses.AsNoTracking().Where(s =>
            s.ExternalSystemNumber == TestExternalSystemNumber
            && s.CusDecStatusNumber == TestStatusNumber
            && s.CusDecExternalSystemNumber == TestCusDecExternalId
            && s.TableName == TestTableName);

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDecStatus_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecStatusSyncProcessor>();

        await CleanupAsync(db);

        var when = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        await processor.ProcessAsync(new[] { NewRow("Registered", "d1", when) }, CancellationToken.None);

        var inserted = await ForTestKey(db).SingleAsync();
        Assert.Equal("Registered", inserted.Status);
        Assert.Equal("d1", inserted.Description);
        Assert.Equal(when, inserted.StatusDateTime!.Value.ToUniversalTime());

        // No parent exists yet: both parent links stay null.
        Assert.Null(inserted.CusDecId);
        Assert.Null(inserted.CusDecGlobalIdentity);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesStatusDescriptionAndDate_WhenRowAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecStatusSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            NewRow("Registered", "old", new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc)),
        }, CancellationToken.None);

        var later = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        await processor.ProcessAsync(new[] { NewRow("Assessed", "new", later) }, CancellationToken.None);

        var updated = await ForTestKey(db).SingleAsync();
        Assert.Equal("Assessed", updated.Status);
        Assert.Equal("new", updated.Description);
        Assert.Equal(later, updated.StatusDateTime!.Value.ToUniversalTime());

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ResolvesCusDecIdAndGlobalIdentity_WhenParentAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecStatusSyncProcessor>();

        await CleanupAsync(db);

        var globalIdentity = Guid.NewGuid();
        db.CusDecs.Add(new Cdns.Domain.Entities.CusdecTables.CusDec
        {
            CusDecExternalSystemNumber = TestCusDecExternalId,
            GlobalIdentity = globalIdentity,
            LastSyncDateTime = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var parentId = await db.CusDecs
            .Where(c => c.CusDecExternalSystemNumber == TestCusDecExternalId)
            .Select(c => c.CusDecId)
            .FirstAsync();

        await processor.ProcessAsync(new[] { NewRow("Registered") }, CancellationToken.None);

        var inserted = await ForTestKey(db).SingleAsync();
        Assert.Equal(parentId, inserted.CusDecId);
        Assert.Equal<Guid?>(globalIdentity, inserted.CusDecGlobalIdentity);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ReconcilesOrphanedStatus_WhenParentSyncsLater()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var statusProcessor = scope.ServiceProvider.GetRequiredService<CusDecStatusSyncProcessor>();
        var cusDecProcessor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        await CleanupAsync(db);

        await statusProcessor.ProcessAsync(new[] { NewRow("Orphan") }, CancellationToken.None);

        var orphaned = await ForTestKey(db).SingleAsync();
        Assert.Null(orphaned.CusDecId);

        var globalIdentity = Guid.NewGuid();
        await cusDecProcessor.ProcessAsync(new[]
        {
            new CusDecSyncRow
            {
                CusDecExternalSystemNumber = TestCusDecExternalId,
                GlobalIdentity = globalIdentity,
            },
        }, CancellationToken.None);

        var parent = await db.CusDecs.AsNoTracking()
            .FirstAsync(c => c.CusDecExternalSystemNumber == TestCusDecExternalId);
        var reconciled = await ForTestKey(db).SingleAsync();

        Assert.Equal(parent.CusDecId, reconciled.CusDecId);
        Assert.Equal<Guid?>(globalIdentity, reconciled.CusDecGlobalIdentity);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_KeepsLatestRow_WhenDuplicateKeysInSameBatch()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecStatusSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[] { NewRow("First"), NewRow("Second") }, CancellationToken.None);

        var rows = await ForTestKey(db).ToListAsync();
        Assert.Single(rows);
        Assert.Equal("Second", rows[0].Status);

        await CleanupAsync(db);
    }
}