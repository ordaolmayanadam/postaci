using ExchangeMail.ViewModels.Theming;

namespace ExchangeMail.Core.Tests;

/// <summary>Contrast ratios behind the readability notes, and the accent shades written for WinUI.</summary>
public class ColorMathTests
{
    [Theory]
    [InlineData("#000000", "#FFFFFF", 21)]
    [InlineData("#FFFFFF", "#000000", 21)]
    [InlineData("#777777", "#777777", 1)]
    [InlineData("#0D60B2", "#FFFFFF", 6.3)]
    public void Contrast_known_pairs(string a, string b, double expected) =>
        Assert.Equal(expected, ColorMath.Contrast(a, b), 1);

    [Theory]
    [InlineData("#0D60B2", "#6CB8F6")]
    [InlineData("#0F6CBD", "#60CDFF")]
    [InlineData("#C42B1C", "#FF99A4")]
    public void Shades_keep_the_chosen_colors(string light, string dark)
    {
        var shades = ColorMath.Shades(light, dark);
        Assert.Equal(light, shades.Dark1);
        Assert.Equal(dark, shades.Light2);
    }

    [Theory]
    [InlineData("#0D60B2", "#6CB8F6")]
    [InlineData("#808080", "#C0C0C0")]
    public void Shades_are_ordered(string light, string dark)
    {
        var s = ColorMath.Shades(light, dark);
        double L(string hex) => ColorMath.Contrast(hex, "#000000");
        Assert.True(L(s.Dark3) < L(s.Dark2) && L(s.Dark2) < L(s.Dark1));
        Assert.True(L(s.Light1) < L(s.Light2) && L(s.Light2) < L(s.Light3));
        Assert.Matches("^#[0-9A-F]{6}$", s.Base);
    }

    [Theory]
    [InlineData("accent", false, "#0D60B2", true)]
    [InlineData("accent", true, "#6CB8F6", true)]
    [InlineData("accent", false, "#FFD800", false)]
    [InlineData("accent", true, "#0D60B2", false)]
    [InlineData("messageBackground", true, "#2C2C2C", true)]
    [InlineData("messageBackground", true, "#A0A0A0", false)]
    [InlineData("importance", true, "#FF99A4", true)]
    [InlineData("nowLine", false, "#FFE0E0", false)]
    public void Readability_thresholds(string key, bool dark, string value, bool ok)
    {
        var result = ColorMath.Readability(key, dark, value);
        Assert.NotNull(result);
        Assert.Equal(ok, result.Value.Ok);
        Assert.True(result.Value.Ratio >= 1);
    }

    [Theory]
    [InlineData("statusBusy")]
    [InlineData("statusFree")]
    public void Status_colors_get_no_note(string key) => Assert.Null(ColorMath.Readability(key, false, "#FFFF00"));

    [Theory]
    [InlineData("#1A7ACF", false, 3)]
    [InlineData("#1A7ACF", false, 4.5)]
    [InlineData("#1A7ACF", true, 3)]
    [InlineData("#1A7ACF", true, 4.5)]
    [InlineData("#C19C00", false, 4.5)]
    public void A_status_color_is_moved_only_as_far_as_it_takes_to_read(string color, bool dark, double minimum)
    {
        var readable = ColorMath.ReadableOnPage(color, dark, minimum);

        Assert.True(ColorMath.Contrast(readable, dark ? "#202020" : "#F3F3F3") >= minimum);
        // A color that already reads stays as it is.
        Assert.Equal(readable, ColorMath.ReadableOnPage(readable, dark, minimum));
    }

    [Theory]
    [InlineData("#0F6CBD", "#FFFFFF")] // the light theme's unread badge
    [InlineData("#4B98DB", "#000000")] // the dark theme's
    [InlineData("#C19C00", "#000000")]
    [InlineData("#7A1F2B", "#FFFFFF")]
    public void A_solid_badge_gets_the_text_color_that_reads_best(string fill, string text)
    {
        Assert.Equal(text, ColorMath.TextOn(fill));
        Assert.True(ColorMath.Contrast(fill, text) >= 4.5);
    }
}
