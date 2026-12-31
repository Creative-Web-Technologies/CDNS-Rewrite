using Cdns.Application.DTOs.Sync;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Sync;
using Cdns.Worker.Modes;
using Xunit;

namespace Cdns.Infrastructure.Tests.Sync;

/// <summary>--only, --step-timeout-seconds and page progress in smoke mode. No Oracle, no Postgres.</summary>
public class SmokeOnlyAndTimeoutTests
{
    [Theory]
    [InlineData("CusDecInspection", "CusDecInspection")]
    [InlineData("cusdecinspectionsectiontab", "CusDecInspectionSectionTab")]
    [InlineData("PAYMENTSUMMARY", "PaymentSummary")]
    [InlineData("cusdeccontainer (dispatch)", "CusDecContainer (dispatch)")]
    public void Parse_Only_IsCaseInsensitive_AndCanonicalised(string given, string expected)
    {
        var cl = WorkerCommandLine.Parse(new[] { "--smoke", "--only", given });

        Assert.Null(cl.Error);
        Assert.Equal(expected, cl.Smoke!.Only);
    }

    [Fact]
    public void Parse_Only_UnknownName_IsErrorListingValidNames()
    {
        var cl = WorkerCommandLine.Parse(new[] { "--smoke", "--only", "Nope" });

        Assert.NotNull(cl.Error);
        Assert.Contains("CusDecInspection", cl.Error);
        Assert.Contains("PaymentSummary", cl.Error);
    }

    [Fact]
    public void Parse_Only_MissingValue_IsError() =>
        Assert.NotNull(WorkerCommandLine.Parse(new[] { "--smoke", "--only" }).Error);

    [Fact]
    public void Parse_WithoutOnly_RunsEverything()
    {
        var cl = WorkerCommandLine.Parse(new[] { "--smoke" });

        Assert.Null(cl.Smoke!.Only);
        Assert.Null(cl.Smoke.StepTimeoutSeconds);
    }

    [Theory]
    [InlineData("30", 30)]
    [InlineData("1", 1)]
    public void Parse_StepTimeout_Valid(string text, int expected) =>
        Assert.Equal(expected, WorkerCommandLine.Parse(new[] { "--smoke", "--step-timeout-seconds", text }).Smoke!.StepTimeoutSeconds);

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("1.5")]
    public void Parse_StepTimeout_Invalid(string text) =>
        Assert.NotNull(WorkerCommandLine.Parse(new[] { "--smoke", "--step-timeout-seconds", text }).Error);

    [Fact]
    public void Parse_OnlyAndTimeout_WorkTogetherWithHours()
    {
        var cl = WorkerCommandLine.Parse(new[] { "--smoke", "--hours", "6", "--only", "CusDecTax", "--step-timeout-seconds", "10" });

        Assert.Null(cl.Error);
        Assert.Equal(new SmokeArgs(6, "CusDecTax", 10), cl.Smoke);
    }

    [Fact]
    public async Task Only_RunsJustThatStep()
    {
        var fake = new FakeService();
        var output = new StringWriter();

        var code = await new SmokeRunner(fake, output).RunAsync(
            new SmokeArgs(1, SyncStepNames.CusDecInspection), DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(0, code);
        Assert.Equal(new[] { SyncStepNames.CusDecInspection }, fake.Called);
        Assert.Contains("CusDecInspection | rows=0", output.ToString());
        Assert.Contains("1 steps", output.ToString());
    }

    [Fact]
    public async Task Only_PaymentSummary_RunsJustPaymentSummary()
    {
        var fake = new FakeService();

        await new SmokeRunner(fake, new StringWriter()).RunAsync(
            new SmokeArgs(1, SmokeSteps.PaymentSummary), DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(new[] { "PaymentSummary" }, fake.Called);
    }

    [Fact]
    public async Task WithoutOnly_RunsAllTwelveSteps()
    {
        var fake = new FakeService();

        await new SmokeRunner(fake, new StringWriter()).RunAsync(new SmokeArgs(1), DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(12, fake.Called.Count);
    }

    [Fact]
    public async Task Timeout_PrintsTimedOut_ContinuesToNextStep_AndFails()
    {
        var fake = new FakeService { HangOn = SyncStepNames.CusDecItem };
        var output = new StringWriter();

        var code = await new SmokeRunner(fake, output).RunAsync(
            new SmokeArgs(1, null, 1), DateTime.UtcNow, CancellationToken.None);

        var text = output.ToString();
        Assert.Equal(1, code);
        Assert.Contains("CusDecItem | TIMED OUT after 1s", text);
        Assert.Contains("CusDecContainer | rows=0", text); // the next step still ran
        Assert.Contains("1 threw", text);
    }

    [Fact]
    public async Task Timeout_CancelsTheHungStepsToken()
    {
        var fake = new FakeService { HangOn = SyncStepNames.CusDec };

        await new SmokeRunner(fake, new StringWriter()).RunAsync(
            new SmokeArgs(1, SyncStepNames.CusDec, 1), DateTime.UtcNow, CancellationToken.None);

        Assert.True(await Task.WhenAny(fake.HangCancelled.Task, Task.Delay(2000)) == fake.HangCancelled.Task);
    }

    [Fact]
    public async Task PageProgress_IsPrintedWhileTheStepRuns()
    {
        var fake = new FakeService { ReportPages = true };
        var output = new StringWriter();

        await new SmokeRunner(fake, output).RunAsync(
            new SmokeArgs(1, SyncStepNames.CusDecTax), DateTime.UtcNow, CancellationToken.None);

        var text = output.ToString();
        Assert.Contains("[CusDecTax] page 1 started", text);
        Assert.Contains("[CusDecTax] page 1: 5 rows, 0.25s", text);
    }

    [Fact]
    public void FormatLine_TimedOut()
    {
        var line = SmokeReport.FormatLine(new SmokeStepResult(
            "CusDecInspection", 0, 0, Array.Empty<string>(), TimeSpan.FromSeconds(60), null,
            new TimeoutException(), null, 0, TimeSpan.FromSeconds(60)));

        Assert.Equal("CusDecInspection | TIMED OUT after 60s", line);
    }

    private sealed class FakeService : IAsycudaSyncService
    {
        public List<string> Called { get; } = new();
        public string? HangOn { get; init; }
        public bool ReportPages { get; init; }
        public TaskCompletionSource HangCancelled { get; } = new();

        private async Task<SyncExtract<T>> Run<T>(string step, CancellationToken ct)
        {
            Called.Add(step);
            if (ReportPages)
            {
                SyncPageProgress.Started(step, 1);
                SyncPageProgress.Completed(step, 1, 5, TimeSpan.FromMilliseconds(250));
            }

            if (step == HangOn)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    HangCancelled.TrySetResult();
                    throw;
                }
            }

            return SyncExtract<T>.Empty;
        }

        public Task<SyncExtract<CusDecSyncRow>> GetChangedCusDecsAsync(SyncWindow w, CancellationToken ct) => Run<CusDecSyncRow>(SyncStepNames.CusDec, ct);
        public Task<SyncExtract<CusDecItemSyncRow>> GetChangedCusDecItemsAsync(SyncWindow w, CancellationToken ct) => Run<CusDecItemSyncRow>(SyncStepNames.CusDecItem, ct);
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedCusDecContainersAsync(SyncWindow w, CancellationToken ct) => Run<CusDecContainerSyncRow>(SyncStepNames.CusDecContainer, ct);
        public Task<SyncExtract<CusDecContainerSyncRow>> GetChangedDispatchCusDecContainersAsync(SyncWindow w, CancellationToken ct) => Run<CusDecContainerSyncRow>(SyncStepNames.CusDecContainerDispatch, ct);
        public Task<SyncExtract<CusDecContainerStatusSyncRow>> GetChangedCusDecContainerStatusesAsync(SyncWindow w, CancellationToken ct) => Run<CusDecContainerStatusSyncRow>(SyncStepNames.CusDecContainerStatus, ct);
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecStatusesAsync(SyncWindow w, CancellationToken ct) => Run<CusDecStatusSyncRow>(SyncStepNames.CusDecStatus, ct);
        public Task<SyncExtract<CusDecStatusSyncRow>> GetChangedCusDecExitNotesAsync(SyncWindow w, CancellationToken ct) => Run<CusDecStatusSyncRow>(SyncStepNames.CusDecStatusExitNotes, ct);
        public Task<SyncExtract<CusDecInspectStatusSyncRow>> GetChangedCusDecInspectStatusesAsync(SyncWindow w, CancellationToken ct) => Run<CusDecInspectStatusSyncRow>(SyncStepNames.CusDecInspectStatus, ct);
        public Task<SyncExtract<CusDecTaxSyncRow>> GetChangedCusDecTaxesAsync(SyncWindow w, CancellationToken ct) => Run<CusDecTaxSyncRow>(SyncStepNames.CusDecTax, ct);
        public Task<SyncExtract<CusDecInspectionSyncRow>> GetChangedCusDecInspectionsAsync(SyncWindow w, CancellationToken ct) => Run<CusDecInspectionSyncRow>(SyncStepNames.CusDecInspection, ct);
        public Task<SyncExtract<CusDecInspectionSectionTabSyncRow>> GetChangedCusDecInspectionSectionTabsAsync(SyncWindow w, CancellationToken ct) => Run<CusDecInspectionSectionTabSyncRow>(SyncStepNames.CusDecInspectionSectionTab, ct);

        public async IAsyncEnumerable<IReadOnlyList<CusDecPaymentSummarySyncRow>> ReadPaymentSummaryBatchesAsync(
            int batchSize, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Called.Add("PaymentSummary");
            await Task.CompletedTask;
            yield break;
        }
    }
}
