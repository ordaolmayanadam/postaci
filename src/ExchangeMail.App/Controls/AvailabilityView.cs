using System.Globalization;
using ExchangeMail.App.Helpers;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace ExchangeMail.App.Controls;

/// <summary>An availability row: the person's free/busy, the row's label ("You", a name, else the address) and the name its initials come from.</summary>
public sealed record AvailabilityRow(AttendeeAvailability Person, string Label, string PictureName);

/// <summary>
/// Scheduling-assistant style timeline: one row per person with their busy blocks, drawn as the week view draws
/// events (a light tint with a solid strip on the left) over faint hour lines, and the proposed meeting time as one
/// band across all rows, its times above it. The band follows a changed time without loading again
/// (<see cref="MoveProposal"/>).
/// </summary>
public sealed partial class AvailabilityView : UserControl
{
    private const int FirstHour = 7;
    private const int LastHour = 20;
    private const double RowHeight = 24;
    private const double NameWidth = 170;
    internal const double StripWidth = 3;
    internal const byte TintAlpha = 0x44;

    private readonly Grid _grid = new() { ColumnSpacing = 8, RowSpacing = 4 };
    private DateTime _windowStart;
    private readonly TimeSpan _windowLength = TimeSpan.FromHours(LastHour - FirstHour);

    // The proposed time: a band over the rows and its times in the top row.
    private readonly Canvas _bandLayer = new() { IsHitTestVisible = false };
    private readonly Rectangle _bandFill = new() { Height = 0 };
    private readonly Rectangle _bandEdge = new() { Height = 0 };
    private readonly Canvas _bandLabelRow = new() { Height = 16 };
    private readonly TextBlock _bandLabel = new() { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private (double From, double To)? _proposal;
    private string _proposalText = "";

    public AvailabilityView()
    {
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameWidth) });
        _grid.ColumnDefinitions.Add(new ColumnDefinition());
        _bandFill.Style = Ui.AppStyle("ProposalFillStyle");
        _bandEdge.Style = Ui.AppStyle("ProposalEdgeStyle");
        _bandLabel.Style = Ui.AppStyle("ProposalLabelStyle");
        _bandLayer.Children.Add(_bandFill);
        _bandLayer.Children.Add(_bandEdge);
        _bandLabelRow.Children.Add(_bandLabel);
        _bandLayer.SizeChanged += (_, _) => PlaceBand();
        _bandLabelRow.SizeChanged += (_, _) => PlaceBand();
        _bandLabel.SizeChanged += (_, _) => PlaceBand();
        Content = _grid;
    }

    private double Fraction(DateTime local) => Math.Clamp((local - _windowStart) / _windowLength, 0, 1);

    public void Show(DateTime day, IReadOnlyList<AvailabilityRow> rows, DateTimeOffset? proposedStart, DateTimeOffset? proposedEnd)
    {
        _grid.Children.Clear();
        _grid.RowDefinitions.Clear();
        _windowStart = day.Date.AddHours(FirstHour);

        // The proposed time's start and end, over the band.
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _bandLabel.FontSize = 12 * Ui.TextScale;
        Place(_bandLabelRow, 0, 1);

        // Hour labels.
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var labels = new Canvas { Height = 16 };
        var labelItems = new List<(TextBlock Label, double Fraction)>();
        for (var h = FirstHour; h <= LastHour; h += 2)
        {
            var label = new TextBlock { Text = $"{h:00}", FontSize = 12 * Ui.TextScale, Opacity = 0.7 };
            labels.Children.Add(label);
            labelItems.Add((label, (double)(h - FirstHour) / (LastHour - FirstHour)));
        }
        labels.SizeChanged += (_, _) =>
        {
            foreach (var (label, f) in labelItems) Canvas.SetLeft(label, f * labels.ActualWidth - label.ActualWidth / 2);
        };
        Place(labels, 1, 1);

        var row = 2;
        foreach (var r in rows)
        {
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            Place(NameCell(r), row, 0);
            Place(Track(r.Person), row, 1);
            row++;
        }

        // One band over all the people's rows.
        Grid.SetRowSpan(_bandLayer, Math.Max(1, rows.Count));
        Place(_bandLayer, 2, 1);

        // Legend, drawn as the blocks are.
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var status in new[] { FreeBusyStatus.Busy, FreeBusyStatus.Tentative, FreeBusyStatus.OOF })
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var swatch = new Grid { Width = 12, Height = 12 };
            swatch.Children.Add(new Rectangle { Fill = Palette.StatusBrush(StatusKinds.Of(status), this, TintAlpha) });
            swatch.Children.Add(new Rectangle { Width = 2, HorizontalAlignment = HorizontalAlignment.Left, Fill = Palette.StatusBrush(StatusKinds.Of(status), this) });
            item.Children.Add(swatch);
            item.Children.Add(new TextBlock { Text = StatusText(status), FontSize = 12 * Ui.TextScale });
            legend.Children.Add(item);
        }
        Place(legend, row, 1);

        MoveProposal(proposedStart, proposedEnd);
    }

    /// <summary>Moves the proposed time's band (none for an all-day event or without times) without loading again.</summary>
    public void MoveProposal(DateTimeOffset? start, DateTimeOffset? end)
    {
        if (start is { } s && end is { } e && e > s)
        {
            _proposal = (Fraction(s.LocalDateTime), Fraction(e.LocalDateTime));
            _proposalText = $"{s.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}–{e.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}";
        }
        else
        {
            _proposal = null;
            _proposalText = "";
        }
        _bandLabel.Text = _proposalText;
        PlaceBand();
    }

    private void PlaceBand()
    {
        var visible = _proposal is not null;
        _bandFill.Visibility = _bandEdge.Visibility = _bandLabel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (_proposal is not { } p) return;
        var width = _bandLayer.ActualWidth;
        var left = p.From * width;
        var bandWidth = Math.Max(2, (p.To - p.From) * width);
        foreach (var rect in new[] { _bandFill, _bandEdge })
        {
            Canvas.SetLeft(rect, left);
            rect.Width = bandWidth;
            rect.Height = _bandLayer.ActualHeight;
        }
        // The times start at the band's left edge, kept inside the timeline.
        Canvas.SetLeft(_bandLabel, Math.Clamp(left, 0, Math.Max(0, _bandLabelRow.ActualWidth - _bandLabel.ActualWidth)));
    }

    /// <summary>"You" or the name, after the person's initials in their color; the address (or the server's error) in the tooltip.</summary>
    private static FrameworkElement NameCell(AvailabilityRow row)
    {
        var cell = new Grid { ColumnSpacing = 6, Opacity = row.Person.Error is null ? 1 : 0.6 };
        cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cell.ColumnDefinitions.Add(new ColumnDefinition());
        var picture = new PersonPicture
        {
            Width = 20, Height = 20, DisplayName = row.PictureName, VerticalAlignment = VerticalAlignment.Center,
            Style = Ui.AvatarStyle(row.Person.Address),
        };
        AutomationProperties.SetAccessibilityView(picture, AccessibilityView.Raw);
        cell.Children.Add(picture);
        var name = new TextBlock { Text = row.Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        cell.Children.Add(name);
        ToolTipService.SetToolTip(cell, row.Person.Error ?? row.Person.Address);
        return cell;
    }

    private Canvas Track(AttendeeAvailability person)
    {
        var track = new Canvas { Style = Ui.AppStyle("AvailabilityTrackStyle") };
        var placed = new List<(FrameworkElement Element, double From, double To, bool Strip)>();

        // Faint lines on the hours, to read where a block starts.
        for (var h = FirstHour + 1; h < LastHour; h++)
        {
            var line = new Rectangle { Width = 1, Height = RowHeight, Style = Ui.AppStyle("AvailabilityHourLineStyle") };
            track.Children.Add(line);
            var f = (double)(h - FirstHour) / (LastHour - FirstHour);
            placed.Add((line, f, f, false));
        }
        if (person.Error is not null)
            track.Children.Add(new TextBlock { Text = Strings.Availability_NoInfo, FontSize = 12 * Ui.TextScale, Opacity = 0.7, Margin = new Thickness(6, 3, 0, 0) });

        foreach (var busy in person.Busy)
        {
            var kind = StatusKinds.Of(busy.Status);
            var from = Fraction(busy.Start.LocalDateTime);
            var to = Fraction(busy.End.LocalDateTime);
            var tint = new Rectangle { Fill = Palette.StatusBrush(kind, this, TintAlpha), Height = RowHeight };
            var strip = new Rectangle { Fill = Palette.StatusBrush(kind, this), Height = RowHeight, Width = StripWidth };
            ToolTipService.SetToolTip(tint, $"{busy.Start.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)} – {busy.End.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)} · {StatusText(busy.Status)}");
            track.Children.Add(tint);
            track.Children.Add(strip);
            placed.Add((tint, from, to, false));
            placed.Add((strip, from, from, true));
        }
        track.SizeChanged += (_, _) =>
        {
            foreach (var (element, from, to, strip) in placed)
            {
                Canvas.SetLeft(element, from * track.ActualWidth);
                if (element is Rectangle { Width: 1 } || strip) continue;
                element.Width = Math.Max(StripWidth, (to - from) * track.ActualWidth);
            }
        };
        return track;
    }

    private void Place(FrameworkElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        _grid.Children.Add(element);
    }

    internal static string StatusText(FreeBusyStatus status) => status switch
    {
        FreeBusyStatus.Tentative => Strings.Response_Tentative,
        FreeBusyStatus.OOF => Strings.FreeBusy_Away,
        FreeBusyStatus.WorkingElsewhere => Strings.Availability_WorkingElsewhere,
        FreeBusyStatus.NoData => Strings.Availability_NoInfo,
        _ => Strings.FreeBusy_Busy,
    };
}
