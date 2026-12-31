using Cdns.Application.Interfaces;
using Cdns.Worker.Modes;
using Xunit;

namespace Cdns.Infrastructure.Tests.Sync;

/// <summary>
/// Argument parsing and smoke-report formatting for the worker's --smoke and --backfill modes.
/// Pure unit tests: no Oracle, no Postgres.
/// </summary>
public class WorkerModesTests
{
    [Fact]
    public void Parse_NoModeFlag_IsServiceMode_AndLeavesOtherArgsAlone()
    {
        var cl = WorkerCommandLine.Parse(new[] { "--environment", "Development" });

        Assert.Null(cl.Error);
        Assert.Equal(WorkerMode.Service, cl.Mode);
    }

    [Fact]
    public void Parse_Smoke_DefaultsToTwoHours()
    {
        var cl = WorkerCommandLine.Parse(new[] { "--smoke" });

        Assert.Null(cl.Error);
        Assert.Equal(WorkerMode.Smoke, cl.Mode);
        Assert.Equal(2, cl.Smoke!.Hours);
    }

    [Theory]
    [InlineData("6", 6)]
    [InlineData("0.5", 0.5)]
    public void Parse_Smoke_ReadsHours(string hours, double expected)
    {
        var cl = WorkerCommandLine.Parse(new[] { "--smoke", "--hours", hours });

        Assert.Null(cl.Error);
        Assert.Equal(expected, cl.Smoke!.Hours);
    }

    [Theory]
    [InlineData("--smoke", "--hours")]
    [InlineData("--smoke", "--hours", "0")]
    [InlineData("--smoke", "--hours", "-1")]
    [InlineData("--smoke", "--hours", "abc")]
    [InlineData("--smoke", "--hour", "2")]
    [InlineData("--smoke", "--yes")]
    [InlineData("--smoke", "--hours", "1", "--hours", "2")]
    [InlineData("--smoke", "--backfill", "--from", "2026-01-01")]
    public void Parse_Smoke_RejectsBadArguments(params string[] args)
    {
        var cl = WorkerCommandLine.Parse(args);

        Assert.NotNull(cl.Error);
    }

    [Fact]
    public void Parse_Backfill_Defaults()
    {
        var cl = WorkerCommandLine.Parse(new[] { "--backfill", "--from", "2026-01-01" });

        Assert.Null(cl.Error);
        Assert.Equal(WorkerMode.Backfill, cl.Mode);
        Assert.Equal(new BackfillArgs(new DateOnly(2026, 1, 1), null, 24, false), cl.Backfill);
    }

    [Fact]
    public void Parse_Backfill_AllOptions_AnyOrder()
    {
        var cl = WorkerCommandLine.Parse(new[]
        {
            "--yes", "--chunk-hours", "6", "--to", "2026-02-01", "--backfill", "--from", "2026-01-01",
        });

        Assert.Null(cl.Error);
        Assert.Equal(new BackfillArgs(new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), 6, true), cl.Backfill);
    }

    [Fact]
    public void Parse_Backfill_LimitCusDecs()
    {
        var cl = WorkerCommandLine.Parse(new[] { "--backfill", "--limit-cusdecs", "50", "--from", "2026-01-01" });

        Assert.Null(cl.Error);
        Assert.Equal(50, cl.Backfill!.LimitCusDecs);
    }

    [Theory]
    [InlineData("--backfill", "--from", "2026-01-01", "--limit-cusdecs")]
    [InlineData("--backfill", "--from", "2026-01-01", "--limit-cusdecs", "0")]
    [InlineData("--backfill", "--from", "2026-01-01", "--limit-cusdecs", "-1")]
    [InlineData("--backfill", "--from", "2026-01-01", "--limit-cusdecs", "1.5")]
    [InlineData("--backfill", "--from", "2026-01-01", "--limit-cusdecs", "5", "--limit-cusdecs", "6")]
    [InlineData("--smoke", "--limit-cusdecs", "5")]
    public void Parse_LimitCusDecs_RejectsBadArguments(params string[] args)
    {
        var cl = WorkerCommandLine.Parse(args);

        Assert.NotNull(cl.Error);
    }

    [Theory]
    [InlineData("--backfill")]
    [InlineData("--backfill", "--from")]
    [InlineData("--backfill", "--from", "01/01/2026")]
    [InlineData("--backfill", "--from", "2026-1-1")]
    [InlineData("--backfill", "--from", "2026-01-01", "--to", "2026-01-01")]
    [InlineData("--backfill", "--from", "2026-01-02", "--to", "2026-01-01")]
    [InlineData("--backfill", "--from", "2026-01-01", "--chunk-hours", "0")]
    [InlineData("--backfill", "--from", "2026-01-01", "--chunk-hours", "1.5")]
    [InlineData("--backfill", "--from", "2026-01-01", "--chunk-hour", "6")]
    [InlineData("--backfill", "--from", "2026-01-01", "--ye")]
    [InlineData("--backfill", "--from", "2026-01-01", "--from", "2026-01-02")]
    [InlineData("--backfill", "--from", "2026-01-01", "--hours", "2")]
    public void Parse_Backfill_RejectsBadArguments(params string[] args)
    {
        var cl = WorkerCommandLine.Parse(args);

        Assert.NotNull(cl.Error);
    }

    [Fact]
    public void FormatLine_Success_ShowsCountsElapsedAndFirstRow()
    {
        var line = SmokeReport.FormatLine(new SmokeStepResult(
            "CusDec", 12, 0, Array.Empty<string>(), TimeSpan.FromMilliseconds(1234), "{\"A\":1}", null));

        Assert.Equal("CusDec | rows=12 | skipped=0 | 1.23s | first={\"A\":1}", line);
    }

    [Fact]
    public void FormatLine_NoRows_SaysNone()
    {
        var line = SmokeReport.FormatLine(new SmokeStepResult(
            "CusDecTax", 0, 0, Array.Empty<string>(), TimeSpan.FromSeconds(2), null, null));

        Assert.Equal("CusDecTax | rows=0 | skipped=0 | 2.00s | first=(none)", line);
    }

    [Fact]
    public void FormatLine_Skipped_ShowsAtMostFiveKeys()
    {
        var keys = new[] { "1", "2", "3", "4", "5", "6", "7" };
        var line = SmokeReport.FormatLine(new SmokeStepResult(
            "CusDecItem", 3, 9, keys, TimeSpan.FromSeconds(1), "{}", null));

        Assert.Equal("CusDecItem | rows=3 | skipped=9 (keys: 1, 2, 3, 4, 5, ...) | 1.00s | first={}", line);
    }

    [Fact]
    public void FormatLine_Skipped_FewKeys_NoEllipsis()
    {
        var line = SmokeReport.FormatLine(new SmokeStepResult(
            "CusDecItem", 3, 2, new[] { "11", "22" }, TimeSpan.FromSeconds(1), "{}", null));

        Assert.Contains("skipped=2 (keys: 11, 22) |", line);
    }

    [Fact]
    public void FormatLine_Error_PrintsException()
    {
        var line = SmokeReport.FormatLine(new SmokeStepResult(
            "CusDecInspection", 0, 0, Array.Empty<string>(), TimeSpan.FromSeconds(3),
            null, new InvalidOperationException("ORA-00904: invalid identifier")));

        Assert.StartsWith("CusDecInspection | FAILED | 3.00s | System.InvalidOperationException", line);
        Assert.Contains("ORA-00904: invalid identifier", line);
    }

    [Fact]
    public void ExitCode_ZeroOnlyWhenNothingThrewAndNothingSkipped()
    {
        var ok = new SmokeStepResult("A", 1, 0, Array.Empty<string>(), TimeSpan.Zero, "{}", null);
        var skipped = ok with { SkippedCount = 1, SkippedKeys = new[] { "9" } };
        var threw = ok with { Error = new Exception("x") };

        Assert.Equal(0, SmokeReport.ExitCode(new[] { ok, ok }));
        Assert.Equal(1, SmokeReport.ExitCode(new[] { ok, skipped }));
        Assert.Equal(1, SmokeReport.ExitCode(new[] { threw, ok }));
        Assert.StartsWith("Smoke test PASSED: 2 steps", SmokeReport.FormatSummary(new[] { ok, ok }));
        Assert.StartsWith("Smoke test FAILED: 3 steps, 1 threw, 1 skipped rows", SmokeReport.FormatSummary(new[] { ok, skipped, threw }));
    }

    [Fact]
    public void SerializeFirst_UsesProcessorJsonNames()
    {
        var json = SmokeReport.SerializeFirst(new[]
        {
            new Cdns.Application.DTOs.Sync.CusDecSyncRow { CusDecExternalSystemNumber = 42, CusDecNumber = "X" },
        });

        Assert.Contains("\"CusDecExternalSystemNumber\":42", json);
        Assert.Contains("\"CusDecNumber\":\"X\"", json);
        Assert.Null(SmokeReport.SerializeFirst(Array.Empty<Cdns.Application.DTOs.Sync.CusDecSyncRow>()));
    }

    [Fact]
    public void FormatHeader_ShowsColomboAndUtcWindow()
    {
        var window = new SyncWindow(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 1, 1, 2, 0, 0, DateTimeKind.Utc));

        var header = SmokeReport.FormatHeader(window);

        Assert.Contains("Colombo 2026-01-01 05:30:00 to 2026-01-01 07:30:00", header);
        Assert.Contains("UTC 2026-01-01 00:00:00 to 2026-01-01 02:00:00", header);
    }
}
