using Cdns.Infrastructure.ExternalServices;

namespace Cdns.Infrastructure.Tests.Sync;

// Legacy (cdnsmaster DataSyncService.cs 312-321): Consignee_TIN if non-empty, then
// OVERWRITTEN by Exporter_TIN if non-empty. Null and "" behave the same; no trimming.
public class CusDecTinRulesTests
{
    [Fact]
    public void ConsigneeOnly_ReturnsConsignee()
    {
        Assert.Equal("111111111", CusDecTinRules.ResolveConsigneeTin("111111111", null));
    }

    [Fact]
    public void ExporterOnly_ReturnsExporter()
    {
        Assert.Equal("222222222", CusDecTinRules.ResolveConsigneeTin(null, "222222222"));
    }

    [Fact]
    public void BothPresent_ExporterWins()
    {
        Assert.Equal("222222222", CusDecTinRules.ResolveConsigneeTin("111111111", "222222222"));
    }

    [Fact]
    public void Neither_ReturnsNull()
    {
        Assert.Null(CusDecTinRules.ResolveConsigneeTin(null, null));
    }

    [Theory]
    [InlineData("", "", null)]
    [InlineData("", null, null)]
    [InlineData(null, "", null)]
    [InlineData("111111111", "", "111111111")]
    [InlineData("", "222222222", "222222222")]
    public void EmptyStrings_AreTreatedLikeNull(string? consignee, string? exporter, string? expected)
    {
        Assert.Equal(expected, CusDecTinRules.ResolveConsigneeTin(consignee, exporter));
    }

    [Fact]
    public void WhitespaceIsNotTrimmed_AndCountsAsPresent()
    {
        // Legacy used string.IsNullOrEmpty, so a whitespace-only exporter TIN still overwrites.
        Assert.Equal(" ", CusDecTinRules.ResolveConsigneeTin("111111111", " "));
        Assert.Equal(" 111111111 ", CusDecTinRules.ResolveConsigneeTin(" 111111111 ", null));
    }
}
