using ExchangeMail.ViewModels.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace ExchangeMail.App.Helpers;

/// <summary>
/// Puts the color set in use into WinUI's resources: our own theme brushes (importance, now line) and, when the set has
/// one, the accent. Code-built views read the set themselves (see <see cref="Palette"/>).
/// </summary>
/// <remarks>
/// WinUI's accent brushes take their colors from the SystemAccentColor* resources when a theme is applied, not when
/// those resources change. After the accent changes, each open window's theme is switched to the other one and back,
/// which makes WinUI resolve them again; an open flyout may keep the old color until it closes.
/// </remarks>
internal static class ColorSetApplier
{
    private static readonly string[] AccentKeys =
    [
        "SystemAccentColor",
        "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
        "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
    ];

    private static readonly List<WeakReference<Window>> Tracked = [];

    // The accent last written (null: the Windows accent), to skip the refresh when it did not change.
    private static (string? Light, string? Dark) _accent;

    /// <summary>Applies the current set and follows later changes; called once, before the first window.</summary>
    public static void Start()
    {
        Apply();
        ColorSetLibrary.Shared.CurrentChanged += (_, _) =>
        {
            if (Apply()) Refresh();
        };
    }

    /// <summary>A window whose theme is refreshed when the accent changes (until it closes).</summary>
    public static void Track(Window window)
    {
        Tracked.Add(new WeakReference<Window>(window));
        window.Closed += (_, _) => Tracked.RemoveAll(w => !w.TryGetTarget(out var target) || target == window);
    }

    /// <summary>Writes the current set; true when the accent changed.</summary>
    private static bool Apply()
    {
        var set = ColorSetLibrary.Shared.Current;
        var resources = Application.Current.Resources;
        SetBrushes(resources, "Light", set.Light);
        SetBrushes(resources, "Default", set.Dark);
        return ApplyAccent(resources, set);
    }

    // The brush objects stay and only their color changes, so everything bound to them updates on its own.
    private static void SetBrushes(ResourceDictionary resources, string theme, ColorSetValues values)
    {
        if (!resources.ThemeDictionaries.TryGetValue(theme, out var value) || value is not ResourceDictionary dictionary) return;
        if (dictionary.TryGetValue("ImportanceBrush", out var importance) && importance is SolidColorBrush i) i.Color = Ui.Brush(values.Importance).Color;
        if (dictionary.TryGetValue("NowLineBrush", out var nowLine) && nowLine is SolidColorBrush n) n.Color = Ui.Brush(values.NowLine).Color;
    }

    private static bool ApplyAccent(ResourceDictionary resources, ColorSet set)
    {
        // High contrast themes use the system's highlight, never a set's accent.
        (string? Light, string? Dark) accent = Palette.IsHighContrast ? (null, null) : (set.Light.Accent, set.Dark.Accent);
        if (accent == _accent) return false;
        _accent = accent;

        if (accent is (null, null))
        {
            foreach (var key in AccentKeys) resources.Remove(key);
            return true;
        }

        // A set with the accent for one theme only keeps the Windows accent for the other.
        var system = new UISettings();
        var light = accent.Light ?? Hex(system.GetColorValue(UIColorType.AccentDark1));
        var dark = accent.Dark ?? Hex(system.GetColorValue(UIColorType.AccentLight2));
        var shades = ColorMath.Shades(light, dark);
        string[] values = [shades.Base, shades.Light1, shades.Light2, shades.Light3, shades.Dark1, shades.Dark2, shades.Dark3];
        for (var k = 0; k < AccentKeys.Length; k++) resources[AccentKeys[k]] = Ui.Brush(values[k]).Color;
        return true;
    }

    private static void Refresh()
    {
        foreach (var reference in Tracked.ToArray())
        {
            if (!reference.TryGetTarget(out var window) || window.Content is not FrameworkElement root) continue;
            var requested = root.RequestedTheme;
            root.RequestedTheme = root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            root.RequestedTheme = requested;
        }
    }

    private static string Hex(Windows.UI.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
