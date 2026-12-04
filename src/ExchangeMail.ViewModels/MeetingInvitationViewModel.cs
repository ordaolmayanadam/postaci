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

    /// <param name="calendar">The calendar's events in the meeting's time.</param>
    /// <param name="isCancellation">The message cancels the meeting: nothing to answer, its calendar item to remove.</param>
    public MeetingInvitationViewModel(MeetingInvitation meeting, IReadOnlyList<CalendarEvent> calendar, bool isCancellation = false)
    {
        _meeting = meeting;
        _calendarItem = CalendarItemOf(meeting, calendar);
        Status = TimeStatus.Of(calendar, meeting.Start, meeting.End, _calendarItem);
        IsCancellation = isCancellation;
        _isRemovedFromCalendar = isCancellation && _calendarItem is null;
    }

    /// <summary>A cancellation's band: "Toplantı iptal edildi", the time struck through, the page faded.</summary>
    public bool IsCancellation { get; }

    /// <summary>The cancelled meeting is off the calendar: removed here, or elsewhere (Outlook, the phone) before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveFromCalendar), nameof(AccessibleName))]
    private bool _isRemovedFromCalendar;

    /// <summary>The cancelled meeting is still in the calendar: "Takvimden kaldır" shows.</summary>
    public bool CanRemoveFromCalendar => IsCancellation && !IsRemovedFromCalendar;

    public void MarkRemovedFromCalendar() => IsRemovedFromCalendar = true;

    /// <summary>Whether the time is free matters only for a meeting that takes place.</summary>
    public bool ShowStatus => !IsCancellation;

    /// <summary>A cancelled meeting's calendar page is faded: its day in gray.</summary>
    public double DayOpacity => IsCancellation ? 0.55 : 1;

    /// <summary>
    /// The calendar item Exchange made for the meeting: by id, or (a recurring meeting's calendar shows an occurrence,
    /// whose id differs) the meeting with the same times and organizer.
    /// </summary>
    private static CalendarEvent? CalendarItemOf(MeetingInvitation meeting, IReadOnlyList<CalendarEvent> calendar) =>
        calendar.FirstOrDefault(e => meeting.CalendarItemId is { } id && e.ItemId.Id == id.Id)
        ?? calendar.FirstOrDefault(e => e.IsMeeting && e.Start == meeting.Start && e.End == meeting.End
            && string.Equals(e.Organizer?.Address, meeting.Organizer?.Address, StringComparison.OrdinalIgnoreCase));

    /// <summary>The small calendar page: the month, short ("ARA"), and the day.</summary>
    public string MonthText => MeetingText.Month(_meeting.Start);
    public string DayText => MeetingText.Day(_meeting.Start);

    /// <summary>"Perşembe 3 Aralık · 14:00 – 15:00"; "… · Tüm gün" for an all-day meeting.</summary>
    public string WhenText => MeetingText.When(_meeting.Start, _meeting.End, _meeting.IsAllDay);

    /// <summary>How long it is ("(1 sa 30 dk)"), beside the time; none for a one-day all-day meeting.</summary>
    public string DurationText => MeetingText.Duration(_meeting.Start, _meeting.End, _meeting.IsAllDay);

    /// <summary>"Toplantı Odası 2 · Düzenleyen: James Turner": what of the two is known.</summary>
    public string PlaceText => string.Join(" · ", new[]
    {
        string.IsNullOrWhiteSpace(_meeting.Location) ? null : _meeting.Location.Trim(),
        _meeting.Organizer is { } o ? Loc.Format(Strings.Calendar_OrganizerFormat, o.Display) : null,
    }.OfType<string>());

    public bool HasPlace => PlaceText.Length > 0;

    /// <summary>Whether the time is free in the calendar (the meeting's own calendar item aside).</summary>
    public TimeStatus Status { get; }

    /// <summary>The answer already given; a declined meeting leaves the calendar, so it is never known here.</summary>
    public ResponseType Response => _calendarItem?.MyResponse ?? ResponseType.Unknown;

    /// <summary>"Yanıtı değiştir" was chosen: the buttons are back.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnswered), nameof(ShowButtons))]
    private bool _isChangingResponse;

    /// <summary>Answered already: the answer shows instead of the buttons.</summary>
    public bool IsAnswered => !IsCancellation && Response is ResponseType.Accept or ResponseType.Tentative && !IsChangingResponse;
    public bool ShowButtons => !IsCancellation && !IsAnswered;

    public string AnsweredText => Response == ResponseType.Tentative ? Strings.Invite_AnsweredTentative : Strings.Invite_Accepted;

    [RelayCommand]
    private void ChangeResponse() => IsChangingResponse = true;

    /// <summary>What the calendar should open on: the meeting's calendar item (or its day when there is none).</summary>
    public string CalendarItemId => _calendarItem?.ItemId.Id ?? "";
    public DateTimeOffset CalendarStart => _calendarItem?.Start ?? _meeting.Start;

    public string AccessibleName => IsCancellation
        ? AccessibleText.Join(Strings.Mail_MeetingCancelled, WhenText, PlaceText, IsRemovedFromCalendar ? Strings.Meeting_RemovedFromCalendar : null)
        : AccessibleText.Join(WhenText, PlaceText, Status.ToString(), IsAnswered ? AnsweredText : null);
    public override string ToString() => AccessibleName;
}
