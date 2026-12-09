using System.Globalization;
using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace ExchangeMail.App.Controls;

/// <summary>
/// Outlook-style day/week grid: one column per day, events positioned by time, overlapping events side by side.
/// Events you can edit are moved by dragging (15-minute steps, across days) and get a new end time by dragging their
/// lower edge; double-click a slot to create one.
/// </summary>
public sealed partial class WeekGridView : UserControl
{
    private const double HourHeight = 48;
    // Wide enough for "Tüm gün" on one line at the default text size; larger text still wraps it.
    private const double TimeColumnWidth = 60;
    private const double NowDotSize = 10;
    private const int SnapMinutes = 15;
    private const double DragThreshold = 4;
    /// <summary>Height of the strip at a block's lower edge that resizes instead of moving.</summary>
    private const double ResizeEdge = 6;

    private readonly Grid _header = new() { Padding = new Thickness(0, 0, 0, 4) };
    private readonly Grid _allDay = new();
    private readonly Grid _body = new() { Height = 24 * HourHeight };
    private readonly ScrollViewer _scroll;

    private DateTime _start = DateTime.Today;
    private int _days = 7;
    private IReadOnlyList<CalendarEntryViewModel> _events = [];
    private CalendarEntryViewModel? _selected;
    private bool _scrolledToMorning;
    private ElementTheme _renderedTheme;
    private ViewModels.Theming.ColorSet? _renderedSet;
    private bool _renderedHighContrast;

    private DragState? _drag;

    public WeekGridView()
    {
        _scroll = new ScrollViewer
        {
            Content = _body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition(),
            },
        };
        root.Children.Add(_header);
        root.Children.Add(_allDay);
        root.Children.Add(_scroll);
        Grid.SetRow(_allDay, 1);
        Grid.SetRow(_scroll, 2);
        Content = root;

        // Chips take their status colors for the theme in effect when drawn (see Palette): redraw on a theme change,
        // and when the cached calendar page comes back after the theme or the color set was changed in Settings.
        Loaded += (_, _) =>
        {
            if (Ui.ThemeOf(this) != _renderedTheme || _renderedSet != ViewModels.Theming.ColorSetLibrary.Shared.Current
                || _renderedHighContrast != Palette.IsHighContrast) Render();
            ScrollToMorning();
            Palette.HighContrastChanged += OnHighContrastChanged;
        };
        Unloaded += (_, _) => Palette.HighContrastChanged -= OnHighContrastChanged;
        ActualThemeChanged += (_, _) => Render();
    }

    // A high contrast theme turned on or off while the calendar is shown.
    private void OnHighContrastChanged(object? sender, EventArgs e) => Render();

    /// <summary>An event block was clicked.</summary>
    public event EventHandler<CalendarEntryViewModel>? EventSelected;

    /// <summary>An event block was double-clicked.</summary>
    public event EventHandler<CalendarEntryViewModel>? EventOpened;

    /// <summary>An empty slot was double-clicked; the argument is the slot's local start time.</summary>
    public event EventHandler<DateTime>? SlotDoubleTapped;

    /// <summary>An event was dragged to a new local start time.</summary>
    public event EventHandler<(CalendarEntryViewModel Entry, DateTime NewStart)>? EventMoved;

    /// <summary>An event's lower edge was dragged to a new local end time.</summary>
    public event EventHandler<(CalendarEntryViewModel Entry, DateTime NewEnd)>? EventResized;

    /// <summary>An event is held with the pointer (pressed, maybe being dragged); <see cref="Show"/> would drop it.</summary>
    public bool IsInteracting => _drag is not null;

    public void Show(DateTime start, int days, IReadOnlyList<CalendarEntryViewModel> events, CalendarEntryViewModel? selected)
    {
        _start = start.Date;
        _days = Math.Max(1, days);
        _events = events;
        _selected = selected;
        Render();
    }

    public void Select(CalendarEntryViewModel? selected)
    {
        if (_selected == selected) return;
        _selected = selected;
        Render();
    }

    private void ScrollToMorning()
    {
        if (_scrolledToMorning || !IsLoaded) return;
        _scrolledToMorning = true;
        _scroll.ChangeView(null, 7.5 * HourHeight, null, disableAnimation: true);
    }

    private void Render()
    {
        // A redraw in the middle of a drag drops it; its cursor must go with it.
        _drag = null;
        ProtectedCursor = null;
        _renderedTheme = Ui.ThemeOf(this);
        _renderedSet = ViewModels.Theming.ColorSetLibrary.Shared.Current;
        _renderedHighContrast = Palette.IsHighContrast;
        foreach (var grid in new[] { _header, _allDay, _body })
        {
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TimeColumnWidth) });
            for (var d = 0; d < _days; d++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        _body.Children.Add(TimeLabels());
        var culture = CultureInfo.CurrentCulture;
        var anyAllDay = false;

        for (var d = 0; d < _days; d++)
        {
            var day = _start.AddDays(d);
            var isToday = day == DateTime.Today;

            var title = new TextBlock
            {
                Text = _days == 1 ? day.ToString("dddd", culture) + ", " + ViewModels.MailFormat.DayMonth(day) : day.ToString("ddd d", culture),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            // Today's name sits on an accent label, which stands out whatever the accent color is.
            if (isToday)
            {
                title.Style = Ui.AppStyle("TodayHeaderTextStyle");
                AddToColumn(_header, new Border { Child = title, Style = Ui.AppStyle("TodayHeaderStyle") }, d);
            }
            else
            {
                AddToColumn(_header, title, d);
            }

            var allDayEvents = _events.Where(e => IsAllDayLike(e) && Covers(e, day)).ToList();
            anyAllDay |= allDayEvents.Count > 0;
            var strip = new StackPanel { Spacing = 2, Margin = new Thickness(2, 0, 2, 4) };
            foreach (var e in allDayEvents) strip.Children.Add(Chip(e, height: null));
            AddToColumn(_allDay, strip, d);

            AddToColumn(_body, DayColumn(day, isToday), d);
        }

        // The all-day row says what it is in the hours' column, in the hour labels' look.
        _allDay.Children.Add(new TextBlock
        {
            Text = ExchangeMail.Core.Localization.Strings.Calendar_AllDay,
            FontSize = 12 * Ui.TextScale,
            Opacity = 0.7,
            Margin = new Thickness(8, 2, 0, 4),
            TextWrapping = TextWrapping.Wrap,
        });
        _allDay.Visibility = anyAllDay ? Visibility.Visible : Visibility.Collapsed;
        DispatcherQueue.TryEnqueue(ScrollToMorning);
    }

    private static void AddToColumn(Grid grid, FrameworkElement element, int day)
    {
        Grid.SetColumn(element, day + 1);
        grid.Children.Add(element);
    }

    private static Canvas TimeLabels()
    {
        var canvas = new Canvas();
        for (var h = 1; h < 24; h++)
        {
            var label = new TextBlock { Text = $"{h:00}:00", FontSize = 12 * Ui.TextScale, Opacity = 0.7 };
            Canvas.SetLeft(label, 8);
            Canvas.SetTop(label, h * HourHeight - 8);
            canvas.Children.Add(label);
        }
        return canvas;
    }

    private Grid DayColumn(DateTime day, bool isToday)
    {
        var lines = new StackPanel();
        for (var h = 0; h < 24; h++)
            lines.Children.Add(new Border { Height = HourHeight, Style = Ui.AppStyle("CalendarHourLineStyle") });

        var canvas = new Canvas { Background = new SolidColorBrush(Colors.Transparent) };
        canvas.DoubleTapped += (_, e) =>
        {
            var minutes = Math.Clamp((int)(e.GetPosition(canvas).Y / HourHeight * 60) / 30 * 30, 0, 23 * 60 + 30);
            SlotDoubleTapped?.Invoke(this, day.AddMinutes(minutes));
        };

        foreach (var layout in LayoutDay(day))
        {
            var height = Math.Max(20, layout.Height - 2);
            var chip = Chip(layout.Entry, height);
            chip.Tag = layout;
            chip.Height = height;
            Canvas.SetTop(chip, layout.Top);
            canvas.Children.Add(chip);
        }
        canvas.SizeChanged += (_, _) => PositionChips(canvas);

        // Faint washes: today in the accent, the weekend in the theme's neutral fill.
        var column = new Grid();
        if (isToday) column.Children.Add(new Border { Style = Ui.AppStyle("TodayColumnWashStyle") });
        else if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) column.Children.Add(new Border { Style = Ui.AppStyle("WeekendColumnWashStyle") });
        column.Children.Add(lines);
        column.Children.Add(canvas);

        if (isToday)
        {
            var now = DateTime.Now;
            var top = now.TimeOfDay.TotalHours * HourHeight;
            var line = new Rectangle { Style = Ui.AppStyle("NowLineStyle"), IsHitTestVisible = false };
            Canvas.SetTop(line, top);
            canvas.Children.Add(line);
            canvas.SizeChanged += (_, _) => line.Width = canvas.ActualWidth;
            // A dot at its start, centered on the column's edge, so the thin line is easy to find.
            var dot = new Ellipse { Style = Ui.AppStyle("NowDotStyle"), IsHitTestVisible = false };
            Canvas.SetTop(dot, top + 1 - NowDotSize / 2);
            Canvas.SetLeft(dot, -NowDotSize / 2);
            canvas.Children.Add(dot);
        }
        return column;
    }

    private static void PositionChips(Canvas canvas)
    {
        var width = canvas.ActualWidth;
        foreach (var child in canvas.Children)
        {
            if (child is not Border { Tag: ChipLayout layout } chip) continue;
            var columnWidth = (width - 4) / layout.Columns;
            Canvas.SetLeft(chip, 2 + layout.Column * columnWidth);
            chip.Width = Math.Max(10, columnWidth - 2);
        }
    }

    /// <summary>Positions the day's timed events; overlapping events share the width in columns.</summary>
    private List<ChipLayout> LayoutDay(DateTime day)
    {
        var dayEnd = day.AddDays(1);
        var items = _events
            .Where(e => !IsAllDayLike(e))
            .Select(e => (Entry: e, Start: Max(e.Event.Start.LocalDateTime, day), End: Min(e.Event.End.LocalDateTime, dayEnd)))
            .Where(x => x.End > x.Start || (x.Start == x.End && x.Start >= day && x.Start < dayEnd))
            .OrderBy(x => x.Start).ThenByDescending(x => x.End - x.Start)
            .ToList();

        var result = new List<ChipLayout>();
        var cluster = new List<(int Index, int Column)>();
        var columnEnds = new List<DateTime>();
        var clusterEnd = DateTime.MinValue;

        void FinishCluster()
        {
            foreach (var (index, column) in cluster)
                result[index] = result[index] with { Column = column, Columns = Math.Max(1, columnEnds.Count) };
            cluster.Clear();
            columnEnds.Clear();
        }

        foreach (var (entry, start, end) in items)
        {
            var effectiveEnd = end > start ? end : start.AddMinutes(15);
            if (cluster.Count > 0 && start >= clusterEnd) FinishCluster();

            var column = columnEnds.FindIndex(e => e <= start);
            if (column < 0)
            {
                column = columnEnds.Count;
                columnEnds.Add(effectiveEnd);
            }
            else columnEnds[column] = effectiveEnd;
            clusterEnd = cluster.Count == 0 ? effectiveEnd : Max(clusterEnd, effectiveEnd);

            result.Add(new ChipLayout(entry, day, (start - day).TotalHours * HourHeight, (effectiveEnd - start).TotalHours * HourHeight, 0, 1));
            cluster.Add((result.Count - 1, column));
        }
        if (cluster.Count > 0) FinishCluster();
        return result;
    }

    /// <summary>
    /// An event chip. Timed chips (<paramref name="height"/> given) give the subject only the lines that leave room for
    /// the time below it; when not even that fits, the chip shows the subject alone. All-day chips are one line.
    /// </summary>
    private Border Chip(CalendarEntryViewModel entry, double? height)
    {
        const double verticalPadding = 6;
        var subjectLine = 16 * Ui.TextScale;
        var timeLine = 15 * Ui.TextScale;
        var subjectLines = height is { } h ? (int)Math.Floor((h - verticalPadding - timeLine) / subjectLine) : 0;
        var showTime = subjectLines >= 1;

        // Text keeps the theme's own color: the chip is only a light tint of its status color.
        var highContrast = Palette.IsHighContrast;
        var text = new StackPanel();
        text.Children.Add(new TextBlock
        {
            Text = entry.Subject,
            // High contrast themes take no fading: a cancelled event is struck through instead.
            TextDecorations = highContrast && entry.Event.IsCancelled ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None,
            FontSize = 12 * Ui.TextScale,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            // Whole words: a long word is trimmed with an ellipsis instead of being split over two lines.
            TextWrapping = showTime ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap,
            MaxLines = Math.Clamp(subjectLines, 1, 3),
        });
        if (showTime)
        {
            text.Children.Add(new TextBlock
            {
                // The start only: the block's height shows the end, and a range was cut off in narrow columns.
                Text = entry.HasLocation ? $"{entry.StartText} · {entry.Location}" : entry.StartText,
                FontSize = 12 * Ui.TextScale,
                Opacity = 0.8,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        // A light tint of the status color with a solid strip on the left, as in Outlook; the selected chip is
        // outlined instead (its style's border), with a stronger tint. High contrast themes take no tints: the chip
        // is outlined in its status color.
        var selected = entry == _selected;
        var chip = new Border
        {
            Child = text,
            // Transparent rather than none in high contrast: a Border without a background takes no clicks inside.
            Background = highContrast ? new SolidColorBrush(Colors.Transparent) : Palette.StatusBrush(entry.Status, this, selected ? (byte)0x66 : (byte)0x33),
            Padding = new Thickness(6, 3, 6, 3),
            CornerRadius = new CornerRadius(4),
            Opacity = RestingOpacity(entry),
        };
        if (selected && highContrast)
        {
            // Only a border color would tell it apart there: the selection is the highlight, as in lists.
            chip.Background = new SolidColorBrush(Palette.SystemColor("SystemColorHighlightColor"));
            chip.BorderBrush = new SolidColorBrush(Palette.SystemColor("SystemColorHighlightTextColor"));
            chip.BorderThickness = new Thickness(2);
            foreach (var line in text.Children.OfType<TextBlock>()) line.Foreground = new SolidColorBrush(Palette.SystemColor("SystemColorHighlightTextColor"));
        }
        else if (selected)
        {
            chip.Style = Ui.AppStyle("SelectedEventChipStyle");
        }
        else
        {
            chip.BorderBrush = Palette.StatusBrush(entry.Status, this);
            chip.BorderThickness = highContrast ? new Thickness(2) : new Thickness(3, 0, 0, 0);
        }
        ToolTipService.SetToolTip(chip, $"{entry.Subject}\n{entry.TimeText}{(entry.HasLocation ? "\n" + entry.Location : "")}");
        AutomationProperties.SetName(chip, entry.AccessibleName);

        chip.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            EventOpened?.Invoke(this, entry);
        };
        if (height is null) // all-day chips only select; timed chips can also be dragged to a new time
        {
            chip.Tapped += (_, e) =>
            {
                e.Handled = true;
                EventSelected?.Invoke(this, entry);
            };
        }
        else
        {
            chip.PointerPressed += (s, e) => OnChipPressed((Border)s, entry, e);
            chip.PointerMoved += (s, e) => OnChipMoved((Border)s, e);
            chip.PointerReleased += (s, e) => OnChipReleased((Border)s, e);
            chip.PointerCaptureLost += (s, _) => CancelDrag((Border)s);
            chip.PointerExited += (_, _) =>
            {
                if (_drag is null) ProtectedCursor = null;
            };
        }
        return chip;
    }

    /// <summary>The pointer is on the lower edge of a block whose end can be changed (it ends on this day).</summary>
    private static bool IsOnResizeEdge(Border chip, PointerRoutedEventArgs e) =>
        chip.Tag is ChipLayout { Entry.CanEdit: true } layout
        && layout.Entry.Event.End.LocalDateTime <= layout.Day.AddDays(1)
        && e.GetCurrentPoint(chip).Position.Y >= chip.ActualHeight - ResizeEdge;

    private void OnChipPressed(Border chip, CalendarEntryViewModel entry, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_body);
        if (!point.Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        _drag = new DragState(chip, entry, point.Position, IsOnResizeEdge(chip, e));
        chip.CapturePointer(e.Pointer);
    }

    private void OnChipMoved(Border chip, PointerRoutedEventArgs e)
    {
        if (_drag is null)
        {
            // Hovering: the lower edge shows the resize cursor.
            ProtectedCursor = IsOnResizeEdge(chip, e) ? InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth) : null;
            return;
        }
        if (_drag is not { } drag || drag.Chip != chip) return;
        var position = e.GetCurrentPoint(_body).Position;
        var dx = position.X - drag.Origin.X;
        var dy = position.Y - drag.Origin.Y;

        if (!drag.IsDragging)
        {
            if (Math.Abs(dx) < DragThreshold && Math.Abs(dy) < DragThreshold) return;
            if (!drag.Entry.CanEdit) return; // read-only: treat as a click on release
            drag.IsDragging = true;
            chip.Opacity = 0.75;
            ProtectedCursor = InputSystemCursor.Create(drag.IsResize ? InputSystemCursorShape.SizeNorthSouth : InputSystemCursorShape.SizeAll);
        }

        if (drag.IsResize)
            chip.Height = Math.Max(20, drag.Height + ResizeMinutes(chip, dy) / 60.0 * HourHeight);
        else
        {
            var (days, minutes) = Snap(chip, dx, dy);
            chip.RenderTransform = new TranslateTransform { X = days * DayWidth(chip), Y = minutes / 60.0 * HourHeight };
        }
        e.Handled = true;
    }

    private void OnChipReleased(Border chip, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag || drag.Chip != chip) return;
        e.Handled = true;
        _drag = null;
        chip.ReleasePointerCapture(e.Pointer);
        ProtectedCursor = null;

        if (!drag.IsDragging)
        {
            EventSelected?.Invoke(this, drag.Entry);
            return;
        }

        var position = e.GetCurrentPoint(_body).Position;
        if (drag.IsResize)
        {
            var change = ResizeMinutes(chip, position.Y - drag.Origin.Y);
            if (change == 0)
            {
                Restore(chip, drag);
                return;
            }
            EventResized?.Invoke(this, (drag.Entry, drag.Entry.Event.End.LocalDateTime.AddMinutes(change)));
            return;
        }

        var (days, minutes) = Snap(chip, position.X - drag.Origin.X, position.Y - drag.Origin.Y);
        if (days == 0 && minutes == 0)
        {
            Restore(chip, drag);
            return;
        }
        EventMoved?.Invoke(this, (drag.Entry, drag.Entry.Event.Start.LocalDateTime.AddDays(days).AddMinutes(minutes)));
    }

    private void CancelDrag(Border chip)
    {
        if (_drag is not { } drag || drag.Chip != chip) return;
        _drag = null;
        Restore(chip, drag);
        ProtectedCursor = null;
    }

    private static void Restore(Border chip, DragState drag)
    {
        chip.RenderTransform = null;
        chip.Height = drag.Height;
        chip.Opacity = RestingOpacity(drag.Entry);
    }

    // Cancelled and ended events are faded (see CalendarEntryViewModel.ChipOpacity), except in high contrast themes
    // (a cancelled one is struck through there).
    private static double RestingOpacity(CalendarEntryViewModel entry) => Ui.FullInHighContrast(entry.RestingOpacity);

    /// <summary>
    /// How many minutes the end moves for a vertical drag of <paramref name="dy"/>: in 15-minute steps, leaving the
    /// event at least 15 minutes long and ending by midnight.
    /// </summary>
    private static int ResizeMinutes(Border chip, double dy)
    {
        if (chip.Tag is not ChipLayout layout) return 0;
        var e = layout.Entry.Event;
        var minutes = (int)Math.Round(dy / HourHeight * 60 / SnapMinutes) * SnapMinutes;
        var shortest = SnapMinutes - (int)(e.End - e.Start).TotalMinutes;
        var latest = (int)(layout.Day.AddDays(1) - e.End.LocalDateTime).TotalMinutes;
        return Math.Clamp(minutes, Math.Min(shortest, latest), latest);
    }

    private (int Days, int Minutes) Snap(Border chip, double dx, double dy)
    {
        var dayWidth = DayWidth(chip);
        var days = dayWidth > 0 ? (int)Math.Round(dx / dayWidth) : 0;
        var minutes = (int)Math.Round(dy / HourHeight * 60 / SnapMinutes) * SnapMinutes;
        return (days, minutes);
    }

    private static double DayWidth(Border chip) => (chip.Parent as Canvas)?.ActualWidth ?? 0;

    private static bool IsAllDayLike(CalendarEntryViewModel e) =>
        e.Event.IsAllDay || e.Event.End - e.Event.Start >= TimeSpan.FromHours(24);

    private static bool Covers(CalendarEntryViewModel e, DateTime day)
    {
        // All-day items run from local midnight to local midnight (Exchange returns them in UTC).
        var start = e.Event.IsAllDay ? e.Event.Start.LocalDateTime.Date : e.Event.Start.LocalDateTime;
        var end = e.Event.IsAllDay ? e.Event.End.LocalDateTime.Date : e.Event.End.LocalDateTime;
        return start < day.AddDays(1) && end > day;
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    private sealed record ChipLayout(CalendarEntryViewModel Entry, DateTime Day, double Top, double Height, int Column, int Columns);

    /// <summary>A block being moved, or resized when the press was on its lower edge.</summary>
    private sealed class DragState(Border chip, CalendarEntryViewModel entry, Point origin, bool isResize)
    {
        public Border Chip { get; } = chip;
        public CalendarEntryViewModel Entry { get; } = entry;
        public Point Origin { get; } = origin;
        public bool IsResize { get; } = isResize;
        public double Height { get; } = chip.Height;
        public bool IsDragging { get; set; }
    }
}
