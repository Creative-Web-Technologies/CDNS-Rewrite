using Cdns.Application.DTOs.Sync;
using Cdns.Application.Sync;

namespace Cdns.Application.Tests.Sync;

public class EregRowNormalizerTests
{
    private static EregTradeUserRow Row(string? username, string? company, string? tin) =>
        new() { EregId = 5000, Username = username, Company = company, Tin = tin };

    [Fact]
    public void A4_BlankUsername_IsSkipped()
    {
        var result = EregRowNormalizer.Normalize(Row("   ", "ABC Traders", "123456789"));

        Assert.Equal(EregRowStatus.SkippedEmptyUsername, result.Status);
    }

    [Fact]
    public void B2_ShortTin_IsRejected_NotCrashed()
    {
        var result = EregRowNormalizer.Normalize(Row("owner@abc.lk", "ABC Traders", "12345"));

        Assert.Equal(EregRowStatus.RejectedInvalidTin, result.Status);
        Assert.Null(result.TinKey);
        Assert.False(result.IsFlagged);
    }

    [Fact]
    public void A8_Email_IsTrimmed_AndLowercased()
    {
        var result = EregRowNormalizer.Normalize(Row("  Owner@ABC.lk ", "ABC Traders", "123456789"));

        Assert.Equal("owner@abc.lk", result.Email);
    }

    [Fact]
    public void NullCompany_BecomesEmptyString()
    {
        var result = EregRowNormalizer.Normalize(Row("owner@abc.lk", null, "123456789"));

        Assert.Equal("", result.CompanyName);
        Assert.Equal(EregRowStatus.Valid, result.Status);
    }

    [Fact]
    public void GoodRow_IsValid_WithAllFieldsSet()
    {
        var result = EregRowNormalizer.Normalize(Row("owner@abc.lk", " ABC Traders ", "123456789-1"));

        Assert.Equal(
            new NormalizedEregRow(
                EregId: 5000,
                Email: "owner@abc.lk",
                CompanyName: "ABC Traders",
                TinRaw: "123456789-1",
                TinKey: "123456789",
                Shape: TinShape.SuffixVariant,
                IsFlagged: false,
                Status: EregRowStatus.Valid),
            result);
    }

    [Fact]
    public void B17_NewNicTin_IsValid_ButFlagged()
    {
        var result = EregRowNormalizer.Normalize(Row("person@x.lk", "Person", "199012345678"));

        Assert.Equal(EregRowStatus.Valid, result.Status);
        Assert.Equal("199012345", result.TinKey);
        Assert.Equal("199012345678", result.TinRaw);
        Assert.True(result.IsFlagged);
    }
}