using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Services.Cusdec;

namespace Cdns.Infrastructure.Tests;

/// <summary>Labels for CusDec status rows: matched by Status and Description, office first.</summary>
public class CusDecStatusLabelsTests
{
    private static async Task<CusDecStatusLabels> LoadAsync(string name, params CusDecStatusMapping[] mappings)
    {
        await using var db = TestHelpers.CreateDb(name);
        for (var i = 0; i < mappings.Length; i++) mappings[i].CusDecStatusMappingId = i + 1;
        db.CusDecStatusMappings.AddRange(mappings);
        await db.SaveChangesAsync();
        return await CusDecStatusLabels.LoadAsync(db, CancellationToken.None);
    }

    private static CusDecStatusMapping Map(
        string? status, string? description, string? cdnsStatus, string? cdnsDescription,
        string? office = null, bool show = true) => new()
    {
        AsycudaStatus = status, AsycudaDescription = description,
        CdnsStatus = cdnsStatus, CdnsDescription = cdnsDescription, OfficeCode = office, IsShow = show,
    };

    [Fact]
    public async Task Ignores_capitals_and_outer_spaces()
    {
        var labels = await LoadAsync(nameof(Ignores_capitals_and_outer_spaces),
            Map(" Appraised", "CusDec APPRAISED ", "Checked", "Checked by Customs", office: "cbhq1 "));

        Assert.Equal(new CusDecStatusLabel("Checked", "Checked by Customs"),
            labels.Resolve("APPRAISED ", " cusdec appraised", "CBHQ1"));
    }

    [Fact]
    public async Task Status_and_description_must_both_match()
    {
        var labels = await LoadAsync(nameof(Status_and_description_must_both_match),
            Map("Released", "Released", "Free", "Free to go"),
            Map("Released", "Released with bond", "Bond", "Released on bond", show: false),
            Map("Empty", null, "Matched", "Matched"));

        Assert.Equal("Free to go", labels.Resolve("Released", "Released", null)!.Description);
        Assert.Null(labels.Resolve("Released", "Released with bond", null));
        // No mapping for this pair: visible, with ASYCUDA's words.
        Assert.Equal(new CusDecStatusLabel("Released", "Other"), labels.Resolve("Released", "Other", null));
        // A mapping with an empty Description matches only rows with an empty Description.
        Assert.Equal("Matched", labels.Resolve("Empty", "  ", null)!.Status);
        Assert.Equal("Empty", labels.Resolve("Empty", "Some text", null)!.Status);
    }

    [Theory]
    [InlineData("COL", null)]         // the office mapping hides it
    [InlineData("GAL", "Office GAL")] // the office mapping shows it
    [InlineData("KTM", "General")]    // no office mapping: the general one
    [InlineData(null, "General")]
    public async Task Office_mapping_wins_over_the_general_one(string? office, string? expected)
    {
        var labels = await LoadAsync($"{nameof(Office_mapping_wins_over_the_general_one)}_{office}",
            Map("S", "D", "Office COL", null, office: "COL", show: false),
            Map("S", "D", "Office GAL", null, office: "GAL"),
            Map("S", "D", "General", null));

        Assert.Equal(expected, labels.Resolve("S", "D", office)?.Status);
    }

    [Fact]
    public async Task Office_mapping_can_show_what_the_general_one_hides()
    {
        var labels = await LoadAsync(nameof(Office_mapping_can_show_what_the_general_one_hides),
            Map("S", "D", "Shown", "Shown", office: "COL"),
            Map("S", "D", "Hidden", "Hidden", show: false));

        Assert.Equal("Shown", labels.Resolve("S", "D", "COL")!.Status);
        Assert.Null(labels.Resolve("S", "D", "GAL"));
    }

    [Theory]
    [InlineData(null, "Text", "S", "Text")]
    [InlineData("Word", "  ", "Word", "D")]
    [InlineData("", null, "S", "D")]
    public async Task Each_empty_CDNS_label_falls_back_to_ASYCUDAs_word(
        string? cdnsStatus, string? cdnsDescription, string status, string description)
    {
        var labels = await LoadAsync(
            $"{nameof(Each_empty_CDNS_label_falls_back_to_ASYCUDAs_word)}_{cdnsStatus}_{cdnsDescription}",
            Map("S", "D", cdnsStatus, cdnsDescription));

        Assert.Equal(new CusDecStatusLabel(status, description), labels.Resolve("S", "D", null));
    }

    [Fact]
    public async Task Hidden_mapping_without_a_CDNS_status_still_hides()
    {
        var labels = await LoadAsync(nameof(Hidden_mapping_without_a_CDNS_status_still_hides),
            Map("S", "D", null, null, show: false));

        Assert.Null(labels.Resolve("S", "D", null));
    }

    [Fact]
    public async Task Highest_id_wins_when_two_mappings_are_the_same()
    {
        var labels = await LoadAsync(nameof(Highest_id_wins_when_two_mappings_are_the_same),
            Map("S", "D", "First", null), Map("s ", "d", "Second", null));

        Assert.Equal("Second", labels.Resolve("S", "D", null)!.Status);
    }
}
