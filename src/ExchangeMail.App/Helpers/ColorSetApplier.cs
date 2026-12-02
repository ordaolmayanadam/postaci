using ExchangeMail.ViewModels.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace ExchangeMail.App.Helpers;

/// <summary>
/// Puts the color set in use into WinUI's resources: our own theme brushes (importance, now line, the message list's
/// meeting icon and unread count) and, when the set has one, the accent. Code-built views read the set themselves (see <see cref="Palette"/>).
/// </summary>
/// <remarks>
/// WinUI creates its accent brushes from the SystemAccentColor* resources once, when they are first used, and they keep
/// that color: written before the first window, the set's accent is simply what they are created with. A later change
/// recolors the brushes WinUI already created (see <see cref="Recolor"/>); replacing the control resources instead
/// makes WinUI fail, and switching the theme does not create them again.
/// </remarks>
internal static class ColorSetApplier
{
    private static readonly string[] AccentKeys =
    [
        "SystemAccentColor",
        "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
        "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
    ];

    // The accent last written (null: the Windows accent), to skip the work when it did not change.
    private static (string? Light, string? Dark) _accent;

    /// <summary>Applies the current set and follows later changes; called once, before the first window.</summary>
    public static void Start()
    {
        Apply(runtime: false);
        ColorSetLibrary.Shared.CurrentChanged += (_, _) => Apply(runtime: true);
        // Entering a high contrast theme drops the set's accent, leaving it brings it back.
        Palette.HighContrastChanged += (_, _) => Apply(runtime: true);
        Palette.CheckHighContrast();
        // Changed Windows colors (raised off the UI thread): a new accent, which brushes recolored earlier no longer
        // follow and a set without an accent (or with one for one theme only) shows; or high contrast turned on or off.
        SystemColors.ColorValuesChanged += (_, _) => App.MainWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            Palette.CheckHighContrast();
            Apply(runtime: true, systemAccentChanged: true);
        });
    }

    // Kept alive for its ColorValuesChanged event.
    private static readonly UISettings SystemColors = new();

    /// <summary>Writes the current set.</summary>
    private static void Apply(bool runtime, bool systemAccentChanged = false)
    {
        var set = ColorSetLibrary.Shared.Current;
        var resources = Application.Current.Resources;
        ApplyAccent(resources, set, runtime, systemAccentChanged);
        SetBrushes(resources, "Light", set.Light, dark: false);
        SetBrushes(resources, "Default", set.Dark, dark: true);
    }

    // Our own brushes the set colors (see App.xaml), left alone by the accent recoloring.
    private static readonly string[] SetBrushKeys =
        ["ImportanceBrush", "NowLineBrush", "MeetingIconBrush", "UnreadCountTextBrush", "UnreadCountFillBrush", "UnreadCountSolidBrush", "UnreadCountOnSolidBrush"];

    // The brush objects stay and only their color changes, so everything bound to them updates on its own.
    private static void SetBrushes(ResourceDictionary resources, string theme, ColorSetValues values, bool dark)
    {
        if (!resources.ThemeDictionaries.TryGetValue(theme, out var value) || value is not ResourceDictionary dictionary) return;
        void Set(string key, string color)
        {
            if (dictionary.TryGetValue(key, out var brush) && brush is SolidColorBrush b) b.Color = Ui.Brush(color).Color;
        }
        Set("ImportanceBrush", values.Importance);
        Set("NowLineBrush", values.NowLine);
        // The message list's invitation mark, unread dots and conversation counts in the busy color of the week view's
        // events, readable at 4.5:1 against the page. (The icon took 3:1 once: met against the darkest page, it fell to
        // 2:1 on the lighter rows of the dark list.) A read conversation's count is that text on the color itself,
        // faint; an unread one's is filled with the readable color, in white or black on it.
        var readable = ColorMath.ReadableOnPage(values.StatusBusy, dark, 4.5);
        Set("MeetingIconBrush", readable);
        Set("UnreadCountTextBrush", readable);
        Set("UnreadCountFillBrush", values.StatusBusy);
        Set("UnreadCountSolidBrush", readable);
        Set("UnreadCountOnSolidBrush", ColorMath.TextOn(readable));
    }

    private static void ApplyAccent(ResourceDictionary resources, ColorSet set, bool runtime, bool systemAccentChanged = false)
    {
        // High contrast themes use the system's highlight, never a set's accent.
        (string? Light, string? Dark) accent = Palette.IsHighContrast ? (null, null) : (set.Light.Accent, set.Dark.Accent);
        _shades ??= SystemShades();
        // A set with both accents does not show the Windows one, so a change there needs nothing.
        if (accent == _accent && !(systemAccentChanged && (accent.Light is null || accent.Dark is null))) return;
        _accent = accent;

        Windows.UI.Color[] shades;
        if (accent is (null, null))
        {
            foreach (var key in AccentKeys) resources.Remove(key);
            shades = SystemShades();
        }
        else
        {
            // A set with the accent for one theme only keeps the Windows accent for the other.
            var system = new UISettings();
            var light = accent.Light ?? Hex(system.GetColorValue(UIColorType.AccentDark1));
            var dark = accent.Dark ?? Hex(system.GetColorValue(UIColorType.AccentLight2));
            var s = ColorMath.Shades(light, dark);
            shades = [.. new[] { s.Base, s.Light1, s.Light2, s.Light3, s.Dark1, s.Dark2, s.Dark3 }.Select(h => Ui.Brush(h).Color)];
            for (var k = 0; k < AccentKeys.Length; k++) resources[AccentKeys[k]] = shades[k];
        }

        // Brushes WinUI already created keep the accent they were created with: recolor them in place. (At startup
        // none exist yet, and the ones created later read the shades just written.)
        if (runtime)
        {
            try
            {
                Recolor(resources, _shades, shades);
            }
            catch (Exception ex)
            {
                // The new accent then shows after a restart; the rest of the set is applied anyway.
                ViewModels.Diagnostics.Log("Recoloring the accent", ex);
            }
        }
        _shades = shades;
    }

    // The accent shades WinUI's brushes carry now (Windows' until a set's accent is applied).
    private static Windows.UI.Color[]? _shades;

    private static Windows.UI.Color[] SystemShades()
    {
        var ui = new UISettings();
        return [.. new[]
        {
            UIColorType.Accent, UIColorType.AccentLight1, UIColorType.AccentLight2, UIColorType.AccentLight3,
            UIColorType.AccentDark1, UIColorType.AccentDark2, UIColorType.AccentDark3,
        }.Select(ui.GetColorValue)];
    }

    /// <summary>
    /// Gives every opaque brush in the light and dark resources that has one of the old accent shades the matching new
    /// shade (brush opacity, as in AccentFillColorSecondaryBrush, stays as it is). Our own brushes the set colors
    /// (<see cref="SetBrushKeys"/>) are left alone, as are high contrast resources.
    /// </summary>
    private static void Recolor(ResourceDictionary dictionary, Windows.UI.Color[] from, Windows.UI.Color[] to)
    {
        foreach (var (key, value) in dictionary.ThemeDictionaries)
            if (key is not "HighContrast" && value is ResourceDictionary theme) Recolor(theme, from, to);
        foreach (var merged in dictionary.MergedDictionaries) Recolor(merged, from, to);
        foreach (var (key, value) in dictionary)
        {
            if ((key is string name && SetBrushKeys.Contains(name)) || value is not SolidColorBrush brush || brush.Color.A != 0xFF) continue;
            var index = Array.IndexOf(from, brush.Color);
            if (index >= 0) brush.Color = to[index];
        }
    }

    private static string Hex(Windows.UI.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
