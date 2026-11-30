using System.Globalization;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// Quiet hours: when new mail shows no notification (mail still arrives; reminders are not affected). Quiet by the
/// clock (a daily range, which may cross midnight), on weekends, or while the calendar shows the user busy.
/// </summary>
public static class QuietHours
{
    /// <summary>Whether a notification would disturb now. <paramref name="busy"/> null: the calendar was not asked or could not be.</summary>
    public static bool IsQuiet(UserPreferences p, DateTime now, bool? busy) =>
        QuietByClock(p, now) || (p.QuietInMeetings && busy == true);

    /// <summary>Whether the calendar has to be asked to decide (only for meetings, and only when the clock does not decide).</summary>
    public static bool NeedsCalendar(UserPreferences p, DateTime now) => p.QuietInMeetings && !QuietByClock(p, now);

    /// <summary>The mail to notify about: all of it, or while quiet only high importance mail if that is allowed.</summary>
    public static IReadOnlyList<MailSummary> ToNotify(IReadOnlyList<MailSummary> items, bool quiet, bool highImportance) =>
        !quiet ? items
        : highImportance ? items.Where(i => i.Importance == Importance.High).ToList()
        : [];

    /// <summary>Whether an event marks the user busy or away at <paramref name="now"/> (tentative and free do not).</summary>
    public static bool IsBusy(IEnumerable<CalendarEvent> events, DateTimeOffset now) =>
        events.Any(e => !e.IsCancelled && e.FreeBusy is FreeBusyStatus.Busy or FreeBusyStatus.OOF && e.Start <= now && e.End > now);

    private static bool QuietByClock(UserPreferences p, DateTime now)
    {
        if (p.QuietWeekends && now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return true;
        if (!p.QuietHoursEnabled || Parse(p.QuietStart) is not { } start || Parse(p.QuietEnd) is not { } end || start == end) return false;
        var time = TimeOnly.FromDateTime(now);
        return start < end ? time >= start && time < end : time >= start || time < end;
    }

    private static TimeOnly? Parse(string text) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
}
