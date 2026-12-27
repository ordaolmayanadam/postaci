using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.WinUI.Controls;
using ExchangeMail.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Text;

namespace ExchangeMail.App.Helpers;

/// <summary>Small functions used from x:Bind expressions.</summary>
public static class Ui
{
    public static bool HasText(string? value) => !string.IsNullOrEmpty(value);

    public static bool IsNotNull(object? value) => value is not null;

    public static Visibility VisibleIfNot(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>A fade, except in high contrast themes, which keep everything at full strength.</summary>
    public static double FullInHighContrast(double opacity) => Palette.IsHighContrast ? 1 : opacity;

    /// <summary>Shown only while it has something to say: the count strips under the lists, so no empty bar is left.</summary>
    public static Visibility VisibleIfText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary><see cref="VisibleIfText"/>, and hidden while <paramref name="hidden"/> (mail's count while searching).</summary>
    public static Visibility VisibleIfTextAndNot(string? text, bool hidden) =>
        hidden || string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    private static readonly Windows.UI.ViewManagement.UISettings SystemSettings = new();

    /// <summary>Windows' "Animation effects" (Settings › Accessibility › Visual effects): off, the app's own animations stay still.</summary>
    public static bool AnimationsEnabled => SystemSettings.AnimationsEnabled;

    /// <summary>Whether <paramref name="element"/> is <paramref name="ancestor"/> or inside it in the visual tree.</summary>
    public static bool IsWithin(DependencyObject? element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e == ancestor) return true;
        return false;
    }

    /// <summary>
    /// F6 (Shift+F6 back), Windows' key for moving between panes, on every page with more than one: focus goes to the
    /// next of <paramref name="panes"/>, at its target (a list takes focus on its selected row), skipping one with
    /// nothing to focus (a pane that is hidden or empty). From outside them it starts at either end.
    /// </summary>
    public static async void FocusNextPane(XamlRoot root, KeyboardAccelerator sender, params (FrameworkElement Pane, Func<DependencyObject?> Target)[] panes)
    {
        var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
        var step = sender.Modifiers.HasFlag(VirtualKeyModifiers.Shift) ? -1 : 1;
        var index = Array.FindIndex(panes, p => IsWithin(focused, p.Pane));
        if (index < 0) index = step > 0 ? -1 : panes.Length;
        for (var tried = 0; tried < panes.Length; tried++)
        {
            index = (index + step + panes.Length) % panes.Length;
            if (panes[index].Target() is { } target && (await FocusManager.TryFocusAsync(target, FocusState.Keyboard)).Succeeded) return;
        }
    }

    /// <summary>
    /// The opacity of a text in its own color inside a control that is disabled (unless <paramref name="enabled"/>): the
    /// control fades its own texts, not these, so they are faded to about as faint.
    /// </summary>
    public static double FaintUnless(bool enabled) => enabled ? 1 : 0.5;

    /// <summary>The read button's icon: an open envelope to mark read, a closed one to mark unread.</summary>
    public static string ReadGlyph(bool marksRead) => marksRead ? "" : "";

    public static Visibility VisibleIfAny(bool first, bool second) => first || second ? Visibility.Visible : Visibility.Collapsed;

    public static FontWeight BoldIf(bool value) => value ? FontWeights.SemiBold : FontWeights.Normal;

    public static Thickness Indent(int depth) => new(depth * 16, 0, 0, 0);

    public static Thickness LeftMargin(double width) => new(width, 0, 0, 0);

    /// <summary>A toolbar's "…" button, for when its menu has something in it.</summary>
    public static CommandBarOverflowButtonVisibility OverflowIf(bool visible) =>
        visible ? CommandBarOverflowButtonVisibility.Visible : CommandBarOverflowButtonVisibility.Collapsed;

    /// <summary>A conversation's chevron: pointing right while closed, turned down while open.</summary>
    public static float ChevronAngle(bool open) => open ? 90 : 0;

    /// <summary>The chevron's turn (a new one for each row); none without Windows' animation effects.</summary>
    public static ScalarTransition? ChevronTurn() => AnimationsEnabled ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(120) } : null;

    /// <summary>
    /// A style from App.xaml. Code-built or code-switched elements get their theme brushes this way: ThemeResource in
    /// a style follows the element's theme, a brush looked up in code would follow the Windows theme.
    /// </summary>
    public static Style AppStyle(string key) => (Style)Application.Current.Resources[key];

    /// <summary>The accent button, or a plain one when it is not the suggested action.</summary>
    public static Style AccentUnless(bool plain) => AppStyle(plain ? "DefaultButtonStyle" : "AccentButtonStyle");

    /// <summary>The importance mark: red while on (as in the message list), the button's own color while off.</summary>
    public static Style ImportanceIconStyle(bool on) => AppStyle(on ? "ImportanceOnIconStyle" : "ImportanceOffIconStyle");

    /// <summary>A person picture's initials color for an address (or a name), see <see cref="ViewModels.AvatarColor"/>.</summary>
    public static Style AvatarStyle(string? key) => AppStyle("AvatarStyle" + ViewModels.AvatarColor.Index(key));

    /// <summary>The theme an element is shown in (its own, else the window's).</summary>
    public static ElementTheme ThemeOf(FrameworkElement element) =>
        element.ActualTheme != ElementTheme.Default ? element.ActualTheme
        : App.MainWindow?.CurrentTheme is { } t && t != ElementTheme.Default ? t
        : Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light;

    /// <summary>Applies a pane width saved by <see cref="SaveWidthOnResize"/> (0 = keep the default).</summary>
    public static void RestoreWidth(ColumnDefinition column, int saved, double? fallback = null)
    {
        double? width = saved > 0 ? saved : fallback;
        if (width is { } w) column.Width = new GridLength(Math.Clamp(w, column.MinWidth, column.MaxWidth));
    }

    /// <summary>
    /// Stores the width of <paramref name="column"/> in the preferences file whenever <paramref name="splitter"/>
    /// finished resizing it, with the mouse or touch (a completed drag) or with the arrow keys.
    /// </summary>
    public static void SaveWidthOnResize(GridSplitter splitter, ColumnDefinition column, Action<int> assign)
    {
        splitter.ManipulationCompleted += (_, _) => Save();
        splitter.KeyUp += (_, e) =>
        {
            if (e.Key is VirtualKey.Left or VirtualKey.Right) Save();
        };

        void Save()
        {
            assign((int)Math.Round(column.ActualWidth));
            App.SavePreferences();
        }
    }

    /// <summary>Interface text size factor chosen in Settings (1 = 100 %); code-built controls multiply by it.</summary>
    public static double TextScale { get; set; } = 1;

    /// <summary>A font for previews; the "Varsayılan" choice maps to the Windows UI font.</summary>
    public static FontFamily Font(string? choice) =>
        new(string.IsNullOrWhiteSpace(choice) || choice == ViewModels.SettingsViewModel.DefaultFontLabel ? "Segoe UI Variable Text, Segoe UI" : choice);

    public static double UiPreviewSize(int scaleIndex) =>
        14 * ViewModels.SettingsViewModel.UiTextScales[Math.Clamp(scaleIndex, 0, ViewModels.SettingsViewModel.UiTextScales.Length - 1)] / 100.0;

    /// <summary>The interface sample's second line and time: caption size (12) at the chosen scale.</summary>
    public static double UiPreviewSmallSize(int scaleIndex) => UiPreviewSize(scaleIndex) * 12 / 14;

    public static double ReadingPreviewSize(int zoomIndex) =>
        10.5 * 96 / 72 * ViewModels.SettingsViewModel.ReadingZooms[Math.Clamp(zoomIndex, 0, ViewModels.SettingsViewModel.ReadingZooms.Length - 1)] / 100.0;

    public static double ComposePreviewSize(int sizeIndex) =>
        ViewModels.SettingsViewModel.ComposeFontSizes[Math.Clamp(sizeIndex, 0, ViewModels.SettingsViewModel.ComposeFontSizes.Length - 1)] * 96 / 72.0;

    /// <summary>"#RRGGBB" to a brush.</summary>
    public static SolidColorBrush Brush(string hex)
    {
        var rgb = uint.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new SolidColorBrush(ColorHelper.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    public static ElementTheme ToElementTheme(ViewModels.AppTheme theme) => theme switch
    {
        ViewModels.AppTheme.Light => ElementTheme.Light,
        ViewModels.AppTheme.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };
}

public static class Dialogs
{
    /// <summary>
    /// Asks to confirm an action. As Windows' dialogs do, the buttons say what they do: the action
    /// (<paramref name="confirm"/>: "Delete permanently", "Empty") and Cancel, never Yes / No. The default button
    /// (Enter) is the one that changes nothing.
    /// </summary>
    public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string confirm)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirm,
            CloseButtonText = Strings.Common_Cancel,
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>Asks whether a change to a recurring event applies to this occurrence or the whole series.</summary>
    public static async Task<RecurrenceScope?> AskScopeAsync(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Strings.Calendar_ThisOccurrence,
            SecondaryButtonText = Strings.Calendar_WholeSeries,
            CloseButtonText = Strings.Common_Cancel,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = root,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
        };
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => RecurrenceScope.Occurrence,
            ContentDialogResult.Secondary => RecurrenceScope.Series,
            _ => null,
        };
    }
}

public static class WindowHelper
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr instance, string name, uint type, int cx, int cy, uint flags);

    private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10, LR_DEFAULTSIZE = 0x40;

    /// <summary>Postacı's icon at the system's icon size, loaded once for every window opened after the main one.</summary>
    private static readonly Lazy<IconId?> SharedIcon = new(() =>
    {
        var icon = LoadImageW(IntPtr.Zero, MainWindow.IconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE);
        return icon == IntPtr.Zero ? null : Win32Interop.GetIconIdFromIcon(icon);
    });

    /// <summary>
    /// Gives a window Postacı's icon. One icon for all: set from the file, each window loads its own copy, which Windows
    /// does not free when the window closes.
    /// </summary>
    public static void SetAppIcon(Window window)
    {
        if (SharedIcon.Value is { } icon) window.AppWindow.SetIcon(icon);
        else window.AppWindow.SetIcon(MainWindow.IconPath);
    }

    /// <summary>
    /// Colors of the minimize/maximize/close buttons for <paramref name="theme"/>. With the content extended into the
    /// title bar they otherwise follow the Windows theme, so they turn invisible when Postacı uses the other theme. A
    /// high contrast theme gets none of the app's colors: Windows draws the buttons in the theme's own.
    /// </summary>
    public static void ApplyCaptionTheme(Window window, ElementTheme theme)
    {
        try
        {
            var bar = window.AppWindow.TitleBar;
            if (Palette.IsHighContrast)
            {
                bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = bar.ButtonHoverBackgroundColor = bar.ButtonPressedBackgroundColor = null;
                bar.ButtonForegroundColor = bar.ButtonInactiveForegroundColor = bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = null;
                return;
            }
            var dark = theme == ElementTheme.Dark;
            byte fg = dark ? (byte)0xFF : (byte)0x00;
            bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonForegroundColor = Windows.UI.Color.FromArgb(0xFF, fg, fg, fg);
            bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(0x80, fg, fg, fg);
            bar.ButtonHoverForegroundColor = Windows.UI.Color.FromArgb(0xFF, fg, fg, fg);
            bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(dark ? (byte)0x18 : (byte)0x12, fg, fg, fg);
            bar.ButtonPressedForegroundColor = Windows.UI.Color.FromArgb(0xC0, fg, fg, fg);
            bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(dark ? (byte)0x10 : (byte)0x0C, fg, fg, fg);
        }
        catch (Exception ex)
        {
            ViewModels.Diagnostics.Log("Caption button colors", ex);
        }
    }

    /// <summary>
    /// Keeps the caption buttons in step with <paramref name="themed"/>'s theme ("Use Windows setting" follows Windows
    /// while running) and with high contrast turned on or off, until the window closes.
    /// </summary>
    public static void FollowCaptionTheme(Window window, FrameworkElement themed)
    {
        void Apply() => ApplyCaptionTheme(window, themed.ActualTheme);
        void OnHighContrastChanged(object? sender, EventArgs e) => Apply();
        Apply();
        themed.ActualThemeChanged += (_, _) => Apply();
        Palette.HighContrastChanged += OnHighContrastChanged;
        window.Closed += (_, _) => Palette.HighContrastChanged -= OnHighContrastChanged;
    }

    /// <summary>Resizes a window using effective (DPI-independent) pixels.</summary>
    public static void Resize(Window window, int width, int height)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0) scale = 1;
        window.AppWindow.Resize(new SizeInt32((int)(width * scale), (int)(height * scale)));
    }
}
