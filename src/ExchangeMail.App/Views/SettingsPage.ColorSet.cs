using System.ComponentModel;
using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using ExchangeMail.ViewModels.Theming;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Storage.Pickers;
using Windows.UI.ViewManagement;

namespace ExchangeMail.App.Views;

/// <summary>
/// The color set section: a sample, a light and a dark swatch per color (each opens a color picker with a readability
/// note) and the import, export and delete buttons. While the picker moves only the swatch and the sample change; the
/// set (and with it the whole app) follows once the picker rests or closes.
/// </summary>
public sealed partial class SettingsPage
{
    private static readonly TimeSpan PickerRest = TimeSpan.FromMilliseconds(300);

    private ColorSetEditorViewModel? _colors;
    private readonly StackPanel _sample = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly InfoBar _colorError = new() { Severity = InfoBarSeverity.Error, IsClosable = true };
    private readonly Dictionary<(string Key, bool Dark), (Button Button, Rectangle Fill)> _swatches = [];
    private Button? _deleteButton;
    // A color being picked and not yet applied: shown in the swatch and the sample.
    private (string Key, bool Dark, string? Value)? _preview;

    private void SetUpColorSet()
    {
        if (_colors is not null) return;
        _colors = ViewModel.Colors;

        if (Palette.IsHighContrast)
        {
            ColorSetPanel.Children.Add(new InfoBar
            {
                Severity = InfoBarSeverity.Informational, IsOpen = true, IsClosable = false,
                Message = Strings.Settings_ColorSetHighContrast,
            });
        }
        _colorError.Closed += (_, _) => _colors.Error = null;
        ColorSetPanel.Children.Add(_colorError);
        ColorSetPanel.Children.Add(_sample);
        ColorSetPanel.Children.Add(BuildRows());
        ColorSetPanel.Children.Add(BuildButtons());

        _colors.PropertyChanged += OnColorsChanged;
        foreach (var row in _colors.Rows) row.PropertyChanged += (_, _) => PaintSwatches();
        ColorSetPanel.ActualThemeChanged += (_, _) => PaintSample();
        PaintSwatches();
        ShowColorError();
    }

    private void OnColorsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ColorSetEditorViewModel.Error)) ShowColorError();
        if (e.PropertyName == nameof(ColorSetEditorViewModel.CanDelete) && _deleteButton is not null)
            _deleteButton.Visibility = _colors!.CanDelete ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowColorError()
    {
        _colorError.Message = _colors!.Error ?? "";
        _colorError.IsOpen = _colors.Error is not null;
        _colorError.Visibility = _colors.Error is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private Grid BuildRows()
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 6, MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        void Add(UIElement element, int row, int column)
        {
            Grid.SetRow((FrameworkElement)element, row);
            Grid.SetColumn((FrameworkElement)element, column);
            grid.Children.Add(element);
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Add(new TextBlock { Text = Strings.Settings_ColorSetLight, Style = Ui.AppStyle("SecondaryTextStyle"), HorizontalAlignment = HorizontalAlignment.Center }, 0, 1);
        Add(new TextBlock { Text = Strings.Settings_ColorSetDark, Style = Ui.AppStyle("SecondaryTextStyle"), HorizontalAlignment = HorizontalAlignment.Center }, 0, 2);

        var index = 1;
        foreach (var row in _colors!.Rows)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Add(new TextBlock { Text = row.Label, VerticalAlignment = VerticalAlignment.Center }, index, 0);
            Add(SwatchButton(row, dark: false), index, 1);
            Add(SwatchButton(row, dark: true), index, 2);
            index++;
        }
        return grid;
    }

    private Button SwatchButton(ColorRowViewModel row, bool dark)
    {
        var swatch = new Rectangle { Width = 32, Height = 20, RadiusX = 3, RadiusY = 3 };
        var button = new Button { Content = swatch, Padding = new Thickness(4) };
        _swatches[(row.Key, dark)] = (button, swatch);
        AutomationProperties.SetName(button, $"{row.Label}, {(dark ? Strings.Settings_ColorSetDark : Strings.Settings_ColorSetLight)}");
        button.Click += (_, _) => OpenPicker(button, row, dark);
        return button;
    }

    private StackPanel BuildButtons()
    {
        var import = new Button { Content = Strings.Settings_ColorSetImport };
        import.Click += async (_, _) => await ImportColorSetAsync();
        var export = new Button { Content = Strings.Settings_ColorSetExport };
        export.Click += async (_, _) => await ExportColorSetAsync();
        _deleteButton = new Button { Content = Strings.Settings_ColorSetDelete, Visibility = _colors!.CanDelete ? Visibility.Visible : Visibility.Collapsed };
        _deleteButton.Click += async (_, _) => await DeleteColorSetAsync();
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(import);
        panel.Children.Add(export);
        panel.Children.Add(_deleteButton);
        return panel;
    }

    private void OpenPicker(Button anchor, ColorRowViewModel row, bool dark)
    {
        var picker = new ColorPicker
        {
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
            Color = Ui.Brush(Shown(row.Key, dark)).Color,
        };
        AutomationProperties.SetName(picker, row.Label);
        var note = new InfoBar { IsOpen = false, IsClosable = false, Visibility = Visibility.Collapsed };
        var panel = new StackPanel { Spacing = 8, Width = 300 };
        panel.Children.Add(new TextBlock
        {
            Text = $"{row.Label} · {(dark ? Strings.Settings_ColorSetDark : Strings.Settings_ColorSetLight)}",
            FontWeight = FontWeights.SemiBold,
        });
        panel.Children.Add(picker);
        panel.Children.Add(note);

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = PickerRest;
        timer.IsRepeating = false;
        string? pending = null;
        var hasPending = false;

        void Commit()
        {
            timer.Stop();
            if (!hasPending) return;
            hasPending = false;
            _preview = null;
            _colors!.SetColor(row.Key, dark, pending);
        }

        void ShowNote(string? value)
        {
            var text = ColorSetEditorViewModel.Note(row.Key, dark, value);
            note.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
            note.IsOpen = text is not null;
            if (text is null) return;
            note.Severity = text.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
            note.Message = text.Text;
        }

        void Preview(string? value)
        {
            pending = value;
            hasPending = true;
            _preview = (row.Key, dark, value);
            PaintSwatches();
            ShowNote(value);
            timer.Start();
        }

        timer.Tick += (_, _) => Commit();
        // The picker may report its starting color as a change; that must not set an unset accent.
        var initial = Hex(picker.Color);
        picker.ColorChanged += (_, e) =>
        {
            var value = Hex(e.NewColor);
            if (!hasPending && value == initial) return;
            Preview(value);
        };

        if (row.IsAccent)
        {
            var useWindows = new Button { Content = Strings.Settings_ColorUseWindowsAccent };
            useWindows.Click += (_, _) =>
            {
                Preview(null);
                Commit();
            };
            panel.Children.Add(useWindows);
        }

        ShowNote(row.Value(dark));
        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Bottom };
        flyout.Closed += (_, _) =>
        {
            Commit();
            _preview = null;
            PaintSwatches();
        };
        flyout.ShowAt(anchor);
    }

    /// <summary>The color a swatch shows: the one being picked, the set's, or for an unset accent the Windows accent.</summary>
    private string Shown(string key, bool dark)
    {
        if (_preview is { } p && p.Key == key && p.Dark == dark && p.Value is not null) return p.Value;
        var value = _preview is { } q && q.Key == key && q.Dark == dark ? null : _colors!.Rows.Single(r => r.Key == key).Value(dark);
        return value ?? SystemAccent(dark);
    }

    private static string SystemAccent(bool dark)
    {
        var color = new UISettings().GetColorValue(dark ? UIColorType.AccentLight2 : UIColorType.AccentDark1);
        return Hex(color);
    }

    private void PaintSwatches()
    {
        foreach (var ((key, dark), (button, swatch)) in _swatches)
        {
            swatch.Fill = Ui.Brush(Shown(key, dark));
            var unset = key == "accent" && _colors!.Rows[0].Value(dark) is null && !(_preview is { } p && p.Key == key && p.Dark == dark && p.Value is not null);
            ToolTipService.SetToolTip(button, unset ? Strings.Settings_ColorWindowsAccent : Shown(key, dark));
        }
        PaintSample();
    }

    /// <summary>A button in the accent, three status labels, the importance mark and the dark page, in this page's theme.</summary>
    private void PaintSample()
    {
        if (_colors is null) return;
        var dark = Ui.ThemeOf(ColorSetPanel) == ElementTheme.Dark;
        _sample.Children.Clear();

        _sample.Children.Add(new Border
        {
            Background = Ui.Brush(Shown("accent", dark)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 5, 12, 6),
            Child = new TextBlock { Text = Strings.Settings_ColorSampleButton, Foreground = new SolidColorBrush(dark ? Colors.Black : Colors.White) },
        });
        foreach (var (key, label) in new[]
                 {
                     ("statusBusy", Strings.Settings_ColorStatusBusy),
                     ("statusTentative", Strings.Settings_ColorStatusTentative),
                     ("statusAway", Strings.Settings_ColorStatusAway),
                 })
        {
            var color = Ui.Brush(Shown(key, dark)).Color;
            var tint = color;
            tint.A = 0x33;
            _sample.Children.Add(new Border
            {
                Background = new SolidColorBrush(tint),
                BorderBrush = new SolidColorBrush(color),
                BorderThickness = new Thickness(3, 0, 0, 0),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(6, 3, 8, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = label, FontSize = 12 },
            });
        }
        _sample.Children.Add(new FontIcon
        {
            Glyph = "",
            FontSize = 16,
            Foreground = Ui.Brush(Shown("importance", dark)),
            VerticalAlignment = VerticalAlignment.Center,
        });
        _sample.Children.Add(new Border
        {
            Background = Ui.Brush(Shown("messageBackground", true)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 5, 10, 6),
            Child = new TextBlock { Text = Strings.Settings_ColorSampleDarkPage, Foreground = new SolidColorBrush(Colors.White), FontSize = 12 },
        });
    }

    private async Task ImportColorSetAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        var file = await picker.PickSingleFileAsync();
        if (file is not null) _colors!.Import(file.Path);
    }

    private async Task ExportColorSetAsync()
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = _colors!.Selected.Name };
        picker.FileTypeChoices.Add(Strings.Settings_ColorSet, [".json"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        var file = await picker.PickSaveFileAsync();
        if (file is not null) _colors.Export(file.Path);
    }

    private async Task DeleteColorSetAsync()
    {
        var name = _colors!.Selected.Name;
        if (await Dialogs.ConfirmAsync(XamlRoot, Strings.Settings_ColorSetDelete, Loc.Format(Strings.Settings_ColorSetDeleteConfirm, name)))
            _colors.Delete();
    }

    private static string Hex(Windows.UI.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
