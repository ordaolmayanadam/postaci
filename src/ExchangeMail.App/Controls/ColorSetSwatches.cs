using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace ExchangeMail.App.Controls;

/// <summary>
/// A color set at a glance, beside its name in the set list: its accent (the Windows accent when it has none) and its
/// busy, tentative and away colors as small dots, for the theme they are shown in. Hidden in a high contrast theme,
/// which ignores the sets.
/// </summary>
public sealed partial class ColorSetSwatches : StackPanel
{
    public static readonly DependencyProperty SetProperty = DependencyProperty.Register(
        nameof(Set), typeof(ColorSet), typeof(ColorSetSwatches),
        new PropertyMetadata(null, (d, _) => ((ColorSetSwatches)d).Paint()));

    private readonly Ellipse[] _dots = [.. Enumerable.Range(0, 4).Select(_ => new Ellipse { Width = 10, Height = 10 })];

    public ColorSetSwatches()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 3;
        VerticalAlignment = VerticalAlignment.Center;
        // Decoration: the set's name beside it says which set it is.
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        foreach (var dot in _dots) Children.Add(dot);
        ActualThemeChanged += (_, _) => Paint();
        Loaded += (_, _) =>
        {
            Paint();
            Palette.HighContrastChanged += OnHighContrastChanged;
        };
        Unloaded += (_, _) => Palette.HighContrastChanged -= OnHighContrastChanged;
    }

    public ColorSet? Set
    {
        get => (ColorSet?)GetValue(SetProperty);
        set => SetValue(SetProperty, value);
    }

    private void OnHighContrastChanged(object? sender, EventArgs e) => Paint();

    private void Paint()
    {
        if (Set is not { } set || Palette.IsHighContrast)
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        Visibility = Visibility.Visible;
        var dark = Ui.ThemeOf(this) == ElementTheme.Dark;
        var values = set.Values(dark);
        string[] colors = [values.Accent ?? Palette.WindowsAccent(dark), values.StatusBusy, values.StatusTentative, values.StatusAway];
        for (var i = 0; i < _dots.Length; i++) _dots[i].Fill = Ui.Brush(colors[i]);
    }
}
