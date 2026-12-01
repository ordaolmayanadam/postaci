using System.Globalization;
using ExchangeMail.App.Controls;
using ExchangeMail.App.Helpers;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExchangeMail.App.Views;

public delegate Task<IReadOnlyList<AttendeeAvailability>> AvailabilityLookup(IReadOnlyList<string> attendees, DateTime day);

/// <summary>A "Show as" choice: its name and the status color its event gets in the week view.</summary>
public sealed record ShowAsChoice(StatusKind Status, string Text)
{
    /// <summary>What screen readers call the list item.</summary>
    public override string ToString() => Text;
}

/// <summary>Creates a new appointment/meeting or edits an existing one.</summary>
public sealed partial class AppointmentDialog : ContentDialog
{
    private static readonly int?[] ReminderMinutes = [null, 5, 15, 30, 60, 1440];
    private static readonly FreeBusyStatus[] ShowAs = [FreeBusyStatus.Free, FreeBusyStatus.Tentative, FreeBusyStatus.Busy, FreeBusyStatus.OOF];
    /// <summary>The choices of <see cref="RepeatBox"/>; null: does not repeat.</summary>
    private static readonly RecurrenceKind?[] Repeats =
        [null, RecurrenceKind.Daily, RecurrenceKind.Weekdays, RecurrenceKind.Weekly, RecurrenceKind.Monthly, RecurrenceKind.Yearly];

    private readonly AvailabilityLookup? _availability;
    private readonly CalendarViewModel? _calendar;
    private string _initialBody = "";
    // The availability shown (its day and attendees), and a counter so that a slower, older load cannot replace a newer one.
    private int _availabilityLoad;
    private DateTime? _availabilityDay;
    private string _availabilityAttendees = "";
    private string _initialAttendees = "";

    /// <param name="calendar">Availability, attendee suggestions and person cards come from it; none without.</param>
    /// <param name="attendees">Invited from the start ("Elif Kaya &lt;elif@x&gt;; "), e.g. from a person card.</param>
    public AppointmentDialog(DateTime suggestedStart, CalendarViewModel? calendar = null, string? attendees = null)
    {
        InitializeComponent();
        _calendar = calendar;
        if (calendar is not null)
        {
            _availability = calendar.GetAvailabilityAsync;
            AttendeesBox.SuggestAsync = calendar.SuggestAttendeesAsync;
            AttendeesBox.NameFor = calendar.FindNameAsync;
            AttendeesBox.CardFor = CardFor;
        }
        if (!string.IsNullOrEmpty(attendees)) AttendeesBox.SetValue(attendees);

        // As data with a template, so the closed box and the open list each draw their own swatch.
        ShowAsBox.ItemsSource = new ShowAsChoice[]
        {
            new(StatusKind.Free, Strings.FreeBusy_Free),
            new(StatusKind.Tentative, Strings.Response_Tentative),
            new(StatusKind.Busy, Strings.FreeBusy_Busy),
            new(StatusKind.Away, Strings.FreeBusy_Away),
        };
        ShowAsBox.SelectedIndex = Array.IndexOf(ShowAs, FreeBusyStatus.Busy);

        // Round up to the next half hour.
        var start = suggestedStart.Date.AddMinutes(Math.Ceiling(suggestedStart.TimeOfDay.TotalMinutes / 30) * 30);
        var end = start.AddMinutes(30);
        StartDate.Date = new DateTimeOffset(start.Date);
        StartTime.Time = start.TimeOfDay;
        EndDate.Date = new DateTimeOffset(end.Date);
        EndTime.Time = end.TimeOfDay;
        UpdateRepeatChoices();
        StartDate.DateChanged += (_, _) => UpdateRepeatChoices();
        Loaded += (_, _) => SubjectBox.Focus(FocusState.Programmatic);

        // The length beside the end, and the primary button's word (Save, or Send while someone is invited).
        StartDate.DateChanged += (_, _) => UpdateDuration();
        EndDate.DateChanged += (_, _) => UpdateDuration();
        StartTime.TimeChanged += (_, _) => UpdateDuration();
        EndTime.TimeChanged += (_, _) => UpdateDuration();
        UpdateDuration();
        AttendeesBox.ValueChanged += (_, _) => UpdatePrimaryButton();
        UpdatePrimaryButton();

        // Once shown, the availability follows the form: a changed time moves the proposed band, a changed day or
        // attendee list loads it again.
        StartTime.TimeChanged += (_, _) => FollowForm();
        EndTime.TimeChanged += (_, _) => FollowForm();
        EndDate.DateChanged += (_, _) => FollowForm();
        StartDate.DateChanged += (_, _) => FollowForm();
        AllDayCheck.Checked += (_, _) => FollowForm();
        AllDayCheck.Unchecked += (_, _) => FollowForm();
        AttendeesBox.ValueChanged += (_, _) => FollowForm();
    }

    /// <summary>The repeat choices name the start's weekday, day of the month and date, so they follow the start date.</summary>
    private void UpdateRepeatChoices()
    {
        var day = StartDate.Date?.Date ?? DateTime.Today;
        var selected = Math.Max(0, RepeatBox.SelectedIndex);
        RepeatBox.ItemsSource = new[]
        {
            Strings.Recurrence_None,
            Strings.Recurrence_Daily,
            Strings.Recurrence_Weekdays,
            Loc.Format(Strings.Recurrence_Weekly, day.ToString("dddd", CultureInfo.CurrentCulture)),
            Loc.Format(Strings.Recurrence_Monthly, day.Day),
            Loc.Format(Strings.Recurrence_Yearly, MailFormat.DayMonth(day)),
        };
        RepeatBox.SelectedIndex = selected;
    }

    /// <summary>The last date shows only with a repeat; "Yinelenmez" leaves the row to the repeat choice.</summary>
    private void OnRepeatChanged(object sender, SelectionChangedEventArgs e) =>
        RepeatUntilDate.Visibility = RepeatBox.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The date boxes as wide as a date, not half the dialog.</summary>
    private double DateBoxWidth => 150 * Ui.TextScale;

    private bool _isEdit;

    /// <summary>"30 dk" beside the end; an all-day event in days. Nothing while the end is not after the start.</summary>
    private void UpdateDuration()
    {
        if (StartDate.Date is not { } startDate || EndDate.Date is not { } endDate)
        {
            DurationText.Text = "";
            return;
        }
        var allDay = AllDayCheck.IsChecked == true;
        DurationText.Text = CalendarFormat.Duration(startDate.Date + (allDay ? TimeSpan.Zero : StartTime.Time),
            endDate.Date + (allDay ? TimeSpan.Zero : EndTime.Time), allDay);
    }

    /// <summary>
    /// The primary button says what happens: Save, or with someone invited Send (an edit: Send update), as in Outlook.
    /// </summary>
    private void UpdatePrimaryButton()
    {
        var invites = RecipientParser.Parse(AttendeesBox.Value, out _).Count > 0;
        PrimaryButtonText = !invites ? Strings.Common_Save : _isEdit ? Strings.Appointment_SendUpdate : Strings.Compose_Send;
    }

    /// <summary>Opens the dialog prefilled with an existing event.</summary>
    public static AppointmentDialog ForEdit(CalendarDetailViewModel detail, CalendarViewModel? calendar = null)
    {
        var e = detail.Event;
        var dialog = new AppointmentDialog(e.Start.LocalDateTime, calendar)
        {
            Title = detail.IsSeries ? Strings.Appointment_EditSeries
                : e.IsMeeting ? Strings.Appointment_EditMeeting
                : Strings.Appointment_EditEvent,
        };
        dialog._isEdit = true;
        // A series keeps its dates (they come from its recurrence); its time of day and duration can change.
        dialog.SeriesBar.IsOpen = detail.IsSeries;
        dialog.RepeatRow.Visibility = Visibility.Collapsed;
        dialog.StartDate.IsEnabled = !detail.IsSeries;
        dialog.EndDate.IsEnabled = !detail.IsSeries;
        dialog.SubjectBox.Text = e.Subject;
        dialog.LocationBox.Text = e.Location;
        dialog.AllDayCheck.IsChecked = e.IsAllDay;

        var start = e.Start.LocalDateTime;
        var end = e.End.LocalDateTime;
        dialog.StartDate.Date = new DateTimeOffset(start.Date);
        dialog.StartTime.Time = start.TimeOfDay;
        // An all-day event ends at midnight after its last day; show that last day.
        dialog.EndDate.Date = new DateTimeOffset(e.IsAllDay ? end.Date.AddDays(-1) : end.Date);
        dialog.EndTime.Time = end.TimeOfDay;

        dialog._initialAttendees = RecipientTokens.Join(detail.Source.RequiredAttendees.Select(a => a.Mailbox), null);
        dialog.AttendeesBox.SetValue(dialog._initialAttendees);
        dialog._initialBody = MailFormat.HtmlToPlainText(detail.Source.Body);
        dialog.BodyBox.Text = dialog._initialBody;

        var minutes = detail.Source.ReminderMinutes;
        dialog.ReminderBox.SelectedIndex = minutes is null
            ? 0
            : Array.FindIndex(ReminderMinutes, m => m is { } x && x >= minutes) is var i and >= 0 ? i : ReminderMinutes.Length - 1;
        dialog.ShowAsBox.SelectedIndex = Math.Max(0, Array.IndexOf(ShowAs, e.FreeBusy));
        dialog.UpdateDuration();
        dialog.UpdatePrimaryButton();
        return dialog;
    }

    /// <summary>The appointment to create or the new values, set when the user pressed Kaydet with valid input.</summary>
    public NewAppointment? Result { get; private set; }

    /// <summary>When editing: the description text was changed (otherwise the original formatted body is kept).</summary>
    public bool BodyChanged => BodyBox.Text != _initialBody;

    /// <summary>When editing: the attendee list was changed (other addresses, not only their order or names).</summary>
    public bool AttendeesChanged => !RecipientTokens.SameAddresses(AttendeesBox.Value, _initialAttendees);

    private FrameworkElement? CardFor(MailboxAddress address)
    {
        if (_calendar is null) return null;
        var card = new PersonCardViewModel(_calendar.Client, _calendar.AccountEmail);
        _ = card.LoadAsync(address);
        return new Controls.PersonCard(card, ActualTheme, compose: null);
    }

    private void OnAllDayChanged(object sender, RoutedEventArgs e)
    {
        // All day: no times (rather than greyed-out ones); the length counts days.
        var timed = AllDayCheck.IsChecked != true ? Visibility.Visible : Visibility.Collapsed;
        StartTime.Visibility = timed;
        EndTime.Visibility = timed;
        UpdateDuration();
    }

    private async void OnShowAvailability(object sender, RoutedEventArgs e) => await LoadAvailabilityAsync(bringIntoView: true);

    private async void FollowForm()
    {
        if (Availability.Visibility != Visibility.Visible) return;
        if (StartDate.Date?.Date != _availabilityDay || AttendeesBox.Value != _availabilityAttendees)
        {
            await LoadAvailabilityAsync(bringIntoView: false);
            return;
        }
        var (start, end) = SelectedTimes();
        Availability.MoveProposal(start, end);
    }

    /// <summary>
    /// Loads the day's free/busy of the user and the attendees, with each row named: by the name the attendee was
    /// picked with, else (a typed address, and the user's own row) the directory's.
    /// </summary>
    private async Task LoadAvailabilityAsync(bool bringIntoView)
    {
        if (_availability is null || _calendar is null || StartDate.Date is not { } date) return;
        var load = ++_availabilityLoad;
        var day = date.Date;
        var attendeesText = AttendeesBox.Value;
        var attendees = RecipientParser.Parse(attendeesText, out _);
        var self = _calendar.AccountEmail;
        var names = AttendeesBox.People
            .Where(p => !string.IsNullOrWhiteSpace(p.Name) && !string.Equals(p.Name, p.Address, StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => p.Address, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Name!, StringComparer.OrdinalIgnoreCase);
        AvailabilityRing.IsActive = true;
        try
        {
            var unnamed = attendees.Prepend(self).Where(a => !names.ContainsKey(a)).ToList();
            var peopleTask = _availability(attendees, day);
            var foundTask = _calendar.FindNamesAsync(unnamed);
            var people = await peopleTask;
            var found = await foundTask;
            if (load != _availabilityLoad) return; // a newer load has started
            foreach (var (address, name) in found) names.TryAdd(address, name);
            var rows = people.Select(p => new AvailabilityRow(p, CalendarFormat.AvailabilityLabel(p.Address, self, names),
                names.TryGetValue(p.Address, out var n) ? n : p.Address)).ToList();
            var (start, end) = SelectedTimes();
            Availability.Show(day, rows, start, end);
            Availability.Visibility = Visibility.Visible;
            AvailabilityHint.Text = day.ToString("D") + " · 07:00–20:00";
            _availabilityDay = day;
            _availabilityAttendees = attendeesText;
            // It opens at the bottom of the form: bring it into view, once laid out.
            if (bringIntoView)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () => Availability.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true }));
        }
        catch (Exception ex)
        {
            if (load == _availabilityLoad) AvailabilityHint.Text = Loc.Format(Strings.Appointment_AvailabilityFailed, ex.Message);
        }
        finally
        {
            if (load == _availabilityLoad) AvailabilityRing.IsActive = false;
        }
    }

    private (DateTimeOffset? Start, DateTimeOffset? End) SelectedTimes()
    {
        if (StartDate.Date is not { } startDate || EndDate.Date is not { } endDate || AllDayCheck.IsChecked == true) return (null, null);
        return (Local(startDate.Date + StartTime.Time), Local(endDate.Date + EndTime.Time));
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ErrorBar.IsOpen = false;
        var error = TryBuild(out var appointment);
        if (error is not null)
        {
            ErrorBar.Message = error;
            ErrorBar.IsOpen = true;
            args.Cancel = true;
            return;
        }
        Result = appointment;
    }

    private string? TryBuild(out NewAppointment? appointment)
    {
        appointment = null;
        if (string.IsNullOrWhiteSpace(SubjectBox.Text)) return Strings.Appointment_SubjectRequired;
        if (StartDate.Date is not { } startDate || EndDate.Date is not { } endDate) return Strings.AutoReply_PickDates;

        var attendees = RecipientParser.Parse(AttendeesBox.Value, out var invalid);
        if (invalid.Count > 0) return Loc.Format(Strings.Appointment_InvalidAttendees, string.Join(", ", invalid));

        var allDay = AllDayCheck.IsChecked == true;
        var start = allDay ? Local(startDate.Date) : Local(startDate.Date + StartTime.Time);
        var end = allDay ? Local(endDate.Date.AddDays(1)) : Local(endDate.Date + EndTime.Time);
        if (end <= start) return Strings.Common_EndBeforeStart;

        RecurrencePattern? recurrence = null;
        if (Repeats[Math.Clamp(RepeatBox.SelectedIndex, 0, Repeats.Length - 1)] is { } kind)
        {
            DateOnly? until = RepeatUntilDate.Date is { } u ? DateOnly.FromDateTime(u.Date) : null;
            if (until < DateOnly.FromDateTime(startDate.Date)) return Strings.Appointment_RepeatUntilBeforeStart;
            recurrence = new RecurrencePattern(kind, until);
        }

        appointment = new NewAppointment
        {
            Subject = SubjectBox.Text.Trim(),
            Location = LocationBox.Text.Trim(),
            Start = start,
            End = end,
            IsAllDay = allDay,
            HtmlBody = MailFormat.PlainTextToHtml(BodyBox.Text),
            RequiredAttendees = attendees,
            ReminderMinutes = ReminderMinutes[Math.Clamp(ReminderBox.SelectedIndex, 0, ReminderMinutes.Length - 1)],
            FreeBusy = ShowAs[Math.Clamp(ShowAsBox.SelectedIndex, 0, ShowAs.Length - 1)],
            Recurrence = recurrence,
        };
        return null;
    }

    private static DateTimeOffset Local(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Local));
}
