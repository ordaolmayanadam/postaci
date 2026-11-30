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

    public static bool IsHighContrast => Accessibility.HighContrast;

    public static Color Status(StatusKind kind, FrameworkElement source)
    {
        if (IsHighContrast)
        {
            // System colors are the same in every theme, so looking them up in code is safe.
            var key = kind is StatusKind.Free or StatusKind.Cancelled ? "SystemColorGrayTextColor" : "SystemColorHighlightColor";
            if (Application.Current.Resources.TryGetValue(key, out var value) && value is Color system) return system;
            return Microsoft.UI.Colors.Gray;
        }
        var values = Ui.ThemeOf(source) == ElementTheme.Dark ? ColorSet.Default.Dark : ColorSet.Default.Light;
        return Ui.Brush(values.Status(kind)).Color;
    }

    /// <summary>The status color with the given opacity (a tint); high contrast themes always get it solid.</summary>
    public static SolidColorBrush StatusBrush(StatusKind kind, FrameworkElement source, byte alpha = 0xFF)
    {
        var color = Status(kind, source);
        color.A = IsHighContrast ? (byte)0xFF : alpha;
        return new SolidColorBrush(color);
    }
}
