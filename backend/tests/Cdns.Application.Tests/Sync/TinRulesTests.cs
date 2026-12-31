using Cdns.Application.Sync;

namespace Cdns.Application.Tests.Sync;

public class TinRulesTests
{
    [Theory]
    [InlineData("123456789",      "123456789")]
    [InlineData("  123456789  ",  "123456789")]  // spaces trimmed (B8)
    [InlineData("123456789-1",    "123456789")]
    [InlineData("123456789-7000", "123456789")]
    [InlineData("123456789V",     "123456789")]
    [InlineData("199012345678",   "199012345")]  // legacy cut, kept for now (D7)
    [InlineData("012345678",      "012345678")]  // leading zero kept
    [InlineData("1234567890123",  "123456789")]
    public void A10_DeriveMatchKey_TakesFirstNineOfTrimmedTin(string raw, string expected)
    {
        Assert.Equal(expected, TinRules.DeriveMatchKey(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345678")]   // 8 characters
    public void B2_DeriveMatchKey_ReturnsNull_ForMissingOrShortTin(string? raw)
    {
        Assert.Null(TinRules.DeriveMatchKey(raw));
    }

    [Theory]
    [InlineData("123456789",      TinShape.NineDigits,    false)]
    [InlineData("123456789-1",    TinShape.SuffixVariant, false)]
    [InlineData("123456789-7000", TinShape.SuffixVariant, false)]
    [InlineData("123456789V",     TinShape.OldNic,        false)]
    [InlineData("123456789x",     TinShape.OldNic,        false)]
    [InlineData("199012345678",   TinShape.NewNic12,      true)]
    [InlineData("1234567890123",  TinShape.Other,         true)]
    [InlineData("12345/6789AB",   TinShape.Other,         true)]
    public void B17_Classify_AndFlagRiskyShapes(string tin, TinShape expectedShape, bool expectedRisky)
    {
        var shape = TinRules.Classify(tin);

        Assert.Equal(expectedShape, shape);
        Assert.Equal(expectedRisky, TinRules.IsRisky(shape));
    }
}