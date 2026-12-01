using ExchangeMail.ViewModels;
using ExchangeMail.ViewModels.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace ExchangeMail.App.Helpers;

/// <summary>
/// Status colors for code-built views: the color set's light or dark value for the theme the element is shown in
/// (Postacı's theme setting, which may differ from Windows'), or the system colors in a high contrast theme.
/// </summary>
internal static class Palette
{
    private static readonly AccessibilitySettings Accessibility = new();
    private static bool _loggedMissingSystemColor;
    private static bool? _highContrast;

    public static bool IsHighContrast => Accessibility.HighContrast;

    /// <summary>A high contrast theme was turned on or off: code-built views redraw (XAML resources follow on their own).</summary>
    public static event EventHandler? HighContrastChanged;

    /// <summary>
    /// Raises <see cref="HighContrastChanged"/> when the high contrast state differs from the last check. Called on the UI
    /// thread when Windows reports changed colors (turning high contrast on or off is one); subscribing to
    /// AccessibilitySettings.HighContrastChanged fails in a desktop app.
    /// </summary>
    public static void CheckHighContrast()
    {
        var now = IsHighContrast;
        var before = _highContrast;
        _highContrast = now;
        if (before is { } was && was != now) HighContrastChanged?.Invoke(null, EventArgs.Empty);
    }

    public static Color Status(StatusKind kind, FrameworkElement source)
    {
        if (IsHighContrast)
            return SystemColor(kind is StatusKind.Free or StatusKind.Cancelled ? "SystemColorGrayTextColor" : "SystemColorHighlightColor");
        var values = ColorSetLibrary.Shared.Current.Values(Ui.ThemeOf(source) == ElementTheme.Dark);
        return Ui.Brush(values.Status(kind)).Color;
    }

    /// <summary>The status color with the given opacity (a tint); high contrast themes always get it solid.</summary>
    public static SolidColorBrush StatusBrush(StatusKind kind, FrameworkElement source, byte alpha = 0xFF)
    {
        var color = Status(kind, source);
        color.A = IsHighContrast ? (byte)0xFF : alpha;
        return new SolidColorBrush(color);
    }

    /// <summary>
    /// A high contrast system color (SystemColorHighlightColor, …HighlightTextColor, …GrayTextColor). They are the same
    /// in every theme, so looking them up in code is safe.
    /// </summary>
    public static Color SystemColor(string key)
    {
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Color system) return system;
        if (!_loggedMissingSystemColor)
        {
            _loggedMissingSystemColor = true;
            Diagnostics.Log($"High contrast color {key} not found; gray is used");
        }
        return Microsoft.UI.Colors.Gray;
    }

    /// <summary>
    /// The Windows accent as a set without one shows it, "#RRGGBB": the shade WinUI fills with in that theme (Dark1 in
    /// light theme, Light2 in dark).
    /// </summary>
    public static string WindowsAccent(bool dark)
    {
        var c = new UISettings().GetColorValue(dark ? UIColorType.AccentLight2 : UIColorType.AccentDark1);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }
}
