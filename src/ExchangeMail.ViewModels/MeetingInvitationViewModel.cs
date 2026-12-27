using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Localization;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>An attendee's answer to a meeting you organize: who answered, and what.</summary>
public sealed record MeetingReply(string Responder, ResponseType Response)
{
    /// <summary>The answer a meeting response carries in its class ("IPM.Schedule.Meeting.Resp.Pos"…); null for other messages.</summary>
    public static ResponseType? ResponseOf(string? itemClass)
    {
        const string prefix = "IPM.Schedule.Meeting.Resp.";
        if (itemClass?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) != true) return null;
        var kind = itemClass[prefix.Length..];
        return kind.StartsWith("Pos", StringComparison.OrdinalIgnoreCase) ? ResponseType.Accept
            : kind.StartsWith("Tent", StringComparison.OrdinalIgnoreCase) ? ResponseType.Tentative
            : kind.StartsWith("Neg", StringComparison.OrdinalIgnoreCase) ? ResponseType.Decline
            : null;
    }
}

/// <summary>
/// The meeting a meeting message in the reading pane is for, as its band shows it. For an invitation: when and where,
/// whether the time is free in the calendar, and the answer already given (accepted or tentative, in Outlook on the
/// phone, say). For a cancellation: that it is cancelled, and whether it is still in the calendar. For an attendee's
/// answer: who answered what, and when the meeting is.
/// </summary>
public sealed partial class MeetingInvitationViewModel : ObservableObject
{
    private readonly MeetingInvitation _meeting;
    private readonly CalendarEvent? _calendarItem;
    private readonly MeetingReply? _reply;

    /// <param name="calendar">The calendar's events in the meeting's time.</param>
    /// <param name="isCancellation">The message cancels the meeting: nothing to answer, its calendar item to remove.</param>
    /// <param name="reply">The message is an attendee's answer to the meeting: nothing to do but look.</param>
    /// <param name="now">The time it is read at; now when null.</param>
    public MeetingInvitationViewModel(MeetingInvitation meeting, IReadOnlyList<CalendarEvent> calendar, bool isCancellation = false,
        MeetingReply? reply = null, DateTimeOffset? now = null)
    {
        _meeting = meeting;
        _reply = reply;
        _calendarItem = CalendarItemOf(meeting, calendar);
        IsOver = !meeting.IsSeries && meeting.End <= (now ?? DateTimeOffset.Now);
        Status = TimeStatus.Of(calendar, meeting.Start, meeting.End, _calendarItem, IsOver);
        IsCancellation = isCancellation;
        _isRemovedFromCalendar = isCancellation && _calendarItem is null;
    }

    /// <summary>A cancellation's band: "Toplantı iptal edildi", the time struck through, the page faded.</summary>
    public bool IsCancellation { get; }

    /// <summary>An answer's band: "Burak Şahin kabul etti", then when and where.</summary>
    public bool IsReply => _reply is not null;

    /// <summary>An invitation's band: the time free or not, and the answers.</summary>
    public bool IsInvitation => !IsCancellation && !IsReply;

    public string ReplyText => _reply switch
    {
        null => "",
        { Response: ResponseType.Accept } r => Loc.Format(Strings.Meeting_ReplyAccepted, r.Responder),
        { Response: ResponseType.Tentative } r => Loc.Format(Strings.Meeting_ReplyTentative, r.Responder),
        var r => Loc.Format(Strings.Meeting_ReplyDeclined, r.Responder),
    };

    /// <summary>The answer's mark: a check on green, a question mark on amber, a cross on red.</summary>
    public string ReplyDotStyle => _reply?.Response switch
    {
        ResponseType.Accept => "AttendanceAcceptedDotStyle",
        ResponseType.Tentative => "AttendanceTentativeDotStyle",
        _ => "AttendanceDeclinedDotStyle",
    };

    public string ReplyGlyph => _reply?.Response switch
    {
        ResponseType.Accept => "",
        ResponseType.Tentative => "",
        _ => "",
    };

    /// <summary>The cancelled meeting is off the calendar: removed here, or elsewhere (Outlook, the phone) before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveFromCalendar), nameof(AccessibleName))]
    private bool _isRemovedFromCalendar;

    /// <summary>The cancelled meeting is still in the calendar: "Takvimden kaldır" shows.</summary>
    public bool CanRemoveFromCalendar => IsCancellation && !IsRemovedFromCalendar;

    public void MarkRemovedFromCalendar() => IsRemovedFromCalendar = true;

    /// <summary>
    /// The meeting has ended: whether the time was free no longer matters, and accepting is not the suggested answer.
    /// Never for a series, whose first meeting's times are all an invitation gives.
    /// </summary>
    public bool IsOver { get; }

    /// <summary>Whether the time is free matters only for a meeting you are invited to.</summary>
    public bool ShowStatus => IsInvitation;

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

    /// <summary>"Toplantı Odası 2 · Düzenleyen: James Turner": what of the two is known (an answer's organizer is you).</summary>
    public string PlaceText => string.Join(" · ", new[]
    {
        string.IsNullOrWhiteSpace(_meeting.Location) ? null : _meeting.Location.Trim(),
        _meeting.Organizer is { } o && !IsReply ? Loc.Format(Strings.Calendar_OrganizerFormat, o.Display) : null,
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
    public bool IsAnswered => IsInvitation && Response is ResponseType.Accept or ResponseType.Tentative && !IsChangingResponse;
    public bool ShowButtons => IsInvitation && !IsAnswered;

    public string AnsweredText => Response == ResponseType.Tentative ? Strings.Invite_AnsweredTentative : Strings.Invite_Accepted;

    [RelayCommand]
    private void ChangeResponse() => IsChangingResponse = true;

    /// <summary>What the calendar should open on: the meeting's calendar item (or its day when there is none).</summary>
    public string CalendarItemId => _calendarItem?.ItemId.Id ?? "";
    public DateTimeOffset CalendarStart => _calendarItem?.Start ?? _meeting.Start;

    public string AccessibleName =>
        IsCancellation ? AccessibleText.Join(Strings.Mail_MeetingCancelled, WhenText, PlaceText, IsRemovedFromCalendar ? Strings.Meeting_RemovedFromCalendar : null)
        : IsReply ? AccessibleText.Join(ReplyText, WhenText, PlaceText)
        : AccessibleText.Join(WhenText, PlaceText, Status.ToString(), IsAnswered ? AnsweredText : null);
    public override string ToString() => AccessibleName;
}
