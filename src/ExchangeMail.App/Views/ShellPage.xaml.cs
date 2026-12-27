using System.ComponentModel;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.System.Power;
using Windows.Networking.Connectivity;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace ExchangeMail.App.Views;

/// <summary>Signed-in shell: left navigation rail (mail, calendar, contacts, settings) and the background mail poll.</summary>
public sealed partial class ShellPage : Page
{
    private MailSession? _session;
    private DispatcherQueueTimer? _pollTimer;
    private CancellationTokenSource? _watchCts;
    private ReminderWatcher? _reminders;

    public ShellPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (Nav.SettingsItem is NavigationViewItem settings) settings.Content = Strings.Nav_Settings;
        };
    }

    /// <summary>The signed-in shell, for the tray menu; null while signed out.</summary>
    public static ShellPage? Current { get; private set; }

    public MainViewModel Mail { get; private set; } = null!;
    public CalendarViewModel Calendar { get; private set; } = null!;
    public ContactsViewModel Contacts { get; private set; } = null!;
    public SettingsViewModel Settings { get; private set; } = null!;
    public AutoReplyViewModel AutoReply { get; private set; } = null!;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not MailSession session) return;

        _session = session;
        Mail = new MainViewModel(session);
        Calendar = new CalendarViewModel(session);
        Contacts = new ContactsViewModel(session);
        AutoReply = new AutoReplyViewModel(session);
        Settings = new SettingsViewModel(session, App.Settings, App.Credentials) { AutoReply = AutoReply, Startup = App.Startup, FontChoices = Services.FontCatalog.InstalledFamilies };
        Current = this;
        Bindings.Update();
        _ = AutoReply.LoadAsync();

        Mail.ComposeRequested += OnComposeRequested;
        Mail.NewMailArrived += OnNewMailArrived;
        Mail.MessagesRead += (_, ids) => App.Notifications.RemoveReadMail(ids);
        Mail.PropertyChanged += OnMailPropertyChanged;
        App.Notifications.MessageRequested += OnNotificationClicked;
        // Started by a click on a notification: show that message once the inbox is there.
        if (App.Notifications.TryTakeLaunchRequest(out var launchMessage)) Mail.OpenWhenLoaded = launchMessage;
        Contacts.ComposeRequested += OnComposeRequested;
        Contacts.SendFileRequested += (_, person) => _ = SendFileToAsync(person);
        Contacts.ScheduleRequested += (_, person) => _ = ScheduleWithAsync(person);
        Settings.SignedOut += OnSignedOut;
        session.Preferences.PropertyChanged += OnPreferenceChanged;

        _pollTimer = DispatcherQueue.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromSeconds(Math.Max(15, session.Preferences.RefreshIntervalSeconds));
        _pollTimer.Tick += async (_, _) =>
        {
            // Without a connection the tick also loads what could not be loaded (the folders, the open list).
            try { await (Mail.IsOffline ? Mail.ReconnectAsync() : Mail.BackgroundRefreshAsync()); }
            catch (Exception ex) { Diagnostics.Log("Poll", ex); /* the next tick retries */ }
            // The calendar is kept up to date the same way once it has been opened.
            try { await Calendar.BackgroundRefreshAsync(); }
            catch (Exception ex) { Diagnostics.Log("Calendar poll", ex); }
        };
        _pollTimer.Start();

        // Changes pushed by Exchange trigger the same refresh right away; the timer above stays as the fallback.
        _watchCts = new CancellationTokenSource();
        var watcher = _watcher = new MailboxWatcher(session.Client);
        watcher.Changed +=(_, events) => DispatcherQueue.TryEnqueue(async () =>
        {
            if (Mail.ConcernsMail(events)) RefreshNow();
            try
            {
                if (await Calendar.ConcernsCalendarAsync(events)) await Calendar.BackgroundRefreshAsync();
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Calendar refresh after a change", ex);
            }
        });
        _ = watcher.RunAsync(_watchCts.Token);

        // Event reminders; Snooze and Dismiss on their notifications come back here.
        _reminders = new ReminderWatcher(session.Client, () => MeetingLink.ParseHosts(session.Preferences.MeetingHosts));
        _reminders.Due += (_, due) => DispatcherQueue.TryEnqueue(async () =>
        {
            if (session.Preferences.ShowReminders) App.Notifications.ShowReminder(due, await AttendanceOfAsync(session, due));
        });
        _reminders.Gone += (_, key) => DispatcherQueue.TryEnqueue(() => App.Notifications.RemoveReminder(key));
        App.Notifications.ReminderActionRequested += OnReminderAction;
        App.Notifications.CalendarRequested += OnCalendarRequested;
        App.Notifications.PrepareRequested += OnPrepareRequested;
        App.Notifications.MailActionRequested += OnMailAction;
        App.Notifications.InviteActionRequested += OnInviteAction;
        if (App.Notifications.TryTakeLaunchReminderAction(out var launchReminder)) OnReminderAction(this, launchReminder!);
        if (App.Notifications.TryTakeLaunchMailAction(out var launchMail)) OnMailAction(this, launchMail!);
        if (App.Notifications.TryTakeLaunchInviteAction(out var launchInvite)) OnInviteAction(this, launchInvite!);
        _ = _reminders.RunAsync(_watchCts.Token);

        // A lost connection shows in the folder pane; the network coming back or a wake-up connects again at once.
        session.Client.ReachabilityChanged += OnReachabilityChanged;
        Mail.SetReachable(session.Client.IsReachable);
        NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
        PowerManager.SystemSuspendStatusChanged += OnSuspendStatusChanged;

        Nav.SelectedItem = MailItem;
    }

    private MailboxWatcher? _watcher;
    private DispatcherQueueTimer? _wakeTimer;

    private void OnReachabilityChanged(object? sender, bool reachable) => DispatcherQueue.TryEnqueue(() =>
    {
        var wasOffline = Mail.IsOffline;
        Mail.SetReachable(reachable);
        // Answered again (a calendar or reminder request, say): what could not be loaded loads now.
        if (reachable && wasOffline) WakeUp();
    });

    private void OnNetworkStatusChanged(object sender) => DispatcherQueue.TryEnqueue(() => WakeSoon(TimeSpan.FromSeconds(2)));

    private void OnSuspendStatusChanged(object? sender, object e)
    {
        if (PowerManager.SystemSuspendStatus is SystemSuspendStatus.AutoResume or SystemSuspendStatus.ManualResume)
            DispatcherQueue.TryEnqueue(() => WakeSoon(TimeSpan.FromSeconds(3)));
    }

    /// <summary>
    /// Connects again once things settle: a network change comes in bursts, and after a wake-up the network takes a
    /// moment to return.
    /// </summary>
    private void WakeSoon(TimeSpan delay)
    {
        if (_session is null) return;
        if (_wakeTimer is null)
        {
            _wakeTimer = DispatcherQueue.CreateTimer();
            _wakeTimer.IsRepeating = false;
            _wakeTimer.Tick += (_, _) => WakeUp();
        }
        _wakeTimer.Interval = delay;
        _wakeTimer.Start();
    }

    /// <summary>The streaming connection starts over, and the mail (and calendar, if opened) is checked now.</summary>
    private async void WakeUp()
    {
        if (_session is null) return;
        Diagnostics.Log("Network back or woke up: connecting again");
        _watcher?.Wake();
        try { await Mail.ReconnectAsync(); }
        catch (Exception ex) { Diagnostics.Log("Reconnect", ex); }
        try { await Calendar.BackgroundRefreshAsync(); }
        catch (Exception ex) { Diagnostics.Log("Calendar refresh after reconnecting", ex); }
    }

    private async void OnMailAction(object? sender, Services.MailAction action)
    {
        try
        {
            if (action.Delete) await Mail.DeleteFromNotificationAsync(action.Id);
            else await Mail.MarkReadFromNotificationAsync(action.Id);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            Diagnostics.Log("New mail notification action", ex);
        }
    }

    private async void OnInviteAction(object? sender, Services.InviteAction action)
    {
        try
        {
            await Mail.RespondFromNotificationAsync(action.Id, action.Response);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            Diagnostics.Log("Invitation notification action", ex);
        }
    }

    private async void OnReminderAction(object? sender, Services.ReminderAction action)
    {
        if (_reminders is null) return;
        try
        {
            if (action.SnoozeFor is { } delay) await _reminders.SnoozeAsync(action.Id, delay);
            else await _reminders.DismissAsync(action.Id);
        }
        catch (Exception ex) when (ex is ExchangeMail.Core.Ews.EwsException or HttpRequestException or IOException)
        {
            // The reminder stays in Exchange and is shown again at the next check.
            Diagnostics.Log("Reminder action", ex);
        }
    }

    private void OnCalendarRequested(object? sender, EventArgs e) => Nav.SelectedItem = CalendarItem;

    private async void OnPrepareRequested(object? sender, Services.MeetingRequest meeting) =>
        await ShowInCalendarAsync(meeting.ItemId, meeting.Start);

    /// <summary>Goes to the calendar, on the event's day with the event selected (by id, else by its start).</summary>
    public async Task ShowInCalendarAsync(string itemId, DateTimeOffset start)
    {
        Nav.SelectedItem = CalendarItem;
        await Calendar.ShowEventAsync(itemId, start);
    }

    /// <summary>
    /// How a meeting's attendees answered ("5 kabul, 1 reddetti") for its reminder, if Exchange tells within two
    /// seconds; the reminder never waits longer.
    /// </summary>
    private static async Task<string?> AttendanceOfAsync(MailSession session, DueReminder due)
    {
        if (!due.Reminder.IsCalendar) return null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            var detail = await session.Client.GetAppointmentAsync(due.Reminder.ItemId, timeout.Token);
            return MeetingPrep.AttendanceText(detail.RequiredAttendees.Concat(detail.OptionalAttendees));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _pollTimer?.Stop();
        _wakeTimer?.Stop();
        _watchCts?.Cancel();
        NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
        PowerManager.SystemSuspendStatusChanged -= OnSuspendStatusChanged;
        if (_session is not null) _session.Client.ReachabilityChanged -= OnReachabilityChanged;
        App.Notifications.MessageRequested -= OnNotificationClicked;
        App.Notifications.ReminderActionRequested -= OnReminderAction;
        App.Notifications.CalendarRequested -= OnCalendarRequested;
        App.Notifications.PrepareRequested -= OnPrepareRequested;
        App.Notifications.MailActionRequested -= OnMailAction;
        App.Notifications.InviteActionRequested -= OnInviteAction;
        App.Notifications.SetBadge(0);
        App.MainWindow.SetUnreadCount(0);
        if (Current == this) Current = null;
        if (_session is not null) _session.Preferences.PropertyChanged -= OnPreferenceChanged;
    }

    private async void OnNewMailArrived(object? sender, IReadOnlyList<ExchangeMail.Core.Models.MailSummary> items)
    {
        if (_session?.Preferences is not { } preferences) return;
        if (!preferences.ShowNotifications)
        {
            Diagnostics.Log($"New mail in the inbox: {items.Count}, notification off in Settings");
            return;
        }
        var now = DateTime.Now;
        var busy = QuietHours.NeedsCalendar(preferences, now) ? await IsBusyNowAsync() : null;
        var quiet = QuietHours.IsQuiet(preferences, now, busy);
        var shown = QuietHours.ToNotify(items, quiet, preferences.NotifyHighImportance);
        Diagnostics.Log($"New mail in the inbox: {items.Count}, notification for {shown.Count}{(quiet ? " (quiet hours)" : "")}");
        if (shown.Count == 0) return;
        // A single invitation says when and where its meeting is, and can be answered from the notification.
        var invitation = shown.Count == 1 ? await Mail.InvitationForNotificationAsync(shown[0]) : null;
        App.Notifications.ShowNewMail(shown, invitation);
    }

    // Whether the calendar shows the user busy now, asked at most every 5 minutes; null when it could not be asked.
    private (DateTimeOffset At, bool Busy)? _busyNow;

    private async Task<bool?> IsBusyNowAsync()
    {
        var now = DateTimeOffset.Now;
        if (_busyNow is { } known && now - known.At < TimeSpan.FromMinutes(5)) return known.Busy;
        try
        {
            var events = await _session!.Client.FindAppointmentsAsync(now, now.AddMinutes(1));
            var busy = QuietHours.IsBusy(events, now);
            _busyNow = (now, busy);
            return busy;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Diagnostics.Log("Quiet hours: calendar", ex);
            return null;
        }
    }

    private void OnMailPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.InboxUnreadCount)) return;
        App.Notifications.SetBadge(Mail.InboxUnreadCount);
        App.MainWindow.SetUnreadCount(Mail.InboxUnreadCount);
    }

    /// <summary>Checks for new mail immediately (tray menu).</summary>
    public async void RefreshNow()
    {
        try { await Mail.BackgroundRefreshAsync(); }
        catch (Exception ex) { Diagnostics.Log("Refresh", ex); }
    }

    private async void OnNotificationClicked(object? sender, string? itemId)
    {
        Nav.SelectedItem = MailItem;
        if (itemId is not null) await Mail.OpenInboxMessageAsync(itemId);
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            Show(typeof(SettingsPage), Settings);
            _ = AutoReply.LoadAsync(); // may have been changed in Outlook/OWA meanwhile
            return;
        }

        switch ((args.SelectedItem as NavigationViewItem)?.Tag as string)
        {
            case "mail": Show(typeof(MailPage), Mail); break;
            case "calendar": Show(typeof(CalendarPage), Calendar); break;
            case "contacts": Show(typeof(ContactsPage), Contacts); break;
        }
    }

    private void Show(Type pageType, object viewModel)
    {
        if (ContentFrame.CurrentSourcePageType == pageType) return;
        // Pages use NavigationCacheMode="Required", so each one keeps its state between visits.
        ContentFrame.Navigate(pageType, viewModel, new EntranceNavigationTransitionInfo());
        ContentFrame.BackStack.Clear();
    }

    private void OnNavigationAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Nav.SelectedItem = args.Element;
    }

    private void OnComposeRequested(object? sender, ComposeViewModel compose) => new ComposeWindow(compose).Activate();

    /// <summary>"Send file" (a person card, Contacts): picks files, then opens a new message to the person with them.</summary>
    public async Task SendFileToAsync(ExchangeMail.Core.Models.MailboxAddress person)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        var files = await picker.PickMultipleFilesAsync();
        var read = new List<(string Name, byte[] Content)>();
        foreach (var file in files)
        {
            try
            {
                read.Add((file.Name, await File.ReadAllBytesAsync(file.Path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Mail.ErrorMessage = Loc.Format(Strings.Compose_AttachFailed, file.Name, ex.Message);
            }
        }
        if (read.Count > 0) Mail.NewMailTo(person, read);
    }

    /// <summary>Goes to the mail page, to a person's messages or one of them (the Contacts page's card).</summary>
    public async Task ShowMessagesFromAsync(ExchangeMail.Core.Models.MailboxAddress person, string? itemId)
    {
        Nav.SelectedItem = MailItem;
        await Mail.ShowMessagesFromAsync(person, itemId);
    }

    /// <summary>"Add to my contacts" (a person card): the new contact dialog with the name and address filled in.</summary>
    public async Task AddContactAsync(ExchangeMail.Core.Models.MailboxAddress person)
    {
        var dialog = new ContactDialog(person) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || dialog.Result is not { } contact) return;
        // The contacts may not be on screen: a failure is told here.
        if (!await Contacts.CreateAsync(contact) && Contacts.ErrorMessage is { } error)
            await new ContentDialog { Title = Strings.Contacts_AddToMine, Content = error, CloseButtonText = Strings.Common_Close, XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();
    }

    /// <summary>"Schedule meeting" (a person card, Contacts): the new event dialog with the person invited.</summary>
    public async Task ScheduleWithAsync(ExchangeMail.Core.Models.MailboxAddress person)
    {
        var dialog = new AppointmentDialog(DateTime.Now, Calendar, ComposeViewModel.FormatRecipient(person) + "; ")
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || dialog.Result is not { } appointment) return;
        // The calendar may not be on screen: a failure is told here.
        if (!await Calendar.CreateAsync(appointment) && Calendar.ErrorMessage is { } error)
            await new ContentDialog { Title = Strings.Person_ScheduleMeeting, Content = error, CloseButtonText = Strings.Common_Close, XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();
    }

    private void OnPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_session is null) return;
        switch (e.PropertyName)
        {
            case nameof(UserPreferences.Theme):
                App.MainWindow.ApplyTheme(_session.Preferences.Theme);
                break;
            case nameof(UserPreferences.RefreshIntervalSeconds) when _pollTimer is not null:
                _pollTimer.Interval = TimeSpan.FromSeconds(Math.Max(15, _session.Preferences.RefreshIntervalSeconds));
                break;
        }
    }

    private void OnSignedOut(object? sender, EventArgs e)
    {
        _pollTimer?.Stop();
        _session?.Dispose();
        App.MainWindow.ShowLogin(autoConnect: false);
    }
}
