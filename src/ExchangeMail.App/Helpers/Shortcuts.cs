namespace ExchangeMail.App.Helpers;

/// <summary>
/// The keyboard shortcuts, for the list in Settings. The shortcuts themselves are KeyboardAccelerators on the
/// buttons and pages; keep this list in step when one is added or changed.
/// </summary>
public static class Shortcuts
{
    public static IReadOnlyList<(string Keys, string Action)> All =>
    [
        ("Ctrl+N", Strings.Mail_New),
        ("Ctrl+R", Strings.Mail_Reply),
        ("Ctrl+Shift+R", Strings.Mail_ReplyAll),
        ("Ctrl+F", Strings.Mail_Forward),
        ("Ctrl+D, Delete", Strings.Common_Delete),
        ("Ctrl+Shift+V", Strings.Mail_Move),
        ("Ctrl+Q", Strings.Mail_MarkRead),
        ("Ctrl+U", Strings.Mail_MarkUnread),
        ("Ctrl+E", Strings.Shortcuts_Search),
        ("Ctrl+A", Strings.Shortcuts_SelectAll),
        ("→ / ←", Strings.Shortcuts_Conversation),
        ("Esc", Strings.Shortcuts_LeaveSelectMode),
        ("Ctrl+Shift+I", Strings.Shortcuts_GoToInbox),
        ("F9", Strings.Mail_SendReceive),
        ("F5", Strings.Common_Refresh),
        ("Ctrl+Enter, Ctrl+S", Strings.Shortcuts_SendDraft),
        ("Ctrl+1", Strings.Shortcuts_GoToMail),
        ("Ctrl+2", Strings.Shortcuts_GoToCalendar),
        ("Ctrl+3", Strings.Shortcuts_GoToContacts),
        ("Ctrl+N", Strings.Shortcuts_NewEvent),
    ];
}
