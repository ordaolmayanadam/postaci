using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Microsoft.Windows.BadgeNotifications;

namespace ExchangeMail.App.Services;

/// <summary>Dismiss or snooze, chosen on a reminder notification.</summary>
public sealed record ReminderAction(EwsItemId Id, TimeSpan? SnoozeFor);

/// <summary>Mark as read or Delete, chosen on a new mail notification; <see cref="Id"/> is the message's item id.</summary>
public sealed record MailAction(string Id, bool Delete);

/// <summary>An answer chosen on a meeting invitation's notification; <see cref="Id"/> is the invitation's item id.</summary>
public sealed record InviteAction(string Id, MeetingResponse Response);

/// <summary>Windows toast notifications for new mail and event reminders, and the unread badge on the taskbar icon.</summary>
public sealed class NotificationService
{
    private const string ReminderGroup = "reminder";
    private const string MailGroup = "mail";

    // New mail notifications still on screen or in the notification centre: tag → ids of their messages not read yet.
    private readonly Dictionary<string, HashSet<string>> _mailNotifications = [];

    private bool _registered;
    private bool _launchRequested;
    private string? _launchMessageId;
    private ReminderAction? _launchReminderAction;
    private MailAction? _launchMailAction;

    /// <summary>A notification was clicked; the argument is the message's item id (null for "several new messages").</summary>
    public event EventHandler<string?>? MessageRequested;

    /// <summary>Dismiss or Snooze was chosen on a reminder.</summary>
    public event EventHandler<ReminderAction>? ReminderActionRequested;

    /// <summary>A reminder itself was clicked.</summary>
    public event EventHandler? CalendarRequested;

    /// <summary>"Prepare" on a reminder: the calendar shows that meeting.</summary>
    public event EventHandler<MeetingRequest>? PrepareRequested;

    /// <summary>Mark as read or Delete was chosen on a new mail notification.</summary>
    public event EventHandler<MailAction>? MailActionRequested;

    /// <summary>An answer was chosen on a meeting invitation's notification.</summary>
    public event EventHandler<InviteAction>? InviteActionRequested;

    private InviteAction? _launchInviteAction;

    /// <summary>
    /// Registers for clicks on this app's notifications. The name and icon shown on them come from the package
    /// manifest; a click while the app is closed starts it through the COM activator declared there.
    /// </summary>
    public void Register()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += OnInvoked;
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex)
        {
            // Notifications are a convenience; mail keeps working without them.
            ViewModels.Diagnostics.Log("Notification registration", ex);
        }
    }

    public void Unregister()
    {
        if (!_registered) return;
        try
        {
            SetBadge(0);
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        _registered = false;
    }

    /// <param name="invitation">For a single message that is a meeting invitation: its meeting, when it could be read.
    /// The notification then says when and where, and answers it.</param>
    public void ShowNewMail(IReadOnlyList<MailSummary> items, MeetingInvitation? invitation = null)
    {
        if (!_registered || items.Count == 0) return;

        // Texts from the mail go through NotificationText: one character XML does not allow and Windows shows nothing.
        var builder = new AppNotificationBuilder();
        if (items.Count == 1 && invitation is not null)
        {
            var mail = items[0];
            var when = MeetingText.When(invitation.Start, invitation.End, invitation.IsAllDay);
            var location = NotificationText.Clean(invitation.Location).Trim();
            builder.AddArgument("action", "open").AddArgument("id", mail.ItemId.Id)
                .AddText($"{Sender(mail)} · {Strings.Mail_MeetingInvitation}")
                .AddText(Subject(mail.Subject))
                .AddText(location.Length == 0 ? when : $"{when} · {location}");
            // Answered without opening the window, as with the reading pane's buttons.
            foreach (var (answer, label) in new[] { (MeetingResponse.Accept, Strings.Meeting_Accept), (MeetingResponse.Tentative, Strings.Response_Tentative), (MeetingResponse.Decline, Strings.Meeting_Decline) })
                builder.AddButton(new AppNotificationButton(label)
                    .AddArgument("action", "invite").AddArgument("id", mail.ItemId.Id).AddArgument("answer", answer.ToString()));
        }
        else if (items.Count == 1)
        {
            var mail = items[0];
            builder.AddArgument("action", "open").AddArgument("id", mail.ItemId.Id)
                .AddText(Sender(mail))
                .AddText(Subject(mail.Subject));
            var preview = NotificationText.Shorten(mail.Preview, 140);
            if (preview.Length > 0) builder.AddText(preview);
            // Done without opening the window; the notification goes away with the click.
            builder.AddButton(new AppNotificationButton(Strings.Mail_MarkRead)
                .AddArgument("action", "mail-read").AddArgument("id", mail.ItemId.Id));
            builder.AddButton(new AppNotificationButton(Strings.Common_Delete)
                .AddArgument("action", "mail-delete").AddArgument("id", mail.ItemId.Id));
        }
        else
        {
            var senders = items.Select(i => NotificationText.Clean(i.From?.Display)).Where(s => s.Length > 0).Distinct().Take(3);
            builder.AddArgument("action", "inbox")
                .AddText(Loc.Count(items.Count, Strings.Notification_NewMessages_One, Strings.Notification_NewMessages))
                .AddText(string.Join(", ", senders));
        }

        try
        {
            var notification = builder.BuildNotification();
            notification.Tag = Guid.NewGuid().ToString("N");
            notification.Group = MailGroup;
            AppNotificationManager.Default.Show(notification);
            _mailNotifications[notification.Tag] = items.Select(i => i.ItemId.Id).ToHashSet();
        }
        catch (Exception ex)
        {
            ViewModels.Diagnostics.Log("New mail notification", ex);
        }
    }

    private static string Sender(MailSummary mail) =>
        NotificationText.Clean(mail.From?.Display) is { Length: > 0 } name ? name : Strings.Notification_NewMessage;

    private static string Subject(string? subject) =>
        NotificationText.Clean(subject) is var clean && !string.IsNullOrWhiteSpace(clean) ? clean : Strings.Common_NoSubject;

    /// <summary>
    /// Takes away the new mail notifications whose messages are all read now (in Postacı or elsewhere). Notifications
    /// shown before Postacı was last started are not known and stay.
    /// </summary>
    public async void RemoveReadMail(IReadOnlyCollection<string> readIds)
    {
        if (!_registered || _mailNotifications.Count == 0) return;
        var done = new List<string>();
        foreach (var (tag, unread) in _mailNotifications)
        {
            unread.ExceptWith(readIds);
            if (unread.Count == 0) done.Add(tag);
        }
        foreach (var tag in done)
        {
            _mailNotifications.Remove(tag);
            try
            {
                await AppNotificationManager.Default.RemoveByTagAndGroupAsync(tag, MailGroup);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
    }

    /// <summary>
    /// An event reminder. It stays on screen until acted on (the reminder scenario). Join opens the meeting address
    /// through Windows, so it works even when Postacı has been closed since; Snooze and Dismiss go to Exchange.
    /// </summary>
    public void ShowReminder(DueReminder due, string? attendance = null)
    {
        if (!_registered) return;
        var r = due.Reminder;
        var id = r.ItemId;

        // A meeting ahead snoozes until a few minutes before it starts; a task or a meeting under way, for a while.
        var now = DateTimeOffset.Now;
        var (choices, selected) = ReminderTiming.SnoozeChoices(r.Start, now, r.IsCalendar);
        var snooze = new AppNotificationComboBox("snooze");
        foreach (var choice in choices) snooze.AddItem(choice.Value, choice.Label);
        snooze.SetSelectedItem(selected);

        // "10 dk sonra · 10:00 – 10:30 · Jitsi": as of now (Windows does not update a notification's text).
        var when = r.IsCalendar ? $"{ReminderTiming.StartsIn(r.Start, now)} · {WhenText(r)}" : WhenText(r);
        var builder = new AppNotificationBuilder()
            .SetScenario(AppNotificationScenario.Reminder)
            .AddArgument("action", "calendar")
            .AddText(Subject(r.Subject))
            .AddText(when);
        if (!string.IsNullOrEmpty(attendance)) builder.AddText(NotificationText.Clean(attendance));
        builder.AddComboBox(snooze);
        // Windows gives the buttons equal widths; with four, "Toplantıya katıl" broke over two lines, so the short "Katıl".
        // In Windows' green (the only emphasis a notification button has): the thing to do when a meeting starts.
        if (due.JoinUrl is { } join)
            builder.AddButton(new AppNotificationButton(Strings.Reminder_Join).SetInvokeUri(new Uri(join))
                .SetButtonStyle(AppNotificationButtonStyle.Success));
        // Opens the meeting in the calendar, with its attendance and files.
        if (r.IsCalendar)
            builder.AddButton(new AppNotificationButton(Strings.Reminder_Prepare)
                .AddArgument("action", "prep").AddArgument("id", id.Id)
                .AddArgument("start", r.Start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
        // The start goes along: "5 dk kala" becomes a delay when Snooze is clicked, not when the notification is shown.
        builder.AddButton(new AppNotificationButton(Strings.Reminder_Snooze)
            .AddArgument("action", "snooze").AddArgument("id", id.Id).AddArgument("ck", id.ChangeKey ?? "")
            .AddArgument("start", r.Start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)));
        builder.AddButton(new AppNotificationButton(Strings.Reminder_Dismiss)
            .AddArgument("action", "dismiss").AddArgument("id", id.Id).AddArgument("ck", id.ChangeKey ?? ""));

        try
        {
            var notification = builder.BuildNotification();
            notification.Tag = ReminderTag(due.Key);
            notification.Group = ReminderGroup;
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            ViewModels.Diagnostics.Log("Reminder notification", ex);
        }
    }

    /// <summary>Takes away a reminder that was dismissed or snoozed elsewhere (in Outlook, on a phone).</summary>
    public async void RemoveReminder(string key)
    {
        if (!_registered) return;
        try
        {
            await AppNotificationManager.Default.RemoveByTagAndGroupAsync(ReminderTag(key), ReminderGroup);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    /// <summary>"14:00 – 15:00 · Room 3", with the date when the event is not today.</summary>
    private static string WhenText(EventReminder r)
    {
        var culture = CultureInfo.CurrentCulture;
        var start = r.Start.ToLocalTime();
        var time = $"{start.ToString("t", culture)} – {r.End.ToLocalTime().ToString("t", culture)}";
        if (start.Date != DateTime.Today) time = $"{ViewModels.MailFormat.DayMonth(start.DateTime)} {time}";
        var location = NotificationText.Clean(r.Location);
        return string.IsNullOrWhiteSpace(location) ? time : $"{time} · {location}";
    }

    /// <summary>Notification tags are limited to 64 characters; item ids are longer.</summary>
    private static string ReminderTag(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];

    /// <summary>A plain informational notification (no action when clicked other than opening the app).</summary>
    public void ShowInfo(string title, string text)
    {
        if (!_registered) return;
        try
        {
            AppNotificationManager.Default.Show(new AppNotificationBuilder().AddArgument("action", "open-app").AddText(title).AddText(text).BuildNotification());
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    /// <summary>Shows the unread count on the taskbar icon; 0 clears it.</summary>
    public void SetBadge(int unread)
    {
        if (!_registered) return;
        try
        {
            if (unread > 0) BadgeNotificationManager.Current.SetBadgeAsCount((uint)Math.Min(unread, 99));
            else BadgeNotificationManager.Current.ClearBadge();
        }
        catch (Exception ex)
        {
            ViewModels.Diagnostics.Log("Badge notification", ex);
        }
    }

    /// <summary>
    /// The app was started by a click on one of its notifications; the shell acts on it once signed in. True for a
    /// button that needs no window (Snooze, Dismiss, Mark as read, Delete): the app then starts in the tray.
    /// </summary>
    public bool HandleLaunch(AppNotificationActivatedEventArgs args)
    {
        // A button on a notification shown before Postacı was closed: done once signed in.
        if (ReminderActionOf(args) is { } reminder)
        {
            _launchReminderAction = reminder;
            return true;
        }
        if (MailActionOf(args) is { } mail)
        {
            _launchMailAction = mail;
            return true;
        }
        if (InviteActionOf(args) is { } invite)
        {
            _launchInviteAction = invite;
            return true;
        }
        args.Arguments.TryGetValue("action", out var action);
        // A meeting's Prepare button only matters while running; a start from it just opens the app.
        if (action is "calendar" or "prep") return false;
        args.Arguments.TryGetValue("id", out var id);
        _launchRequested = true;
        _launchMessageId = id;
        return false;
    }

    /// <summary>The mail action the app was started with, once.</summary>
    public bool TryTakeLaunchMailAction(out MailAction? action)
    {
        action = _launchMailAction;
        _launchMailAction = null;
        return action is not null;
    }

    /// <summary>The invitation answer the app was started with, once.</summary>
    public bool TryTakeLaunchInviteAction(out InviteAction? action)
    {
        action = _launchInviteAction;
        _launchInviteAction = null;
        return action is not null;
    }

    private static InviteAction? InviteActionOf(AppNotificationActivatedEventArgs args) =>
        args.Arguments.TryGetValue("action", out var action) && action == "invite"
        && args.Arguments.TryGetValue("id", out var id) && !string.IsNullOrEmpty(id)
        && args.Arguments.TryGetValue("answer", out var answer) && Enum.TryParse<MeetingResponse>(answer, out var response)
            ? new InviteAction(id, response)
            : null;

    private static MailAction? MailActionOf(AppNotificationActivatedEventArgs args) =>
        args.Arguments.TryGetValue("action", out var action) && action is "mail-read" or "mail-delete"
        && args.Arguments.TryGetValue("id", out var id) && !string.IsNullOrEmpty(id)
            ? new MailAction(id, action == "mail-delete")
            : null;

    /// <summary>The reminder action the app was started with, once.</summary>
    public bool TryTakeLaunchReminderAction(out ReminderAction? action)
    {
        action = _launchReminderAction;
        _launchReminderAction = null;
        return action is not null;
    }

    private static ReminderAction? ReminderActionOf(AppNotificationActivatedEventArgs args)
    {
        if (!args.Arguments.TryGetValue("action", out var action) || action is not ("snooze" or "dismiss")
            || !args.Arguments.TryGetValue("id", out var id))
            return null;
        args.Arguments.TryGetValue("ck", out var changeKey);
        var itemId = new EwsItemId(id, string.IsNullOrEmpty(changeKey) ? null : changeKey);
        if (action == "dismiss") return new ReminderAction(itemId, null);
        args.UserInput.TryGetValue("snooze", out var chosen);
        var start = args.Arguments.TryGetValue("start", out var startText) && long.TryParse(startText, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.Now;
        return new ReminderAction(itemId, ReminderTiming.SnoozeDelay(chosen, start, DateTimeOffset.Now));
    }

    /// <summary>The notification the app was started from, once; null id for "several new messages".</summary>
    public bool TryTakeLaunchRequest(out string? messageId)
    {
        messageId = _launchMessageId;
        if (!_launchRequested) return false;
        _launchRequested = false;
        _launchMessageId = null;
        return true;
    }

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) => HandleActivation(args);

    /// <summary>
    /// A click on one of this app's notifications while it runs: raised by the notification manager, or handed over
    /// by a second start (see Program). Called on a background thread.
    /// </summary>
    public void HandleActivation(AppNotificationActivatedEventArgs args)
    {
        if (ReminderActionOf(args) is { } reminder)
        {
            ViewModels.Diagnostics.Log($"Reminder notification: {(reminder.SnoozeFor is null ? "dismiss" : "snooze")}");
            App.MainWindow.DispatcherQueue.TryEnqueue(() => ReminderActionRequested?.Invoke(this, reminder));
            return;
        }
        if (MailActionOf(args) is { } mail)
        {
            ViewModels.Diagnostics.Log($"New mail notification: {(mail.Delete ? "delete" : "mark as read")}");
            App.MainWindow.DispatcherQueue.TryEnqueue(() => MailActionRequested?.Invoke(this, mail));
            return;
        }
        if (InviteActionOf(args) is { } invite)
        {
            ViewModels.Diagnostics.Log($"Invitation notification: {invite.Response}");
            App.MainWindow.DispatcherQueue.TryEnqueue(() => InviteActionRequested?.Invoke(this, invite));
            return;
        }
        args.Arguments.TryGetValue("action", out var action);
        if (action == "calendar")
        {
            App.MainWindow.DispatcherQueue.TryEnqueue(() =>
            {
                App.MainWindow.BringToFront();
                CalendarRequested?.Invoke(this, EventArgs.Empty);
            });
            return;
        }
        if (action == "prep" && args.Arguments.TryGetValue("id", out var eventId)
            && args.Arguments.TryGetValue("start", out var startText) && long.TryParse(startText, CultureInfo.InvariantCulture, out var seconds))
        {
            var start = DateTimeOffset.FromUnixTimeSeconds(seconds);
            App.MainWindow.DispatcherQueue.TryEnqueue(() =>
            {
                App.MainWindow.BringToFront();
                PrepareRequested?.Invoke(this, new MeetingRequest(eventId, start));
            });
            return;
        }

        args.Arguments.TryGetValue("id", out var id);
        App.MainWindow.DispatcherQueue.TryEnqueue(() =>
        {
            App.MainWindow.BringToFront();
            MessageRequested?.Invoke(this, id);
        });
    }
}

/// <summary>A meeting to show, from a reminder's Prepare button.</summary>
public sealed record MeetingRequest(string ItemId, DateTimeOffset Start);
