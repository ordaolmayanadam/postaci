using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Localization;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// The meeting a meeting invitation in the reading pane is for, as its band shows it: when and where, whether the time
/// is free in the calendar, and the answer already given (accepted or tentative, in Outlook on the phone, say).
/// </summary>
public sealed partial class MeetingInvitationViewModel : ObservableObject
{
    private readonly MeetingInvitation _meeting;
    private readonly CalendarEvent? _calendarItem;
    private readonly IReadOnlyList<CalendarEvent> _conflicts;

    /// <param name="calendar">The calendar's events in the meeting's time.</param>
    public MeetingInvitationViewModel(MeetingInvitation meeting, IReadOnlyList<CalendarEvent> calendar)
    {
        _meeting = meeting;
        _calendarItem = CalendarItemOf(meeting, calendar);
        _conflicts = calendar
            .Where(e => e != _calendarItem && Overlaps(e, meeting) && !e.IsCancelled && e.MyResponse != ResponseType.Decline
                        && e.FreeBusy is not (FreeBusyStatus.Free or FreeBusyStatus.WorkingElsewhere or FreeBusyStatus.NoData))
            .OrderBy(e => e.Start)
            .ToList();
    }

    /// <summary>
    /// The calendar item Exchange made for the meeting: by id, or (a recurring meeting's calendar shows an occurrence,
    /// whose id differs) the meeting with the same times and organizer.
    /// </summary>
    private static CalendarEvent? CalendarItemOf(MeetingInvitation meeting, IReadOnlyList<CalendarEvent> calendar) =>
        calendar.FirstOrDefault(e => meeting.CalendarItemId is { } id && e.ItemId.Id == id.Id)
        ?? calendar.FirstOrDefault(e => e.IsMeeting && e.Start == meeting.Start && e.End == meeting.End
            && string.Equals(e.Organizer?.Address, meeting.Organizer?.Address, StringComparison.OrdinalIgnoreCase));

    private static bool Overlaps(CalendarEvent e, MeetingInvitation meeting) => e.Start < meeting.End && e.End > meeting.Start;

    private DateTimeOffset Start => _meeting.Start.ToLocalTime();
    private DateTimeOffset End => _meeting.End.ToLocalTime();

    /// <summary>The small calendar page: the month, short ("ARA"), and the day.</summary>
    public string MonthText => Start.ToString("MMM", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);
    public string DayText => Start.Day.ToString(CultureInfo.CurrentCulture);

    /// <summary>"Perşembe 3 Aralık · 14:00 – 15:00"; "… · Tüm gün" for an all-day meeting.</summary>
    public string WhenText
    {
        get
        {
            var culture = CultureInfo.CurrentCulture;
            var day = $"{Start.ToString("dddd", culture)} {MailFormat.DayMonth(Start.Date)}";
            if (_meeting.IsAllDay)
            {
                var lastDay = End.Date.AddDays(-1);
                return lastDay <= Start.Date
                    ? $"{day} · {Strings.Calendar_AllDay}"
                    : $"{day} – {MailFormat.DayMonth(lastDay)} · {Strings.Calendar_AllDay}";
            }
            return Start.Date == End.Date
                ? $"{day} · {Start.ToString("t", culture)} – {End.ToString("t", culture)}"
                : $"{day} {Start.ToString("t", culture)} – {End.ToString("f", culture)}";
        }
    }

    /// <summary>How long it is ("1 sa 30 dk"), beside the time; none for a one-day all-day meeting.</summary>
    public string DurationText
    {
        get
        {
            if (_meeting.IsAllDay && End.Date.AddDays(-1) <= Start.Date) return "";
            var length = _meeting.IsAllDay
                ? CalendarFormat.Duration(Start.Date, End.Date.AddDays(-1), allDay: true)
                : CalendarFormat.Duration(Start.DateTime, End.DateTime, allDay: false);
            return length.Length == 0 ? "" : $"({length})";
        }
    }

    /// <summary>"Toplantı Odası 2 · Düzenleyen: James Turner": what of the two is known.</summary>
    public string PlaceText => string.Join(" · ", new[]
    {
        string.IsNullOrWhiteSpace(_meeting.Location) ? null : _meeting.Location.Trim(),
        _meeting.Organizer is { } o ? Loc.Format(Strings.Calendar_OrganizerFormat, o.Display) : null,
    }.OfType<string>());

    public bool HasPlace => PlaceText.Length > 0;

    /// <summary>Nothing else in the calendar at that time (free or working elsewhere does not count).</summary>
    public bool IsFree => _conflicts.Count == 0;

    /// <summary>"Bu saatte takviminiz boş", or the start of "Çakışıyor: Bütçe toplantısı 14:00 – 15:30".</summary>
    public string StatusText => IsFree ? Strings.Invite_Free : Strings.Invite_Conflict;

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

    /// <summary>The App.xaml style of the dot before the status: green when free, amber on a conflict.</summary>
    public string StatusDotStyle => IsFree ? "AttendanceAcceptedDotStyle" : "AttendanceTentativeDotStyle";

    /// <summary>The answer already given; a declined meeting leaves the calendar, so it is never known here.</summary>
    public ResponseType Response => _calendarItem?.MyResponse ?? ResponseType.Unknown;

    /// <summary>"Yanıtı değiştir" was chosen: the buttons are back.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnswered), nameof(ShowButtons))]
    private bool _isChangingResponse;

    /// <summary>Answered already: the answer shows instead of the buttons.</summary>
    public bool IsAnswered => Response is ResponseType.Accept or ResponseType.Tentative && !IsChangingResponse;
    public bool ShowButtons => !IsAnswered;

    public string AnsweredText => Response == ResponseType.Tentative ? Strings.Invite_AnsweredTentative : Strings.Invite_Accepted;

    [RelayCommand]
    private void ChangeResponse() => IsChangingResponse = true;

    /// <summary>What the calendar should open on: the meeting's calendar item (or its day when there is none).</summary>
    public string CalendarItemId => _calendarItem?.ItemId.Id ?? "";
    public DateTimeOffset CalendarStart => _calendarItem?.Start ?? _meeting.Start;

    public string AccessibleName => AccessibleText.Join(WhenText, PlaceText, StatusText + (IsFree ? "" : " " + ConflictSubject + ConflictDetail),
        IsAnswered ? AnsweredText : null);
    public override string ToString() => AccessibleName;
}
