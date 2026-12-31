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

public class CusDecInspectStatusSyncProcessorTests
{
    // Own range (see CusDecStatusSyncProcessorTests for the others).
    private const long TestCusDecExternalId = 222222222L;
    private const long TestExternalSystemNumber = 1L;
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
        await db.CusDecInspectStatuses
            .Where(s => s.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ExecuteDeleteAsync();
        await db.CusDecs
            .Where(c => c.CusDecExternalSystemNumber == TestCusDecExternalId)
            .ExecuteDeleteAsync();
    }

    private static CusDecInspectStatusSyncRow NewRow(
        string status, string? description = null, int? statusNumber = null, DateTime? statusDateTime = null) => new()
    {
        ExternalSystemNumber = TestExternalSystemNumber,
        CusDecExternalSystemNumber = TestCusDecExternalId,
        TableName = TestTableName,
        Status = status,
        CusDecStatusNumber = statusNumber,
        Description = description,
        StatusDateTime = statusDateTime,
    };

    private static IQueryable<Cdns.Domain.Entities.CusdecTables.CusDecInspectStatus> ForTestDeclaration(CdnsDbContext db) =>
        db.CusDecInspectStatuses.AsNoTracking().Where(s =>
            s.ExternalSystemNumber == TestExternalSystemNumber
            && s.CusDecExternalSystemNumber == TestCusDecExternalId
            && s.TableName == TestTableName);

    [Fact]
    public async Task ProcessAsync_InsertsNewCusDecInspectStatus_WhenNoneExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectStatusSyncProcessor>();

        await CleanupAsync(db);

        var when = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        await processor.ProcessAsync(new[] { NewRow("A/E", "d1", 5, when) }, CancellationToken.None);

        var inserted = await ForTestDeclaration(db).SingleAsync();
        Assert.Equal("A/E", inserted.Status);
        Assert.Equal("d1", inserted.Description);
        Assert.Equal(5, inserted.CusDecStatusNumber);
        Assert.Equal(when, inserted.StatusDateTime!.Value.ToUniversalTime());
        Assert.Null(inserted.CusDecId);
        Assert.Null(inserted.CusDecGlobalIdentity);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_UpdatesDescriptionAndDate_ButKeepsStatusNumber_WhenRowAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectStatusSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            NewRow("A/E", "old", 5, new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc)),
        }, CancellationToken.None);

        var later = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        await processor.ProcessAsync(new[] { NewRow("A/E", "new", 99, later) }, CancellationToken.None);

        var updated = await ForTestDeclaration(db).SingleAsync();
        Assert.Equal("new", updated.Description);
        Assert.Equal(later, updated.StatusDateTime!.Value.ToUniversalTime());
        // Legacy parity: the status number is set on insert and never updated on a match.
        Assert.Equal(5, updated.CusDecStatusNumber);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_StoresOneRowPerDistinctStatus_ForTheSameDeclaration()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectStatusSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[] { NewRow("A/E"), NewRow("Appraised") }, CancellationToken.None);
        // Re-sending an existing status must not add a row.
        await processor.ProcessAsync(new[] { NewRow("A/E", "again") }, CancellationToken.None);

        var rows = await ForTestDeclaration(db).OrderBy(s => s.Status).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "A/E", "Appraised" }, rows.Select(r => r.Status).ToArray());

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ResolvesCusDecIdAndGlobalIdentity_WhenParentAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectStatusSyncProcessor>();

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

        await processor.ProcessAsync(new[] { NewRow("Paid") }, CancellationToken.None);

        var inserted = await ForTestDeclaration(db).SingleAsync();
        Assert.Equal(parentId, inserted.CusDecId);
        Assert.Equal<Guid?>(globalIdentity, inserted.CusDecGlobalIdentity);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_ReconcilesOrphanedInspectStatus_WhenParentSyncsLater()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var statusProcessor = scope.ServiceProvider.GetRequiredService<CusDecInspectStatusSyncProcessor>();
        var cusDecProcessor = scope.ServiceProvider.GetRequiredService<CusDecSyncProcessor>();

        await CleanupAsync(db);

        await statusProcessor.ProcessAsync(new[] { NewRow("Orphan") }, CancellationToken.None);

        var orphaned = await ForTestDeclaration(db).SingleAsync();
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
        var reconciled = await ForTestDeclaration(db).SingleAsync();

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
        var processor = scope.ServiceProvider.GetRequiredService<CusDecInspectStatusSyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            NewRow("A/E", "First"),
            NewRow("A/E", "Second"),
        }, CancellationToken.None);

        var rows = await ForTestDeclaration(db).ToListAsync();
        Assert.Single(rows);
        Assert.Equal("Second", rows[0].Description);

        await CleanupAsync(db);
    }
}