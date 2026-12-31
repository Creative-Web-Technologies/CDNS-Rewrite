using Cdns.Application.DTOs.Sync;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Worker.Modes;

namespace Cdns.Infrastructure.Tests.Sync;

// Real-Oracle smoke: CusDec Container_Count (GEN_CAP) held '.', 'MV', 'TW', ... Legacy swallowed
// the conversion error (try/catch, NoOfContainers stays 0), so the row is kept.
public class OracleValueParsingTests
{
    [Theory]
    [InlineData(".")]
    [InlineData("TW")]
    [InlineData("NCOEX")]
    [InlineData("0.")]
    [InlineData("O")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("3.5")]
    [InlineData("99999999999")]
    public void ParseLenientInt_NotAnInteger_ReturnsNull(string? text)
    {
        Assert.Null(OracleValueParsing.ParseLenientInt(text));
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData("0", 0)]
    [InlineData(" 7 ", 7)]
    public void ParseLenientInt_Integer_ReturnsValue(string text, int expected)
    {
        Assert.Equal(expected, OracleValueParsing.ParseLenientInt(text));
    }

    // The lenient value feeds "?? 0" in MapRow, so a coerced row keeps NoOfContainers = 0 like legacy.
    [Fact]
    public void CoercedValue_BecomesLegacyDefaultZero()
    {
        Assert.Equal(0, OracleValueParsing.ParseLenientInt("TW") ?? 0);
    }

    [Fact]
    public void SyncExtract_CarriesCoercedCount_WithoutCountingAsSkipped()
    {
        var e = new SyncExtract<int>(new[] { 1 }, 0, Array.Empty<string>(), null, 3, new[] { "1='TW'" });
        Assert.False(e.HasSkippedRows);
        Assert.Equal(3, e.CoercedCount);
    }

    [Fact]
    public void SmokeLine_ShowsFirstSkippedMessage_AndCoercedCount()
    {
        var line = SmokeReport.FormatLine(new SmokeStepResult(
            "CusDec", 5, 2, new[] { "1", "2" }, TimeSpan.FromSeconds(1), null, null, "boom", 4));

        Assert.Contains("first error: boom", line);
        Assert.Contains("coerced=4", line);
    }
}
