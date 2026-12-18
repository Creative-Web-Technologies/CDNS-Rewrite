using Cdns.Application.Interfaces;

namespace Cdns.Application.Tests;

public class SyncWindowTests
{
    [Fact]
    public void ColomboValues_AreUtcPlusFiveThirty_FormattedForOracle()
    {
        var window = new SyncWindow(
            new DateTime(2026, 11, 19, 19, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 11, 20, 4, 15, 30, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 11, 20, 0, 30, 0), window.StartColombo);
        Assert.Equal(new DateTime(2026, 11, 20, 9, 45, 30), window.EndColombo);
        Assert.Equal("2026-11-20 00:30:00", window.StartColomboText);
        Assert.Equal("2026-11-20 09:45:30", window.EndColomboText);
    }

    [Fact]
    public void FormatForOracle_IgnoresCurrentCulture()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // fi-FI uses '.' as its time separator; the Oracle format must still use ':'.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fi-FI");
            Assert.Equal("2026-01-02 03:04:05", SyncWindow.FormatForOracle(new DateTime(2026, 1, 2, 3, 4, 5)));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }
}
