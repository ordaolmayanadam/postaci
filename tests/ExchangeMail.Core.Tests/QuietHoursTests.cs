using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Quiet hours: when new mail shows no notification, and which mail still does.</summary>
public class QuietHoursTests
{
    private static UserPreferences Prefs(bool enabled = true, string start = "18:00", string end = "09:00",
        bool weekends = false, bool meetings = false) =>
        new() { QuietHoursEnabled = enabled, QuietStart = start, QuietEnd = end, QuietWeekends = weekends, QuietInMeetings = meetings };

    // A Wednesday.
    private static DateTime At(int hour, int minute = 0, int day = 2) => new(2026, 12, day, hour, minute, 0);

    [Theory]
    [InlineData(17, 59, false)]
    [InlineData(18, 0, true)]
    [InlineData(23, 30, true)]
    [InlineData(3, 0, true)]
    [InlineData(8, 59, true)]
    [InlineData(9, 0, false)]
    [InlineData(12, 0, false)]
    public void A_range_over_midnight(int hour, int minute, bool quiet) =>
        Assert.Equal(quiet, QuietHours.IsQuiet(Prefs(), At(hour, minute), busy: null));

    [Theory]
    [InlineData(12, 59, false)]
    [InlineData(13, 0, true)]
    [InlineData(13, 59, true)]
    [InlineData(14, 0, false)]
    public void A_range_within_a_day(int hour, int minute, bool quiet) =>
        Assert.Equal(quiet, QuietHours.IsQuiet(Prefs(start: "13:00", end: "14:00"), At(hour, minute), busy: null));

    [Fact]
    public void Off_means_never_quiet_by_the_clock() => Assert.False(QuietHours.IsQuiet(Prefs(enabled: false), At(23), busy: null));

    [Fact]
    public void The_same_start_and_end_is_no_range() => Assert.False(QuietHours.IsQuiet(Prefs(start: "09:00", end: "09:00"), At(9), busy: null));

    [Fact]
    public void Weekends()
    {
        var saturdayNoon = At(12, day: 5);
        Assert.False(QuietHours.IsQuiet(Prefs(), saturdayNoon, busy: null));
        Assert.True(QuietHours.IsQuiet(Prefs(weekends: true), saturdayNoon, busy: null));
        Assert.True(QuietHours.IsQuiet(Prefs(enabled: false, weekends: true), At(12, day: 6), busy: null));
    }

    [Fact]
    public void Meetings()
    {
        Assert.True(QuietHours.IsQuiet(Prefs(enabled: false, meetings: true), At(11), busy: true));
        Assert.False(QuietHours.IsQuiet(Prefs(enabled: false, meetings: true), At(11), busy: false));
        // Unknown (the calendar could not be asked): not quiet, so nothing is missed.
        Assert.False(QuietHours.IsQuiet(Prefs(enabled: false, meetings: true), At(11), busy: null));
        Assert.False(QuietHours.IsQuiet(Prefs(enabled: false, meetings: false), At(11), busy: true));
    }

    [Fact]
    public void Broken_times_mean_no_range() => Assert.False(QuietHours.IsQuiet(Prefs(start: "akşam", end: "25:00"), At(23), busy: null));

    [Fact]
    public void The_calendar_is_asked_only_when_it_matters()
    {
        Assert.True(QuietHours.NeedsCalendar(Prefs(enabled: false, meetings: true), At(11)));
        Assert.False(QuietHours.NeedsCalendar(Prefs(meetings: true), At(23)));   // quiet by the clock already
        Assert.False(QuietHours.NeedsCalendar(Prefs(meetings: false), At(11)));
    }

    private static MailSummary Mail(Importance importance) =>
        new(new EwsItemId("1", null), "s", null, "", DateTimeOffset.Now, false, false, importance, "", "IPM.Note");

    [Fact]
    public void While_quiet_only_high_importance_mail_is_shown_when_allowed()
    {
        MailSummary[] items = [Mail(Importance.Normal), Mail(Importance.High)];
        Assert.Equal(2, QuietHours.ToNotify(items, quiet: false, highImportance: true).Count);
        Assert.Equal([items[1]], QuietHours.ToNotify(items, quiet: true, highImportance: true));
        Assert.Empty(QuietHours.ToNotify(items, quiet: true, highImportance: false));
    }

    [Fact]
    public void Defaults() =>
        Assert.Equal((false, "18:00", "09:00", false, false, true),
            (new UserPreferences().QuietHoursEnabled, new UserPreferences().QuietStart, new UserPreferences().QuietEnd,
             new UserPreferences().QuietWeekends, new UserPreferences().QuietInMeetings, new UserPreferences().NotifyHighImportance));
}

public class QuietHoursBusyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 11, 0, 0, TimeSpan.FromHours(3));

    private static CalendarEvent Event(int startHour, int endHour, FreeBusyStatus status, bool cancelled = false) =>
        new(new EwsItemId("e", null), "s", new DateTimeOffset(Now.Date.AddHours(startHour), Now.Offset), new DateTimeOffset(Now.Date.AddHours(endHour), Now.Offset), false, "", null,
            ResponseType.Accept, true, cancelled, false, status);

    [Fact]
    public void Busy_or_away_now_counts()
    {
        Assert.True(QuietHours.IsBusy([Event(10, 12, FreeBusyStatus.Busy)], Now));
        Assert.True(QuietHours.IsBusy([Event(0, 24, FreeBusyStatus.OOF)], Now));
        Assert.False(QuietHours.IsBusy([Event(10, 12, FreeBusyStatus.Tentative)], Now));
        Assert.False(QuietHours.IsBusy([Event(10, 12, FreeBusyStatus.Free)], Now));
        Assert.False(QuietHours.IsBusy([Event(10, 12, FreeBusyStatus.Busy, cancelled: true)], Now));
        Assert.False(QuietHours.IsBusy([Event(9, 11, FreeBusyStatus.Busy)], Now)); // just ended
        Assert.False(QuietHours.IsBusy([], Now));
    }
}
