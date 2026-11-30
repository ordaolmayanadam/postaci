using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace ExchangeMail.App.Controls;

/// <summary>A small bar or square in an event's status color, following the theme it is shown in.</summary>
public sealed partial class StatusSwatch : UserControl
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(StatusKind), typeof(StatusSwatch),
        new PropertyMetadata(StatusKind.Busy, (d, _) => ((StatusSwatch)d).Paint()));

    private readonly Rectangle _shape = new() { RadiusX = 2, RadiusY = 2 };

    public StatusSwatch()
    {
        Content = _shape;
        ActualThemeChanged += (_, _) => Paint();
        Loaded += (_, _) =>
        {
            Paint();
            Palette.HighContrastChanged += OnHighContrastChanged;
        };
        Unloaded += (_, _) => Palette.HighContrastChanged -= OnHighContrastChanged;
    }

    public StatusKind Status
    {
        get => (StatusKind)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    private void OnHighContrastChanged(object? sender, EventArgs e) => Paint();

    private void Paint() => _shape.Fill = Palette.StatusBrush(Status, this);
}
