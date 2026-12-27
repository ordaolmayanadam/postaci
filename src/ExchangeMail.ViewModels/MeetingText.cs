using System.Globalization;
using ExchangeMail.Core.Localization;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// How a meeting's time reads where it heads something (the invitation band in the reading pane, the calendar's
/// details): a small calendar page, the day and times, the length.
/// </summary>
public static class MeetingText
{
    /// <summary>The calendar page's month, short and in capitals ("ARA").</summary>
    public static string Month(DateTimeOffset start) =>
        start.ToLocalTime().ToString("MMM", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);

    public static string Day(DateTimeOffset start) => start.ToLocalTime().Day.ToString(CultureInfo.CurrentCulture);

    /// <summary>"Perşembe 3 Aralık · 14:00 – 15:00"; "… · Tüm gün" all day; both days when it runs into another.</summary>
    public static string When(DateTimeOffset start, DateTimeOffset end, bool allDay)
    {
        var culture = CultureInfo.CurrentCulture;
        var from = start.ToLocalTime();
        var to = end.ToLocalTime();
        var day = $"{from.ToString("dddd", culture)} {MailFormat.DayMonth(from.Date)}";
        if (allDay)
        {
            var lastDay = to.Date.AddDays(-1);
            return lastDay <= from.Date
                ? $"{day} · {Strings.Calendar_AllDay}"
                : $"{day} – {MailFormat.DayMonth(lastDay)} · {Strings.Calendar_AllDay}";
        }
        return from.Date == to.Date
            ? $"{day} · {from.ToString("t", culture)} – {to.ToString("t", culture)}"
            : $"{day} {from.ToString("t", culture)} – {to.ToString("f", culture)}";
    }

    /// <summary>"(1 sa 30 dk)" beside the time; none for a one-day all-day event.</summary>
    public static string Duration(DateTimeOffset start, DateTimeOffset end, bool allDay)
    {
        var from = start.ToLocalTime();
        var to = end.ToLocalTime();
        if (allDay && to.Date.AddDays(-1) <= from.Date) return "";
        var length = allDay
            ? CalendarFormat.Duration(from.Date, to.Date.AddDays(-1), allDay: true)
            : CalendarFormat.Duration(from.DateTime, to.DateTime, allDay: false);
        // Non-breaking spaces: "(1 sa 30 dk)" wraps whole, never as "(1 sa 30" over "dk)".
        return length.Length == 0 ? "" : $"({length.Replace(' ', ' ')})";
    }

    /// <summary>"Bugün" or "Yarın" for an event starting today or tomorrow, else empty.</summary>
    public static string RelativeDay(DateTimeOffset start, DateTime? today = null)
    {
        var day = start.ToLocalTime().Date;
        var now = today ?? DateTime.Today;
        return day == now ? Strings.Calendar_Today : day == now.AddDays(1) ? Strings.Calendar_Tomorrow : "";
    }
}

/// <summary>
/// Whether a meeting's time is free in the calendar, as the invitation band and an unanswered meeting's details say it:
/// "Bu saatte takviminiz boş", or "Çakışıyor: Bütçe toplantısı 14:00 – 15:30 ve 1 etkinlik daha"; "Bu toplantının zamanı
/// geçti" once it is over.
/// </summary>
public sealed class TimeStatus
{
    private readonly IReadOnlyList<CalendarEvent> _conflicts;

    private TimeStatus(IReadOnlyList<CalendarEvent> conflicts, bool isOver)
    {
        _conflicts = conflicts;
        IsOver = isOver;
    }

    /// <summary>
    /// What else in <paramref name="calendar"/> takes up [<paramref name="start"/>, <paramref name="end"/>): not the meeting
    /// itself (<paramref name="self"/>), and not what leaves the time free (free, working elsewhere, cancelled, declined).
    /// Nothing for a meeting that is over (<paramref name="isOver"/>).
    /// </summary>
    public static TimeStatus Of(IEnumerable<CalendarEvent> calendar, DateTimeOffset start, DateTimeOffset end, CalendarEvent? self,
        bool isOver = false) =>
        new(isOver ? [] : calendar
            .Where(e => e != self && (self is null || e.ItemId.Id != self.ItemId.Id) && e.Start < end && e.End > start
                        && !e.IsCancelled && e.MyResponse != ResponseType.Decline
                        && e.FreeBusy is not (FreeBusyStatus.Free or FreeBusyStatus.WorkingElsewhere or FreeBusyStatus.NoData))
            .OrderBy(e => e.Start)
            .ToList(), isOver);

    public bool IsOver { get; }

    public bool IsFree => _conflicts.Count == 0;

    /// <summary>"Bu toplantının zamanı geçti", "Bu saatte takviminiz boş", or the start of "Çakışıyor: …".</summary>
    public string StatusText => IsOver ? Strings.Invite_Over : IsFree ? Strings.Invite_Free : Strings.Invite_Conflict;

    /// <summary>The first conflicting event's subject (shown in bold), empty when free.</summary>
    public string ConflictSubject => IsFree ? "" : string.IsNullOrWhiteSpace(_conflicts[0].Subject) ? Strings.Common_NoSubject : _conflicts[0].Subject;

    /// <summary>Its time, and how many more conflict: " 14:00 – 15:30", " 14:00 – 15:30 ve 1 etkinlik daha".</summary>
    public string ConflictDetail
    {
        get
        {
            if (IsFree) return "";
            var first = _conflicts[0];
            var culture = CultureInfo.CurrentCulture;
            var time = first.IsAllDay
                ? Strings.Calendar_AllDay
                : $"{first.Start.ToLocalTime().ToString("t", culture)} – {first.End.ToLocalTime().ToString("t", culture)}";
            return _conflicts.Count == 1 ? $" {time}" : $" {time} {Loc.Format(Strings.Invite_ConflictMore, _conflicts.Count - 1)}";
        }
    }

    /// <summary>The App.xaml style of the dot before the status: green when free, amber on a conflict, gray when over.</summary>
    public string StatusDotStyle => IsOver ? "AttendanceNoResponseDotStyle" : IsFree ? "AttendanceAcceptedDotStyle" : "AttendanceTentativeDotStyle";

    public override string ToString() => IsFree ? StatusText : $"{StatusText} {ConflictSubject}{ConflictDetail}";
}
