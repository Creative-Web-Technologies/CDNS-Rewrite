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

public class CusDecPaymentSummarySyncProcessorTests
{
    // Own TIN range. The function upper-cases TINs, so the prefix is upper-case.
    // This table has no external-id key, so cleanup matches on the prefix.
    private const string TinPrefix = "PSTEST";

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
        await db.CusDecPaymentSummaries
            .Where(p => p.DeclarantTinNumber!.StartsWith(TinPrefix)
                     || (p.DeclarantTinNumber == "" && p.ConsigneeTinNumber == ""))
            .ExecuteDeleteAsync();
    }

    [Fact]
    public async Task ProcessAsync_InsertsNewPair_WithAllThreeTotals()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecPaymentSummarySyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            new CusDecPaymentSummarySyncRow
            {
                DeclarantTinNumber = TinPrefix + "D1",
                ConsigneeTinNumber = TinPrefix + "C1",
                TotalCif = 1000.50m,
                TotalTaxPaid = 200m,
                InspectionRecoveries = 30m,
            },
        }, CancellationToken.None);

        var inserted = await db.CusDecPaymentSummaries.AsNoTracking()
            .SingleAsync(p => p.DeclarantTinNumber == TinPrefix + "D1" && p.ConsigneeTinNumber == TinPrefix + "C1");

        Assert.Equal(1000.50m, inserted.TotalCif);
        Assert.Equal(200m, inserted.TotalTaxPaid);
        Assert.Equal(30m, inserted.InspectionRecoveries);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_OverwritesAllTotals_WhenPairAlreadyExists()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecPaymentSummarySyncProcessor>();

        await CleanupAsync(db);

        var first = new CusDecPaymentSummarySyncRow
        {
            DeclarantTinNumber = TinPrefix + "D1",
            ConsigneeTinNumber = TinPrefix + "C1",
            TotalCif = 1000.50m,
            TotalTaxPaid = 200m,
            InspectionRecoveries = 30m,
        };
        await processor.ProcessAsync(new[] { first }, CancellationToken.None);

        // A later recompute replaces all three totals, including a drop to zero.
        var second = new CusDecPaymentSummarySyncRow
        {
            DeclarantTinNumber = TinPrefix + "D1",
            ConsigneeTinNumber = TinPrefix + "C1",
            TotalCif = 1500m,
            TotalTaxPaid = 250m,
            InspectionRecoveries = 0m,
        };
        await processor.ProcessAsync(new[] { second }, CancellationToken.None);

        var rows = await db.CusDecPaymentSummaries.AsNoTracking()
            .Where(p => p.DeclarantTinNumber == TinPrefix + "D1" && p.ConsigneeTinNumber == TinPrefix + "C1")
            .ToListAsync();

        Assert.Single(rows);
        Assert.Equal(1500m, rows[0].TotalCif);
        Assert.Equal(250m, rows[0].TotalTaxPaid);
        Assert.Equal(0m, rows[0].InspectionRecoveries);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_StoresEmptyString_AndDoesNotDuplicate_WhenTinsAreNull()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecPaymentSummarySyncProcessor>();

        await CleanupAsync(db);

        var row = new CusDecPaymentSummarySyncRow
        {
            DeclarantTinNumber = null,
            ConsigneeTinNumber = null,
            TotalCif = 7m,
        };

        // Run twice: without the NULL -> '' coercion the unique index would let this duplicate.
        await processor.ProcessAsync(new[] { row }, CancellationToken.None);
        await processor.ProcessAsync(new[] { row }, CancellationToken.None);

        var rows = await db.CusDecPaymentSummaries.AsNoTracking()
            .Where(p => p.DeclarantTinNumber == "" && p.ConsigneeTinNumber == "")
            .ToListAsync();

        Assert.Single(rows);
        Assert.Equal(7m, rows[0].TotalCif);
        Assert.Equal(0m, rows[0].TotalTaxPaid);
        Assert.Equal(0m, rows[0].InspectionRecoveries);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_SumsCaseAndTrailingSpaceVariants_IntoOnePair()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecPaymentSummarySyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            new CusDecPaymentSummarySyncRow
            {
                DeclarantTinNumber = TinPrefix.ToLowerInvariant() + "d2",
                ConsigneeTinNumber = TinPrefix.ToLowerInvariant() + "c2",
                TotalCif = 100m,
            },
            new CusDecPaymentSummarySyncRow
            {
                DeclarantTinNumber = TinPrefix + "D2 ",
                ConsigneeTinNumber = TinPrefix + "C2",
                TotalCif = 50m,
            },
        }, CancellationToken.None);

        var rows = await db.CusDecPaymentSummaries.AsNoTracking()
            .Where(p => p.DeclarantTinNumber!.StartsWith(TinPrefix + "D2"))
            .ToListAsync();

        Assert.Single(rows);
        Assert.Equal(TinPrefix + "D2", rows[0].DeclarantTinNumber);
        Assert.Equal(TinPrefix + "C2", rows[0].ConsigneeTinNumber);
        Assert.Equal(150m, rows[0].TotalCif);

        await CleanupAsync(db);
    }

    [Fact]
    public async Task ProcessAsync_KeepsLatestRow_WhenIdenticalPairRepeatsInSameBatch()
    {
        using var provider = BuildServices();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CdnsDbContext>();
        var processor = scope.ServiceProvider.GetRequiredService<CusDecPaymentSummarySyncProcessor>();

        await CleanupAsync(db);

        await processor.ProcessAsync(new[]
        {
            new CusDecPaymentSummarySyncRow
            {
                DeclarantTinNumber = TinPrefix + "D3",
                ConsigneeTinNumber = TinPrefix + "C3",
                TotalCif = 10m,
            },
            new CusDecPaymentSummarySyncRow
            {
                DeclarantTinNumber = TinPrefix + "D3",
                ConsigneeTinNumber = TinPrefix + "C3",
                TotalCif = 99m,
            },
        }, CancellationToken.None);

        var rows = await db.CusDecPaymentSummaries.AsNoTracking()
            .Where(p => p.DeclarantTinNumber == TinPrefix + "D3")
            .ToListAsync();

        Assert.Single(rows);
        Assert.Equal(99m, rows[0].TotalCif);

        await CleanupAsync(db);
    }
}