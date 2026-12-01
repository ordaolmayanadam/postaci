using ExchangeMail.App.Helpers;
using ExchangeMail.Core.Ews;
using ExchangeMail.ViewModels;
using ExchangeMail.ViewModels.Theming;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace ExchangeMail.App.Views;

/// <summary>
/// Marks in the small month for the days that have events, with WinUI's own density mark in the busy color. The
/// small month shows six weeks and can be scrolled to other months, more than the range the page loads, so each month
/// it shows is read once on its own (from a week before it to two weeks after); the loaded range refreshes its days
/// whenever it reloads (an event added, moved or deleted).
/// </summary>
public sealed partial class CalendarPage
{
    private readonly HashSet<DateTime> _busyDays = [];
    private readonly HashSet<DateTime> _busyMonthsRead = [];
    // The day cells WinUI has realized, by date (cells are recycled for other dates as the month scrolls).
    private readonly Dictionary<DateTime, CalendarViewDayItem> _dayItems = [];
    private readonly Dictionary<CalendarViewDayItem, DateTime> _itemDays = [];

    private void SetUpBusyDays()
    {
        MonthView.CalendarViewDayItemChanging += OnDayItemChanging;
        MonthView.ActualThemeChanged += (_, _) => MarkAllBusyDays();
        Palette.HighContrastChanged += (_, _) => MarkAllBusyDays();
        ColorSetLibrary.Shared.CurrentChanged += (_, _) => MarkAllBusyDays();
    }

    private void OnDayItemChanging(CalendarView sender, CalendarViewDayItemChangingEventArgs args)
    {
        var item = args.Item;
        var day = item.Date.Date;
        if (_itemDays.Remove(item, out var previous) && _dayItems.TryGetValue(previous, out var held) && held == item)
            _dayItems.Remove(previous);
        _itemDays[item] = day;
        _dayItems[day] = item;
        Mark(item, day);
        ReadMonth(day);
    }

    /// <summary>After a reload, the loaded range's days as they are now (and the months already shown, once the page has its view model).</summary>
    private void RefreshBusyDays()
    {
        var (start, end) = ViewModel.GetRange();
        _busyDays.RemoveWhere(d => d >= start.Date && d < end.Date);
        _busyDays.UnionWith(CalendarFormat.BusyDays(ViewModel.Events.Select(e => e.Event), start, end));
        foreach (var day in _dayItems.Keys.ToList()) ReadMonth(day);
        MarkAllBusyDays();
    }

    private async void ReadMonth(DateTime day)
    {
        if (ViewModel is null) return;
        var month = new DateTime(day.Year, day.Month, 1);
        if (!_busyMonthsRead.Add(month)) return;
        var from = month.AddDays(-7);
        var to = month.AddMonths(1).AddDays(14);
        try
        {
            var days = await ViewModel.FindBusyDaysAsync(from, to);
            _busyDays.RemoveWhere(d => d >= from && d < to);
            _busyDays.UnionWith(days);
            MarkAllBusyDays();
        }
        catch (Exception ex) when (ex is EwsException or HttpRequestException or TaskCanceledException)
        {
            // The marks are a convenience: without them the small month still works. Tried again on the next reload.
            _busyMonthsRead.Remove(month);
            Diagnostics.Log("Reading the small month's busy days", ex);
        }
    }

    private void MarkAllBusyDays()
    {
        foreach (var (day, item) in _dayItems) Mark(item, day);
    }

    private void Mark(CalendarViewDayItem item, DateTime day)
    {
        if (_busyDays.Contains(day)) item.SetDensityColors([Palette.Status(StatusKind.Busy, MonthView)]);
        else item.SetDensityColors(Array.Empty<Color>());
    }
}
