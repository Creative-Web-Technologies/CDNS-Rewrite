using System.Runtime.CompilerServices;
using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Sync;
using Cdns.Worker.Modes;
using Xunit;

namespace Cdns.Infrastructure.Tests.Sync;

/// <summary>
/// Returns the same CusDecs and child rows for every window: one child row per child step for each
/// number in <see cref="ChildNumbers"/>.
/// </summary>
internal sealed class ManyRowsAsycudaSyncService : IAsycudaSyncService
{
    public long[] CusDecNumbers { get; init; } = [];
    public long[] ChildNumbers { get; init; } = [];
    public bool SkipInItems { get; init; }
    public bool ThrowInItems { get; init; }

    private Task<SyncExtract<T>> Children<T>(Func<long, T> row) =>
        Task.FromResult(SyncExtract<T>.Clean(ChildNumbers.Select(row).ToList()));

    public Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow w, CancellationToken c) =>
        Task.FromResult(SyncExtract<CusDecSyncRow>.Clean(CusDecNumbers.Select(n => new CusDecSyncRow
        {
            CusDecExternalSystemNumber = n,
            CusDecNumber = $"LIMIT-{n}",
            CusDecType = "IM",
            GlobalIdentity = Guid.NewGuid(),
        }).ToList()));

    public async Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow w, CancellationToken c)
    {
        if (ThrowInItems)
        {
            throw new InvalidOperationException("item read failed");
        }

        var extract = await Children(n => new CusDecItemSyncRow
        {
            CusDecExternalSystemNumber = n,
            CusDecItemNumber = 1,
            GlobalIdentity = Guid.NewGuid(),
        });
        return SkipInItems ? extract with { SkippedCount = 1, SkippedKeys = new[] { "999999" } } : extract;
    }

    public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecContainerSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecContainerSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecContainerStatusSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecStatusSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecStatusSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecInspectStatusSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecTaxSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecInspectionSyncRow { CusDecExternalSystemNumber = n });
    public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow w, CancellationToken c) => Children(n => new CusDecInspectionSectionTabSyncRow { CusDecExternalSystemNumber = n });

    public async IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(
        int batchSize, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        throw new InvalidOperationException("Backfill must never read PaymentSummary.");
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }
}

/// <summary>The --limit-cusdecs filter on its own: no Oracle, no Postgres.</summary>
public class LimitedAsycudaSyncServiceTests
{
    private static readonly SyncWindow Window = new(
        new DateTime(2025, 12, 31, 18, 30, 0, DateTimeKind.Utc),
        new DateTime(2026, 1, 1, 18, 30, 0, DateTimeKind.Utc));

    private static ManyRowsAsycudaSyncService Fake() => new()
    {
        CusDecNumbers = [50, 10, 40, 20, 30],
        ChildNumbers = [40, 20, 99, 10, 20, 50], // 99 has no CusDec at all; 20 has two rows
    };

    /// <summary>Runs every step in SyncCycleRunner's order and returns the numbers each child step kept.</summary>
    private static async Task<(long[] CusDecs, List<long[]> Children)> ReadAllAsync(LimitedAsycudaSyncService s)
    {
        var ct = CancellationToken.None;
        var cusDecs = (await s.GetChangedCusDecsAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray();
        var children = new List<long[]>
        {
            (await s.GetChangedCusDecItemsAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecContainersAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedDispatchCusDecContainersAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecContainerStatusesAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecStatusesAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecExitNotesAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecInspectStatusesAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecTaxesAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecInspectionsAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
            (await s.GetChangedCusDecInspectionSectionTabsAsync(Window, ct)).Rows.Select(r => r.CusDecExternalSystemNumber).ToArray(),
        };
        return (cusDecs, children);
    }

    [Fact]
    public async Task KeepsTheLowestNCusDecs_AndOnlyTheirChildren_InEveryStep()
    {
        var limited = new LimitedAsycudaSyncService(Fake(), 2);

        var (cusDecs, children) = await ReadAllAsync(limited);

        Assert.Equal(new long[] { 10, 20 }, cusDecs); // ascending, whatever order Oracle gave
        Assert.Equal(10, children.Count);
        Assert.All(children, kept => Assert.Equal(new long[] { 20, 10, 20 }, kept));

        Assert.Equal(11, limited.Counts.Count);
        Assert.Equal(new LimitedStepCount(SyncStepNames.CusDec, 5, 2), limited.Counts[0]);
        Assert.All(limited.Counts.Skip(1), c => Assert.Equal((6, 3), (c.Extracted, c.Kept)));
    }

    [Fact]
    public async Task LimitLargerThanAvailable_KeepsEveryCusDecAndItsChildren()
    {
        var (cusDecs, children) = await ReadAllAsync(new LimitedAsycudaSyncService(Fake(), 1000));

        Assert.Equal(new long[] { 10, 20, 30, 40, 50 }, cusDecs);
        // Only 99, which belongs to no CusDec in the chunk, is dropped.
        Assert.All(children, kept => Assert.Equal(new long[] { 40, 20, 10, 20, 50 }, kept));
    }

    [Fact]
    public async Task SkippedRows_ArePassedThrough()
    {
        var limited = new LimitedAsycudaSyncService(
            new ManyRowsAsycudaSyncService { CusDecNumbers = [10], ChildNumbers = [10], SkipInItems = true }, 1);
        await limited.GetChangedCusDecsAsync(Window, CancellationToken.None);

        var items = await limited.GetChangedCusDecItemsAsync(Window, CancellationToken.None);

        Assert.Equal(1, items.SkippedCount);
        Assert.Equal(new[] { "999999" }, items.SkippedKeys);
    }

    [Fact]
    public async Task ChildStepBeforeCusDecStep_Throws()
    {
        var limited = new LimitedAsycudaSyncService(Fake(), 2);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => limited.GetChangedCusDecItemsAsync(Window, CancellationToken.None));
    }
}
