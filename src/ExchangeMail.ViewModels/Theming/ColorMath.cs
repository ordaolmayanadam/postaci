using System.Globalization;

namespace ExchangeMail.ViewModels.Theming;

/// <summary>The seven accent shades WinUI uses (SystemAccentColor, …Light1-3, …Dark1-3), each "#RRGGBB".</summary>
public sealed record AccentShades(string Base, string Light1, string Light2, string Light3, string Dark1, string Dark2, string Dark3);

/// <summary>Color arithmetic for color sets: contrast (WCAG) and the accent shades.</summary>
public static class ColorMath
{
    // Page backgrounds the importance mark and the now line are drawn on (Mica fallback colors of WinUI).
    private const string LightPage = "#F3F3F3";
    private const string DarkPage = "#202020";

    /// <summary>The WCAG contrast ratio of two colors, from 1 (same) to 21 (black and white).</summary>
    public static double Contrast(string hexA, string hexB)
    {
        double a = Luminance(hexA), b = Luminance(hexB);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>
    /// The shades for an accent chosen per theme. Light theme fills with Dark1 and dark theme with Light2, so those are
    /// the chosen colors as they are; the others are mixed from them toward black or white.
    /// </summary>
    public static AccentShades Shades(string lightAccent, string darkAccent) => new(
        Base: Mix(lightAccent, darkAccent, 0.5),
        Light1: Mix(darkAccent, "#000000", 0.2),
        Light2: Normalize(darkAccent),
        Light3: Mix(darkAccent, "#FFFFFF", 0.4),
        Dark1: Normalize(lightAccent),
        Dark2: Mix(lightAccent, "#000000", 0.25),
        Dark3: Mix(lightAccent, "#000000", 0.5));

    /// <summary>
    /// Whether a color stays readable where it is used: text on the accent (white in light theme, black in dark), text
    /// on the message background, and the importance mark and now line on the page. Null for colors without a check
    /// (the status colors are faint fills under ordinary text).
    /// </summary>
    public static (bool Ok, double Ratio)? Readability(string key, bool dark, string value)
    {
        (string Against, double Minimum)? check = key switch
        {
            "accent" => (dark ? "#000000" : "#FFFFFF", 4.5),
            "messageBackground" => (dark ? "#FFFFFF" : "#000000", 4.5),
            "importance" or "nowLine" => (dark ? DarkPage : LightPage, 3),
            _ => null,
        };
        if (check is not { } c) return null;
        var ratio = Contrast(value, c.Against);
        return (ratio >= c.Minimum, ratio);
    }

    /// <summary>
    /// <paramref name="color"/>, or as little darker (light theme) or lighter (dark theme) as it takes to reach
    /// <paramref name="minimum"/> contrast with the page: a set's status color used for an icon (3) or small text (4.5).
    /// </summary>
    public static string ReadableOnPage(string color, bool dark, double minimum)
    {
        var page = dark ? DarkPage : LightPage;
        var toward = dark ? "#FFFFFF" : "#000000";
        for (var step = 0; step <= 20; step++)
        {
            var candidate = Mix(color, toward, step * 0.05);
            if (Contrast(candidate, page) >= minimum) return candidate;
        }
        return Normalize(toward);
    }

    /// <summary>White or black, whichever reads better on <paramref name="fill"/>: text on a solid colored badge.</summary>
    public static string TextOn(string fill) =>
        Contrast(fill, "#FFFFFF") >= Contrast(fill, "#000000") ? "#FFFFFF" : "#000000";

    private static double Luminance(string hex)
    {
        var (r, g, b) = Rgb(hex);
        static double Channel(int value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    private static string Mix(string hexA, string hexB, double towardB)
    {
        var (r1, g1, b1) = Rgb(hexA);
        var (r2, g2, b2) = Rgb(hexB);
        int M(int x, int y) => (int)Math.Round(x + (y - x) * towardB);
        return Hex(M(r1, r2), M(g1, g2), M(b1, b2));
    }

    private static string Normalize(string hex) => hex.ToUpperInvariant();

    private static (int R, int G, int B) Rgb(string hex)
    {
        var rgb = int.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return ((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
    }

    private static string Hex(int r, int g, int b) => $"#{r:X2}{g:X2}{b:X2}";
}
