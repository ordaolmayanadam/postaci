using CommunityToolkit.Mvvm.ComponentModel;

namespace ExchangeMail.ViewModels;

public enum MarkAsReadMode { WhenSelected, AfterDelay, Never }

public enum AppTheme { System, Light, Dark }

/// <summary>User-adjustable behaviour, stored in preferences.json next to settings.json.</summary>
public sealed partial class UserPreferences : ObservableObject
{
    [ObservableProperty] private MarkAsReadMode _markAsRead = MarkAsReadMode.WhenSelected;
    [ObservableProperty] private int _markAsReadDelaySeconds = 5;
    [ObservableProperty] private int _refreshIntervalSeconds = 60;
    [ObservableProperty] private bool _alwaysShowRemoteImages;
    /// <summary>Plain-text signature from earlier versions; superseded by <see cref="SignatureHtml"/>.</summary>
    [ObservableProperty] private string _signature = "";
    [ObservableProperty] private string _signatureHtml = "";
    [ObservableProperty] private AppTheme _theme = AppTheme.System;
    /// <summary>In dark theme, messages without colors of their own (and the editors) are shown dark too.</summary>
    [ObservableProperty] private bool _darkMessageBodies = true;
    [ObservableProperty] private bool _showNotifications = true;

    /// <summary>Event reminders are shown as notifications (dismiss and snooze reach Exchange).</summary>
    [ObservableProperty] private bool _showReminders = true;

    /// <summary>
    /// Hosts of the organization's own meeting servers ("jitsi.company.example, meet.company.example"), recognized
    /// for "Join meeting" next to the well-known services.
    /// </summary>
    [ObservableProperty] private string _meetingHosts = "";

    /// <summary>Closing the main window hides it to the notification area instead of quitting.</summary>
    [ObservableProperty] private bool _minimizeToTray = true;

    /// <summary>
    /// The tray icon in one color like Windows' own (light on a dark taskbar, dark on a light one) instead of the app's
    /// colored icon.
    /// </summary>
    [ObservableProperty] private bool _monochromeTrayIcon;

    /// <summary>The "still running in the tray" hint was shown once.</summary>
    [ObservableProperty] private bool _trayHintShown;

    /// <summary>Interface font; empty = Windows default (Segoe UI Variable). Applied at startup.</summary>
    [ObservableProperty] private string _uiFontFamily = "";

    /// <summary>Interface text size in percent of the default. Applied at startup.</summary>
    [ObservableProperty] private int _uiTextScale = 100;

    /// <summary>Default font of the reading pane; empty = Segoe UI.</summary>
    [ObservableProperty] private string _readingFontFamily = "";

    /// <summary>Also replace fonts that messages set themselves.</summary>
    [ObservableProperty] private bool _readingFontOverride;

    /// <summary>Reading pane zoom in percent.</summary>
    [ObservableProperty] private int _readingZoom = 100;

    /// <summary>Font of new messages; empty = Segoe UI.</summary>
    [ObservableProperty] private string _composeFontFamily = "";

    [ObservableProperty] private int _composeFontSize = MailFormat.DefaultComposeFontSize;

    /// <summary>Pane widths in pixels set with the column splitters; 0 = the layout's default.</summary>
    [ObservableProperty] private int _mailFolderPaneWidth;
    [ObservableProperty] private int _mailListPaneWidth;
    [ObservableProperty] private int _calendarSidebarWidth;
    [ObservableProperty] private int _calendarDetailPaneWidth;
    [ObservableProperty] private int _contactsListPaneWidth;

    /// <summary>Folder rows with less spacing.</summary>
    [ObservableProperty] private bool _compactFolderList = true;

    /// <summary>Message rows with less spacing and without the preview.</summary>
    [ObservableProperty] private bool _compactMessageList;

    /// <summary>Lines of a message's preview in its row: 1 or 2.</summary>
    [ObservableProperty] private int _previewLines = 2;

    /// <summary>Message rows show the sender's directory photo (or initials).</summary>
    [ObservableProperty] private bool _showSenderPhotos = true;

    /// <summary>The message list groups mail by conversation.</summary>
    [ObservableProperty] private bool _conversationView;

    /// <summary>A mail search looks in all folders rather than the open one (the last choice is kept).</summary>
    [ObservableProperty] private bool _searchAllFolders;

    /// <summary>
    /// Folders mail was last moved to (ids, most recent first), offered at the top of Move. Kept on this computer only,
    /// with the other preferences.
    /// </summary>
    [ObservableProperty] private List<string> _recentMoveFolders = [];

    /// <summary>Folders whose subfolders are hidden in the folder list, by id.</summary>
    [ObservableProperty] private List<string> _collapsedFolders = [];

    /// <summary>The emoji last picked in the editor's emoji box, newest first (see <see cref="EmojiChoices"/>).</summary>
    [ObservableProperty] private List<string> _recentEmojis = [];

    /// <summary>Quiet hours: no new mail notification between <see cref="QuietStart"/> and <see cref="QuietEnd"/> ("HH:mm").</summary>
    [ObservableProperty] private bool _quietHoursEnabled;
    [ObservableProperty] private string _quietStart = "18:00";
    [ObservableProperty] private string _quietEnd = "09:00";

    /// <summary>No new mail notification on Saturday and Sunday.</summary>
    [ObservableProperty] private bool _quietWeekends;

    /// <summary>No new mail notification while the calendar shows the user busy or away.</summary>
    [ObservableProperty] private bool _quietInMeetings;

    /// <summary>High importance mail is notified also during quiet times.</summary>
    [ObservableProperty] private bool _notifyHighImportance = true;

    /// <summary>Before sending, ask when the message promises an attachment ("ekte", "attached") but has none.</summary>
    [ObservableProperty] private bool _attachmentReminder = true;

    /// <summary>Interface language: "tr", "en", or empty to follow Windows. Applied at startup.</summary>
    [ObservableProperty] private string _language = "";

    /// <summary>Name of the color set in use (see Theming/ColorSetLibrary); empty or unknown = "Windows".</summary>
    [ObservableProperty] private string _colorSet = "";

    /// <summary>The signature as HTML, converting a legacy plain-text signature if needed. Empty when none.</summary>
    public string GetSignatureHtml() =>
        !string.IsNullOrWhiteSpace(SignatureHtml) ? SignatureHtml
        : !string.IsNullOrWhiteSpace(Signature) ? MailFormat.PlainTextToHtml(Signature.TrimEnd())
        : "";
}
