using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure.ExternalServices;
using Xunit;

namespace Cdns.Infrastructure.Tests.Sync;

// Pure unit tests (no database, no Oracle) for the rule that a PaymentSummary batch is never
// split between two consecutive rows whose normalised TIN pair is equal.
public class PaymentSummaryBatcherTests
{
    private static CusDecPaymentSummarySyncRow Row(string? declarant, string? consignee, decimal cif = 1m) => new()
    {
        DeclarantTinNumber = declarant,
        ConsigneeTinNumber = consignee,
        TotalCif = cif,
    };

    private static void AssertNoEqualPairAcrossBoundaries(IReadOnlyList<IReadOnlyList<CusDecPaymentSummarySyncRow>> batches)
    {
        for (var i = 1; i < batches.Count; i++)
        {
            Assert.False(
                PaymentSummaryBatcher.HaveSameNormalisedPair(batches[i - 1][^1], batches[i][0]),
                $"Batch {i - 1} and batch {i} split one normalised TIN pair.");
        }
    }

    [Fact]
    public void Split_CutsAtBatchSize_WhenEveryPairDiffers()
    {
        var rows = Enumerable.Range(1, 5).Select(i => Row("D" + i, "C" + i)).ToList();

        var batches = PaymentSummaryBatcher.Split(rows, batchSize: 2).ToList();

        Assert.Equal(new[] { 2, 2, 1 }, batches.Select(b => b.Count));
        Assert.Equal(rows, batches.SelectMany(b => b)); // every row once, order kept
    }

    [Fact]
    public void Split_ExtendsTheBatch_UntilTheNormalisedPairChanges()
    {
        // "B"/"b "/"B  " are one trader for sync_cus_dec_payment_summary (upper(rtrim(..))).
        var rows = new List<CusDecPaymentSummarySyncRow>
        {
            Row("A", "X"),
            Row("B", "Y"),
            Row("b ", "y"),
            Row("B  ", "Y "),
            Row("C", "Z"),
        };

        var batches = PaymentSummaryBatcher.Split(rows, batchSize: 2).ToList();

        Assert.Equal(2, batches.Count);
        Assert.Equal(new[] { "A", "B", "b ", "B  " }, batches[0].Select(r => r.DeclarantTinNumber));
        Assert.Equal(new[] { "C" }, batches[1].Select(r => r.DeclarantTinNumber));
        Assert.Equal(rows, batches.SelectMany(b => b));
        AssertNoEqualPairAcrossBoundaries(batches);
    }

    [Fact]
    public void Split_TreatsNullEmptyAndBlankTinsAsTheSamePair()
    {
        // The SQL function turns NULL into '' and rtrim turns blanks into '', so these are one pair.
        var rows = new List<CusDecPaymentSummarySyncRow>
        {
            Row("D1", null),
            Row("D1", ""),
            Row("d1 ", "   "),
            Row(null, "C2"),
        };

        var batches = PaymentSummaryBatcher.Split(rows, batchSize: 1).ToList();

        Assert.Equal(new[] { 3, 1 }, batches.Select(b => b.Count));
        AssertNoEqualPairAcrossBoundaries(batches);
    }

    [Fact]
    public void Split_KeepsPairsApart_WhenOnlyTheConsigneeDiffers()
    {
        var rows = new List<CusDecPaymentSummarySyncRow> { Row("D", "C1"), Row("D", "C2") };

        var batches = PaymentSummaryBatcher.Split(rows, batchSize: 1).ToList();

        Assert.Equal(new[] { 1, 1 }, batches.Select(b => b.Count));
    }

    [Fact]
    public void Split_DoesNotTreatTrailingTabsAsSpaces()
    {
        // Postgres rtrim(x) and Oracle RTRIM(x) remove spaces only, so "A\t" is a different pair.
        var rows = new List<CusDecPaymentSummarySyncRow> { Row("A", "X"), Row("A\t", "X") };

        var batches = PaymentSummaryBatcher.Split(rows, batchSize: 1).ToList();

        Assert.Equal(new[] { 1, 1 }, batches.Select(b => b.Count));
    }

    [Fact]
    public void Split_YieldsNothing_ForNoRows()
    {
        Assert.Empty(PaymentSummaryBatcher.Split(Array.Empty<CusDecPaymentSummarySyncRow>(), batchSize: 5000));
    }

    [Fact]
    public void Add_ReturnsTheCompletedBatch_OnlyWhenTheNextRowStartsANewPair()
    {
        var batcher = new PaymentSummaryBatcher(batchSize: 1);

        Assert.Null(batcher.Add(Row("A", "X")));       // first row: nothing complete yet
        Assert.Null(batcher.Add(Row("a ", "x")));      // same pair: batch grows past batchSize
        var completed = batcher.Add(Row("B", "Y"));    // new pair: the A batch is complete

        Assert.NotNull(completed);
        Assert.Equal(new[] { "A", "a " }, completed!.Select(r => r.DeclarantTinNumber));
        Assert.Equal(new[] { "B" }, batcher.Flush()!.Select(r => r.DeclarantTinNumber));
        Assert.Null(batcher.Flush());
    }

    [Fact]
    public void Constructor_Throws_WhenBatchSizeIsLessThanOne()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PaymentSummaryBatcher(0));
    }
}
