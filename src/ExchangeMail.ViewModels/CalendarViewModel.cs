using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

public enum CalendarRange { Day, Week, Month }

/// <summary>What a change to an occurrence of a recurring event applies to.</summary>
public enum RecurrenceScope { Occurrence, Series }

public sealed partial class CalendarViewModel : ObservableObject
{
    private readonly MailSession _session;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _detailCts;
    private bool _initialized;

    public CalendarViewModel(MailSession session)
    {
        _session = session;
        Events.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public ObservableCollection<CalendarEntryViewModel> Events { get; } = [];

    /// <summary>
    /// <see cref="Events"/> by day, for the list (month) view: each day's name is a group header, outside the
    /// selectable rows.
    /// </summary>
    public ObservableCollection<CalendarDay> Days { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeText))]
    private DateTime _anchorDate = DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeText), nameof(RangeIndex), nameof(IsGridMode), nameof(IsListMode), nameof(DayCount))]
    private CalendarRange _range = CalendarRange.Week;

    /// <summary>Day and week are shown as an hour grid, month as an agenda list.</summary>
    public bool IsGridMode => Range != CalendarRange.Month;
    public bool IsListMode => !IsGridMode;
    public int DayCount => Range == CalendarRange.Day ? 1 : 7;

    /// <summary>Raised after the visible range was (re)loaded; the hour grid redraws itself.</summary>
    public event EventHandler? EventsReloaded;

    /// <summary>Raised by the Edit command; the view shows the editor and calls <see cref="UpdateAsync"/>.</summary>
    public event EventHandler<CalendarDetailViewModel>? EditRequested;

    /// <summary>ComboBox-friendly view of <see cref="Range"/>.</summary>
    public int RangeIndex
    {
        get => (int)Range;
        set => Range = (CalendarRange)Math.Clamp(value, 0, 2);
    }

    [ObservableProperty]
    private CalendarEntryViewModel? _selectedEvent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(RespondCommand), nameof(EditCommand))]
    private CalendarDetailViewModel? _detail;

    public bool HasDetail => Detail is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoading;

    [ObservableProperty] private bool _isLoadingDetail;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string _statusText = "";

    public bool IsEmpty => Events.Count == 0 && !IsLoading;

    public string RangeText
    {
        get
        {
            var (start, end) = GetRange();
            var culture = CultureInfo.CurrentCulture;
            return Range switch
            {
                CalendarRange.Day => start.ToString("D", culture),
                CalendarRange.Month => start.ToString("Y", culture),
                _ => MailFormat.DayRange(start, end.AddDays(-1)),
            };
        }
    }

    /// <summary>Asks the user to confirm (title, question, the action's button); supplied by the view.</summary>
    public Func<string, string, string, Task<bool>>? ConfirmAsync { get; set; }

    /// <summary>Asks whether a change applies to one occurrence or the whole series (null: cancelled); supplied by the view.</summary>
    public Func<string, string, Task<RecurrenceScope?>>? AskScopeAsync { get; set; }

    public string AccountEmail => _session.Account.Email;
    public EwsClient Client => _session.Client;

    /// <summary>People for the attendee being typed in the event dialog (see <see cref="RecipientTokens.SuggestAsync"/>).</summary>
    public Task<IReadOnlyList<MailboxAddress>> SuggestAttendeesAsync(string fieldText, CancellationToken ct) =>
        RecipientTokens.SuggestAsync(_session.Client, fieldText, ct);

    /// <summary>The directory's name for an attendee typed as an address (see <see cref="RecipientTokens.FindNameAsync"/>).</summary>
    public Task<string?> FindNameAsync(string address, CancellationToken ct) => RecipientTokens.FindNameAsync(_session.Client, address, ct);

    public Task InitializeAsync()
    {
        if (_initialized) return Task.CompletedTask;
        _initialized = true;
        return LoadAsync();
    }

    partial void OnAnchorDateChanged(DateTime value) => _ = LoadAsync();
    partial void OnRangeChanged(CalendarRange value) => _ = LoadAsync();
    partial void OnSelectedEventChanged(CalendarEntryViewModel? value)
    {
        if (!_keepDetail) _ = LoadDetailAsync(value);
    }

    public (DateTime Start, DateTime End) GetRange()
    {
        var day = AnchorDate.Date;
        switch (Range)
        {
            case CalendarRange.Day:
                return (day, day.AddDays(1));
            case CalendarRange.Month:
                var first = new DateTime(day.Year, day.Month, 1);
                return (first, first.AddMonths(1));
            default:
                var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
                var start = day.AddDays(-(((int)day.DayOfWeek - (int)firstDay + 7) % 7));
                return (start, start.AddDays(7));
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private void Today() => AnchorDate = DateTime.Today;

    [RelayCommand]
    private void Previous() => AnchorDate = Range switch
    {
        CalendarRange.Day => AnchorDate.AddDays(-1),
        CalendarRange.Month => AnchorDate.AddMonths(-1),
        _ => AnchorDate.AddDays(-7),
    };

    [RelayCommand]
    private void Next() => AnchorDate = Range switch
    {
        CalendarRange.Day => AnchorDate.AddDays(1),
        CalendarRange.Month => AnchorDate.AddMonths(1),
        _ => AnchorDate.AddDays(7),
    };

    public async Task LoadAsync()
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var (start, end) = GetRange();
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var events = await _session.Client.FindAppointmentsAsync(new DateTimeOffset(start), new DateTimeOffset(end), cts.Token);
            if (cts.IsCancellationRequested) return;
            Show(events, start);
        }
        catch (OperationCanceledException)
        {
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Calendar_LoadFailed, ex.Message);
        }
        finally
        {
            if (_loadCts == cts) IsLoading = false;
        }
    }

    /// <summary>
    /// Shows the events of the range starting at <paramref name="start"/>, keeping the selected event selected. Its
    /// details are read again only if the event changed.
    /// </summary>
    private void Show(IReadOnlyList<CalendarEvent> events, DateTime start)
    {
        var selected = SelectedEvent?.Event;
        Events.Clear();
        foreach (var e in events)
        {
            // Events that started before the visible range are listed under its first day.
            var day = e.Start.ToLocalTime().Date < start ? start : e.Start.ToLocalTime().Date;
            Events.Add(new CalendarEntryViewModel(e, day));
        }
        Days.Clear();
        foreach (var day in Events.GroupBy(e => e.Day)) Days.Add(new CalendarDay(day.First().DayHeader, day));

        var again = Events.FirstOrDefault(e => e.Event.ItemId.Id == selected?.ItemId.Id);
        // Unchanged (same change key) and still shown: its details hold. The list view drops its selection while its
        // items are replaced, which clears the details, so they are read again then.
        _keepDetail = again is not null && again.Event == selected && Detail?.Event.ItemId.Id == again.Event.ItemId.Id;
        try
        {
            SelectedEvent = again;
        }
        finally
        {
            _keepDetail = false;
        }
        StatusText = events.Count == 0 ? "" : Loc.Count(events.Count, Strings.Calendar_EventCount_One, Strings.Calendar_EventCount);
        EventsReloaded?.Invoke(this, EventArgs.Empty);
    }

    private bool _keepDetail;
    private bool _backgroundRunning;
    private bool _backgroundAgain;
    private string? _calendarFolderId;

    /// <summary>
    /// Whether the view is in the middle of something a redraw would break (dragging an event); supplied by the view.
    /// Changes found meanwhile are shown at the next check.
    /// </summary>
    public Func<bool>? IsBusy { get; set; }

    /// <summary>
    /// Checks the shown range for changes made elsewhere (Outlook, a phone, an invitation that arrived) and shows
    /// them; nothing is redrawn when nothing changed. Called by the regular poll and when Exchange reports a calendar
    /// change. Does nothing before the calendar was first opened; failures wait for the next check.
    /// </summary>
    public async Task BackgroundRefreshAsync()
    {
        if (!_initialized) return;
        if (_backgroundRunning)
        {
            _backgroundAgain = true; // reported while a check is under way, which may have missed it
            return;
        }
        _backgroundRunning = true;
        try
        {
            if (IsLoading || IsBusy?.Invoke() == true) return;
            var range = GetRange();
            var loadCts = _loadCts;
            IReadOnlyList<CalendarEvent> events;
            try
            {
                events = await _session.Client.FindAppointmentsAsync(new DateTimeOffset(range.Start), new DateTimeOffset(range.End));
            }
            catch (Exception ex) when (ex is EwsException or HttpRequestException or TaskCanceledException)
            {
                Diagnostics.Log("Calendar background refresh", ex);
                return;
            }
            // The user moved on (another week, a reload) or started dragging meanwhile: theirs wins.
            if (_loadCts != loadCts || IsLoading || GetRange() != range || IsBusy?.Invoke() == true) return;
            if (events.SequenceEqual(Events.Select(e => e.Event))) return;
            Show(events, range.Start);
        }
        finally
        {
            _backgroundRunning = false;
            if (_backgroundAgain)
            {
                _backgroundAgain = false;
                _ = BackgroundRefreshAsync();
            }
        }
    }

    /// <summary>
    /// Whether streamed changes concern the calendar folder. An empty batch (after a reconnect) always does; so does
    /// any batch while the folder's id can't be read.
    /// </summary>
    public async Task<bool> ConcernsCalendarAsync(IReadOnlyList<MailboxEvent> events)
    {
        if (!_initialized) return false;
        if (events.Count == 0) return true;
        try
        {
            _calendarFolderId ??= await _session.Client.GetFolderIdAsync("calendar");
        }
        catch (Exception ex) when (ex is EwsException or HttpRequestException or TaskCanceledException)
        {
            Diagnostics.Log("Calendar folder id", ex);
            return true;
        }
        var id = _calendarFolderId;
        return events.Any(e => e.ParentFolderId == id || e.OldParentFolderId == id || e.FolderId == id);
    }

    /// <summary>
    /// The days from <paramref name="from"/> up to <paramref name="to"/> that have events, for the marks in the small
    /// month (which shows more weeks than the range loaded here).
    /// </summary>
    public async Task<IReadOnlySet<DateTime>> FindBusyDaysAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        var events = await _session.Client.FindAppointmentsAsync(new DateTimeOffset(from), new DateTimeOffset(to), ct);
        return CalendarFormat.BusyDays(events, from, to);
    }

    private async Task LoadDetailAsync(CalendarEntryViewModel? entry)
    {
        _detailCts?.Cancel();
        if (entry is null)
        {
            Detail = null;
            return;
        }

        var cts = _detailCts = new CancellationTokenSource();
        IsLoadingDetail = true;
        try
        {
            var detail = await _session.Client.GetAppointmentAsync(entry.Event.ItemId, cts.Token);
            if (cts.IsCancellationRequested) return;
            var shown = DetailOf(detail);
            Detail = shown;
            IsLoadingDetail = false; // the pictures follow
            await shown.LoadPicturesAsync(_session.Client, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (EwsException ex)
        {
            if (!cts.IsCancellationRequested)
            {
                Detail = null;
                ErrorMessage = Loc.Format(Strings.Calendar_OpenFailed, ex.Message);
            }
        }
        finally
        {
            if (_detailCts == cts) IsLoadingDetail = false;
        }
    }

    private CalendarDetailViewModel DetailOf(CalendarEventDetail detail, bool isSeries = false) =>
        new(detail, _session.Preferences.AlwaysShowRemoteImages, isSeries,
            MeetingLink.Find(detail.JoinUrl, detail.Event.Location, detail.Body, MeetingLink.ParseHosts(_session.Preferences.MeetingHosts)),
            _session.Account.Email,
            // From the events already listed: the selected one is among them, and so is whatever overlaps it.
            isSeries ? null : TimeStatus.Of(Events.Select(e => e.Event), detail.Event.Start, detail.Event.End, detail.Event,
                isOver: detail.Event.End <= DateTimeOffset.Now));

    /// <summary>Shows a meeting (from a reminder's Prepare button): goes to its day and selects it.</summary>
    public async Task ShowEventAsync(string itemId, DateTimeOffset start)
    {
        var day = start.LocalDateTime.Date;
        if (AnchorDate.Date != day) AnchorDate = day; // starts loading that day
        else await LoadAsync();
        for (var i = 0; i < 100 && IsLoading; i++) await Task.Delay(50);
        SelectedEvent = Events.FirstOrDefault(e => e.Event.ItemId.Id == itemId)
                        ?? Events.FirstOrDefault(e => e.Event.Start == start)
                        ?? SelectedEvent;
    }

    /// <summary>Downloads a file of the meeting invitation.</summary>
    public Task<AttachmentContent> DownloadAttachmentAsync(AttachmentInfo attachment) => _session.Client.GetAttachmentAsync(attachment);

    /// <summary>Creates an appointment or meeting from the editor dialog and reloads the view.</summary>
    public async Task<bool> CreateAsync(NewAppointment appointment)
    {
        try
        {
            await _session.Client.CreateAppointmentAsync(appointment);
            AnchorDate = appointment.Start.LocalDateTime.Date;
            await LoadAsync();
            // After reloading, which shows the event count there.
            StatusText = appointment.RequiredAttendees.Count + appointment.OptionalAttendees.Count > 0
                ? Strings.Calendar_MeetingCreated
                : Strings.Calendar_EventCreated;
            return true;
        }
        catch (Exception ex) when (ex is EwsException or ArgumentException)
        {
            ErrorMessage = Loc.Format(Strings.Calendar_CreateFailed, ex.Message);
            return false;
        }
    }

    private bool CanEdit() => Detail?.CanEdit == true;

    /// <summary>Opens the editor; for an occurrence of a recurring event, on that occurrence or on the whole series.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task EditAsync()
    {
        if (Detail is not { } detail) return;
        if (detail.Event.IsRecurring && AskScopeAsync is not null)
        {
            var scope = await AskScopeAsync(Strings.Calendar_RecurringEditTitle, Strings.Calendar_RecurringEditQuestion);
            if (scope is null) return;
            if (scope == RecurrenceScope.Series)
            {
                if (await LoadSeriesAsync(detail) is not { } series) return;
                detail = series;
            }
        }
        EditRequested?.Invoke(this, detail);
    }

    private async Task<CalendarDetailViewModel?> LoadSeriesAsync(CalendarDetailViewModel occurrence)
    {
        try
        {
            var master = await _session.Client.GetRecurringMasterAsync(occurrence.Event.ItemId);
            return DetailOf(master, isSeries: true);
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Calendar_SeriesLoadFailed, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Saves the editor's changes (to the series when <paramref name="original"/> is one). Attendees of a meeting
    /// receive the update. Unchanged times are not written, so the changed occurrences of a series keep their times.
    /// </summary>
    public async Task<bool> UpdateAsync(CalendarDetailViewModel original, NewAppointment changes, bool bodyChanged, bool attendeesChanged)
    {
        var notify = original.Event.IsMeeting || changes.RequiredAttendees.Count > 0;
        var timesChanged = changes.Start != original.Event.Start || changes.End != original.Event.End || changes.IsAllDay != original.Event.IsAllDay;
        try
        {
            await _session.Client.UpdateAppointmentAsync(original.Event.ItemId, changes, bodyChanged, attendeesChanged, timesChanged, notify);
            await LoadAsync();
            if (SelectedEvent is { } selected) await LoadDetailAsync(selected);
            StatusText = notify ? Strings.Calendar_MeetingUpdated : Strings.Calendar_EventUpdated;
            return true;
        }
        catch (Exception ex) when (ex is EwsException or ArgumentException)
        {
            ErrorMessage = Loc.Format(Strings.Calendar_UpdateFailed, ex.Message);
            return false;
        }
    }

    /// <summary>Moves an event to a new start time, keeping its duration (drag and drop in the grid).</summary>
    public async Task MoveAsync(CalendarEntryViewModel entry, DateTime newLocalStart)
    {
        if (!entry.CanEdit) return;
        var e = entry.Event;
        var start = new DateTimeOffset(DateTime.SpecifyKind(newLocalStart, DateTimeKind.Local));
        if (start == e.Start) return;

        if (e.IsMeeting && ConfirmAsync is not null
            && !await ConfirmAsync(Strings.Calendar_MoveMeetingTitle,
                Loc.Format(Strings.Calendar_MoveMeetingQuestion, start.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)), Strings.Appointment_SendUpdate))
        {
            EventsReloaded?.Invoke(this, EventArgs.Empty); // put the dragged block back
            return;
        }

        var moved = false;
        try
        {
            await _session.Client.MoveAppointmentAsync(e.ItemId, start, start + (e.End - e.Start), notifyAttendees: e.IsMeeting);
            moved = true;
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Calendar_MoveFailed, ex.Message);
        }
        await LoadAsync();
        if (moved) StatusText = Strings.Calendar_EventMoved;
    }

    /// <summary>Gives an event a new end time, keeping its start (its lower edge dragged in the grid).</summary>
    public async Task ResizeAsync(CalendarEntryViewModel entry, DateTime newLocalEnd)
    {
        if (!entry.CanEdit) return;
        var e = entry.Event;
        var end = new DateTimeOffset(DateTime.SpecifyKind(newLocalEnd, DateTimeKind.Local));
        if (end == e.End || end <= e.Start) return;

        if (e.IsMeeting && ConfirmAsync is not null
            && !await ConfirmAsync(Strings.Calendar_ResizeMeetingTitle,
                Loc.Format(Strings.Calendar_ResizeMeetingQuestion, end.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)), Strings.Appointment_SendUpdate))
        {
            EventsReloaded?.Invoke(this, EventArgs.Empty); // put the resized block back
            return;
        }

        var resized = false;
        try
        {
            await _session.Client.MoveAppointmentAsync(e.ItemId, e.Start, end, notifyAttendees: e.IsMeeting);
            resized = true;
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Calendar_ResizeFailed, ex.Message);
        }
        await LoadAsync();
        if (resized) StatusText = Strings.Calendar_EventResized;
    }

    /// <summary>Free/busy of the given attendees and the current user on <paramref name="day"/>.</summary>
    public async Task<IReadOnlyList<AttendeeAvailability>> GetAvailabilityAsync(IReadOnlyList<string> attendees, DateTime day)
    {
        var addresses = new[] { _session.Account.Email }.Concat(attendees)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var start = new DateTimeOffset(DateTime.SpecifyKind(day.Date, DateTimeKind.Local));
        return await _session.Client.GetAvailabilityAsync(addresses, start, start.AddDays(1));
    }

    /// <summary>
    /// Names from the directory for the given addresses (attendees typed as plain addresses, and the user), for the
    /// availability rows; an address without a name there is left out (its row keeps the address).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> FindNamesAsync(IReadOnlyList<string> addresses, CancellationToken ct = default)
    {
        async Task<(string Address, string? Name)> Find(string address) => (address, await RecipientTokens.FindNameAsync(_session.Client, address, ct));
        var results = await Task.WhenAll(addresses.Distinct(StringComparer.OrdinalIgnoreCase).Select(Find));
        return results.Where(r => r.Name is not null).ToDictionary(r => r.Address, r => r.Name!, StringComparer.OrdinalIgnoreCase);
    }

    private bool CanDelete() => Detail?.CanDelete == true;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (Detail is not { } detail) return;
        var cancelMeeting = detail.IsOrganizer && detail.Event.IsMeeting && !detail.Event.IsCancelled;
        // An own event or a meeting you attend goes without a question, with Undo; cancelling a meeting tells the
        // attendees, and a recurring event is asked about (this occurrence or the series), so neither can be undone.
        var undoable = !cancelMeeting && !detail.Event.IsRecurring;
        var scope = RecurrenceScope.Occurrence;
        if (detail.Event.IsRecurring && AskScopeAsync is not null)
        {
            // The choice between this occurrence and the series is also the confirmation.
            var chosen = cancelMeeting
                ? await AskScopeAsync(Strings.Calendar_RecurringCancelTitle, Strings.Calendar_RecurringCancelQuestion)
                : await AskScopeAsync(Strings.Calendar_RecurringDeleteTitle, Strings.Calendar_RecurringDeleteQuestion);
            if (chosen is not { } s) return;
            scope = s;
        }
        else if (cancelMeeting && ConfirmAsync is not null
            && !await ConfirmAsync(Strings.Calendar_CancelMeetingTitle, Strings.Calendar_CancelMeetingQuestion, Strings.Calendar_CancelMeetingTitle))
        {
            return;
        }

        try
        {
            if (undoable)
            {
                // To Deleted Items as a move: the move gives the event the id Undo moves back.
                var moved = await _session.Client.MoveItemsToAsync([detail.Event.ItemId], "deleteditems");
                SelectedEvent = null;
                await LoadAsync();
                if (moved.FirstOrDefault() is { } deleted)
                    Undo.Offer(Loc.Format(Strings.Mail_UndoDeleted, detail.Event.Subject), () => RestoreAsync(deleted));
                return;
            }
            var id = scope == RecurrenceScope.Series
                ? (await _session.Client.GetRecurringMasterAsync(detail.Event.ItemId)).Event.ItemId
                : detail.Event.ItemId;
            await _session.Client.DeleteAppointmentAsync(id, sendCancellations: cancelMeeting);
            SelectedEvent = null;
            await LoadAsync();
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Common_DeleteFailed, ex.Message);
        }
    }

    /// <summary>"Undo" after a delete.</summary>
    public UndoOffer Undo { get; } = new();

    /// <summary>Moves a deleted event back to the calendar.</summary>
    private async Task RestoreAsync(EwsItemId deleted)
    {
        try
        {
            await _session.Client.MoveItemsToAsync([deleted], "calendar");
        }
        catch (EwsException ex)
        {
            ErrorMessage = ex.Message; // as the mail list's Undo
        }
        await LoadAsync();
    }

    private bool CanRespond(string? response) => Detail?.CanRespond == true;

    /// <param name="response">"Accept", "Tentative" or "Decline".</param>
    [RelayCommand(CanExecute = nameof(CanRespond))]
    private async Task RespondAsync(string? response)
    {
        if (Detail is not { } detail || !Enum.TryParse<MeetingResponse>(response, out var kind)) return;
        // The answer already given: nothing to send. Its button stays pressed (a click toggled it in the view).
        if (Answered(detail.Event.MyResponse) == kind)
        {
            OnPropertyChanged(nameof(Detail));
            return;
        }
        try
        {
            await _session.Client.RespondToMeetingAsync(detail.Event.ItemId, kind);
            await LoadAsync();
            StatusText = kind switch
            {
                MeetingResponse.Accept => Strings.Meeting_Accepted,
                MeetingResponse.Tentative => Strings.Meeting_TentativeSent,
                _ => Strings.Meeting_Declined,
            };
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Meeting_ResponseFailed, ex.Message);
            OnPropertyChanged(nameof(Detail)); // the buttons show the answer that still holds
        }
    }

    private static MeetingResponse? Answered(ResponseType response) => response switch
    {
        ResponseType.Accept => MeetingResponse.Accept,
        ResponseType.Tentative => MeetingResponse.Tentative,
        ResponseType.Decline => MeetingResponse.Decline,
        _ => null,
    };
}

/// <summary>A day of the list view: its name and its events.</summary>
public sealed class CalendarDay(string header, IEnumerable<CalendarEntryViewModel> events) : List<CalendarEntryViewModel>(events)
{
    public string Header { get; } = header;
    public override string ToString() => Header;
}

public sealed class CalendarEntryViewModel(CalendarEvent e, DateTime day)
{
    public CalendarEvent Event { get; } = e;
    /// <summary>The day the event is listed under (the range's first day for one that started before it).</summary>
    public DateTime Day { get; } = day;

    public string DayHeader
    {
        get
        {
            var text = Day.ToString("dddd", CultureInfo.CurrentCulture) + ", " + MailFormat.DayMonth(Day);
            if (Day == DateTime.Today) return Strings.Calendar_Today + " · " + text;
            if (Day == DateTime.Today.AddDays(1)) return Strings.Calendar_Tomorrow + " · " + text;
            return text;
        }
    }

    public string TimeText => Event.IsAllDay
        ? Strings.Calendar_AllDay
        : $"{Event.Start.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)} – {Event.End.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}";

    /// <summary>
    /// A week view block's time: the start only, as the block's height shows the end ("All day" for all-day events).
    /// </summary>
    public string StartText => Event.IsAllDay ? Strings.Calendar_AllDay : Event.Start.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);

    public string Subject => (Event.IsCancelled ? Strings.Calendar_CancelledPrefix : "") + (string.IsNullOrWhiteSpace(Event.Subject) ? Strings.Common_NoSubject : Event.Subject);

    /// <summary>
    /// How strongly its chip shows: a cancelled event faded (its subject also says so), one that is over a little
    /// less, so what is still to come stands out.
    /// </summary>
    public double ChipOpacity(DateTimeOffset now) => Event.IsCancelled ? 0.55 : Event.End <= now ? 0.65 : 1;

    /// <summary><see cref="ChipOpacity"/> now: the week view's chips and the month view's agenda rows.</summary>
    public double RestingOpacity => ChipOpacity(DateTimeOffset.Now);

    public string Location => Event.Location;
    public bool HasLocation => !string.IsNullOrWhiteSpace(Event.Location);
    public string ResponseText => CalendarFormat.Response(Event);

    /// <summary>Your answer as a pill (accepted, tentative, not answered, declined); the organizer's line stays text.</summary>
    public bool HasResponsePill => CalendarFormat.ResponseKind(Event) is not null;
    public bool HasResponseLine => !HasResponsePill && ResponseText.Length > 0;
    public string ResponsePillStyle => $"Attendance{CalendarFormat.ResponseKind(Event) ?? AttendanceKind.NoResponse}PillStyle";
    public string ResponseDotStyle => $"Attendance{CalendarFormat.ResponseKind(Event) ?? AttendanceKind.NoResponse}DotStyle";

    public string AccessibleName => AccessibleText.Join(Subject, DayHeader, TimeText, Location, ResponseText);
    public override string ToString() => AccessibleName;

    /// <summary>Only your own appointments and meetings you organize can be changed.</summary>
    public bool CanEdit => (!Event.IsMeeting || Event.MyResponse == ResponseType.Organizer) && !Event.IsCancelled;

    /// <summary>What the event's color shows: its free/busy, or cancelled.</summary>
    public StatusKind Status => StatusKinds.Of(Event.FreeBusy, Event.IsCancelled);
}

/// <param name="selfAddress">The signed-in user's address: their row among the attendees says "siz".</param>
/// <param name="status">Whether the time is free in the calendar: shown for a meeting still waiting for an answer.</param>
public sealed partial class CalendarDetailViewModel(CalendarEventDetail detail, bool allowRemoteContent, bool isSeries = false, string? joinUrl = null,
    string? selfAddress = null, TimeStatus? status = null)
    : ObservableObject
{
    public CalendarEventDetail Source => detail;
    public CalendarEvent Event => detail.Event;

    /// <summary>The online meeting the event links to (see <see cref="MeetingLink"/>), or null.</summary>
    public string? JoinUrl => joinUrl;
    public bool HasJoinUrl => joinUrl is not null;
    public string JoinTooltip => joinUrl is null ? "" : Loc.Format(Strings.Meeting_JoinTooltip, new Uri(joinUrl).Host);

    /// <summary>The whole series of a recurring event (its start and end are the first occurrence's).</summary>
    public bool IsSeries => isSeries;
    public bool CanEdit => IsOrganizer && !Event.IsCancelled;
    public string Subject => string.IsNullOrWhiteSpace(Event.Subject) ? Strings.Common_NoSubject : Event.Subject;

    // The header reads as the invitation band in the reading pane does: a small calendar page, the day and times with
    // the length (and "Yarın" beside them), then where and who organizes it.

    public string MonthText => MeetingText.Month(Event.Start);
    public string DayText => MeetingText.Day(Event.Start);
    public string WhenText => MeetingText.When(Event.Start, Event.End, Event.IsAllDay);
    public string DurationText => MeetingText.Duration(Event.Start, Event.End, Event.IsAllDay);
    public string RelativeDayText => MeetingText.RelativeDay(Event.Start);
    public bool HasRelativeDay => RelativeDayText.Length > 0;

    public string Location => Event.Location;
    public bool HasLocation => !string.IsNullOrWhiteSpace(Event.Location);

    /// <summary>"Ana Depo · Düzenleyen: Burak Şahin"; "… · Düzenleyen sizsiniz" for your own meeting; the place alone otherwise.</summary>
    public string PlaceText => string.Join(" · ", new[]
    {
        HasLocation ? Event.Location.Trim() : null,
        !Event.IsMeeting ? null
            : Event.MyResponse == ResponseType.Organizer ? Strings.Response_Organizer
            : Event.Organizer is { } o ? Loc.Format(Strings.Calendar_OrganizerFormat, o.Display) : null,
    }.OfType<string>());

    public bool HasPlace => PlaceText.Length > 0;

    /// <summary>Your answer, shown pressed in the toolbar.</summary>
    public bool IsAccepted => Event.MyResponse == ResponseType.Accept;
    public bool IsTentative => Event.MyResponse == ResponseType.Tentative;
    public bool IsDeclined => Event.MyResponse == ResponseType.Decline;

    /// <summary>Whether the time is free in the calendar, for a meeting still waiting for your answer.</summary>
    public TimeStatus? Status => CanRespond && Event.MyResponse is ResponseType.NoResponseReceived or ResponseType.Unknown ? status : null;
    public bool HasStatus => Status is not null;

    /// <summary>A line between the answers and Delete, when both are there.</summary>
    public bool ShowToolbarSeparator => CanRespond && CanDelete;
    public string OrganizerText => Event.Organizer is { } o ? Loc.Format(Strings.Calendar_OrganizerFormat, o.Display) : "";
    public bool IsOrganizer => Event.MyResponse == ResponseType.Organizer || !Event.IsMeeting;
    public string ResponseText => CalendarFormat.Response(Event);
    public bool HasResponse => ResponseText.Length > 0;

    /// <summary>"Organizer: …" unless that is you, which the response already says ("You are the organizer").</summary>
    public bool ShowOrganizer => Event.Organizer is not null && Event.MyResponse != ResponseType.Organizer;

    /// <summary>
    /// Who is coming: the organizer first (marked so), then the attendees, yours marked "siz". The organizer is listed
    /// once, whether or not Exchange lists them among the attendees too.
    /// </summary>
    public IReadOnlyList<AttendeeMark> AttendeeMarks
    {
        get
        {
            var organizer = Event.IsMeeting ? Event.Organizer : null;
            var people = new List<Attendee>();
            if (organizer is not null) people.Add(new Attendee(organizer, ResponseType.Organizer));
            people.AddRange(detail.RequiredAttendees.Where(a => !IsTheOrganizer(a)));
            return AttendeeMark.From(people, selfAddress);
        }
    }

    public IReadOnlyList<AttendeeMark> OptionalAttendeeMarks => AttendeeMark.From(detail.OptionalAttendees.Where(a => !IsTheOrganizer(a)), selfAddress);
    public bool HasAttendees => AttendeeMarks.Count > 0;
    public bool HasOptionalAttendees => OptionalAttendeeMarks.Count > 0;

    private bool IsTheOrganizer(Attendee a) => MeetingPrep.IsOrganizer(Event, a);

    /// <summary>Attendees can accept/decline; organizers cannot.</summary>
    public bool CanRespond => Event.IsMeeting && !IsOrganizer && !Event.IsCancelled;

    /// <summary>Organizers cancel, attendees remove cancelled meetings; attendees decline instead of deleting.</summary>
    public bool CanDelete => IsOrganizer || Event.IsCancelled;

    /// <summary>The description, with the pictures loaded so far in place of their cid: references.</summary>
    private string _body = detail.Body;

    public string DisplayHtml => MailFormat.PrepareForDisplay(_body, detail.IsHtml, allowRemoteContent);

    /// <summary>Loads the pictures in the description, which then show (<see cref="DisplayHtml"/> changes once).</summary>
    public async Task LoadPicturesAsync(EwsClient client, CancellationToken ct)
    {
        if (!detail.IsHtml) return;
        var pictures = await InlinePictures.LoadAsync(client, detail.Body, detail.Attachments ?? [], ct);
        foreach (var (contentId, data) in pictures) _body = MailFormat.ReplaceContentId(_body, contentId, data);
        if (_body.Contains("\"cid:", StringComparison.OrdinalIgnoreCase))
            Diagnostics.Log($"Event description: a picture is missing ({pictures.Count} loaded, {detail.Attachments?.Count ?? 0} attachments, {detail.Attachments?.Count(a => a.ContentId is not null) ?? 0} with a content id)");
        if (pictures.Count == 0) return;
        OnPropertyChanged(nameof(DisplayHtml));
    }

    /// <summary>The event has a description; without one its frame is left out instead of standing empty.</summary>
    public bool HasBody => !string.IsNullOrWhiteSpace(detail.IsHtml ? MailFormat.HtmlToPlainText(detail.Body) : detail.Body)
        || (detail.IsHtml && detail.Body.Contains("<img", StringComparison.OrdinalIgnoreCase));

    private IEnumerable<Attendee> AllAttendees => MeetingPrep.Invited(detail);

    /// <summary>Getting ready: how the attendees answered ("5 kabul, 1 reddetti"), null without attendees.</summary>
    public string? AttendanceText => MeetingPrep.AttendanceText(AllAttendees);
    public IReadOnlyList<AttendancePill> AttendancePills => MeetingPrep.AttendancePills(AllAttendees);
    public bool HasAttendance => AttendanceText is not null;

    /// <summary>The files attached to the invitation, without the pictures in its description.</summary>
    public IReadOnlyList<AttachmentInfo> Attachments { get; } = (detail.Attachments ?? [])
        .Where(a => !a.IsInline && !MailFormat.ReferencesContentId(detail.Body, a.ContentId)).ToList();
    public bool HasAttachments => Attachments.Count > 0;

    // The card under the event's header: who is coming and the invitation's files, with a line between them when
    // both are there. Without either there is no card.

    /// <summary>The attendance part: meetings, or an event with attendees.</summary>
    public bool HasPeople => Event.IsMeeting || HasAttendees || HasOptionalAttendees;
    public bool ShowAttachmentsDivider => HasAttachments && HasPeople;
    public bool HasPrepCard => HasPeople || HasAttachments;
}

public static class CalendarFormat
{
    /// <summary>
    /// An event's length beside its end in the event dialog: "30 dk", "1 sa 30 dk", "1 gün 2 sa"; an all-day event in
    /// days, its end date included ("2 gün" from 1 to 2 December). Empty when the end is not after the start.
    /// </summary>
    public static string Duration(DateTime start, DateTime end, bool allDay)
    {
        if (allDay)
        {
            var days = (end.Date - start.Date).Days + 1;
            return days < 1 ? "" : Loc.Count(days, Strings.Duration_Day_One, Strings.Duration_Days);
        }
        var total = (int)Math.Round((end - start).TotalMinutes);
        if (total <= 0) return "";
        var parts = new List<string>();
        if (total / 1440 is var d and > 0) parts.Add(Loc.Count(d, Strings.Duration_Day_One, Strings.Duration_Days));
        if (total % 1440 / 60 is var h and > 0) parts.Add(Loc.Format(Strings.Duration_Hours, h));
        if (total % 60 is var m and > 0) parts.Add(Loc.Format(Strings.Duration_Minutes, m));
        return string.Join(" ", parts);
    }

    /// <summary>
    /// An availability row's label: "You" for the user, else the person's name when known, else the address.
    /// </summary>
    public static string AvailabilityLabel(string address, string selfAddress, IReadOnlyDictionary<string, string> names) =>
        string.Equals(address, selfAddress, StringComparison.OrdinalIgnoreCase) ? Strings.Availability_You
        : names.TryGetValue(address, out var name) ? name : address;

    /// <summary>
    /// The local days in [<paramref name="from"/>, <paramref name="to"/>) that an event covers; cancelled and recurring
    /// events leave a day free (a weekly meeting would mark every week alike and say nothing). An event ending at
    /// midnight does not cover the day it ends on.
    /// </summary>
    public static IReadOnlySet<DateTime> BusyDays(IEnumerable<CalendarEvent> events, DateTime from, DateTime to)
    {
        var days = new HashSet<DateTime>();
        foreach (var e in events.Where(e => !e.IsCancelled && !e.IsRecurring))
        {
            var start = e.Start.LocalDateTime;
            var end = e.End.LocalDateTime;
            var last = end > start && end.TimeOfDay == TimeSpan.Zero ? end.Date.AddDays(-1) : end.Date;
            for (var day = start.Date < from.Date ? from.Date : start.Date; day <= last && day < to.Date; day = day.AddDays(1))
                days.Add(day);
        }
        return days;
    }

    public static string Response(CalendarEvent e) => !e.IsMeeting ? "" : e.MyResponse switch
    {
        ResponseType.Organizer => Strings.Response_Organizer,
        ResponseType.Accept => Strings.Response_Accepted,
        ResponseType.Tentative => Strings.Response_Tentative,
        ResponseType.Decline => Strings.Response_Declined,
        _ => Strings.Response_NotResponded,
    };

    /// <summary>
    /// The color of <see cref="Response"/> as a pill (the attendance pills' kinds); null for no meeting and for the
    /// organizer, whose line stays plain text.
    /// </summary>
    public static AttendanceKind? ResponseKind(CalendarEvent e) => !e.IsMeeting ? null : e.MyResponse switch
    {
        ResponseType.Organizer => null,
        ResponseType.Accept => AttendanceKind.Accepted,
        ResponseType.Tentative => AttendanceKind.Tentative,
        ResponseType.Decline => AttendanceKind.Declined,
        _ => AttendanceKind.NoResponse,
    };
}
