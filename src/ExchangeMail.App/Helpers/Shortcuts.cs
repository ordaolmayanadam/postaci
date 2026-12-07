namespace ExchangeMail.App.Helpers;

/// <summary>
/// A keyboard shortcut for the list in Settings: what it does and its keys, as one or more alternatives (each a key
/// sequence pressed together); <see cref="Separator"/> is what the list shows between alternatives ("or" by default,
/// "/" for a pair of opposite keys).
/// </summary>
public sealed record Shortcut(string Action, IReadOnlyList<IReadOnlyList<string>> Alternatives, string? Separator = null);

/// <summary>A group of shortcuts in the list ("Mail", "Calendar"…), so a key used in two places says where.</summary>
public sealed record ShortcutGroup(string Name, IReadOnlyList<Shortcut> Shortcuts);

/// <summary>
/// The keyboard shortcuts, for the list in Settings. The shortcuts themselves are KeyboardAccelerators on the
/// buttons and pages; keep this list in step when one is added or changed.
/// </summary>
public static class Shortcuts
{
    private static Shortcut S(string action, params string[][] alternatives) => new(action, alternatives);

    public static IReadOnlyList<ShortcutGroup> Groups =>
    [
        new(Strings.Shortcuts_GroupNavigation,
        [
            S(Strings.Shortcuts_GoToMail, ["Ctrl", "1"]),
            S(Strings.Shortcuts_GoToCalendar, ["Ctrl", "2"]),
            S(Strings.Shortcuts_GoToContacts, ["Ctrl", "3"]),
            S(Strings.Shortcuts_GoToInbox, ["Ctrl", "Shift", "I"]),
            S(Strings.Shortcuts_NextPane, ["F6"]),
            S(Strings.Shortcuts_PreviousPane, ["Shift", "F6"]),
        ]),
        new(Strings.Nav_Mail,
        [
            S(Strings.Mail_New, ["Ctrl", "N"]),
            S(Strings.Mail_Reply, ["Ctrl", "R"]),
            S(Strings.Mail_ReplyAll, ["Ctrl", "Shift", "R"]),
            S(Strings.Mail_Forward, ["Ctrl", "F"]),
            S(Strings.Common_Delete, ["Ctrl", "D"], ["Delete"]),
            S(Strings.Mail_Move, ["Ctrl", "Shift", "V"]),
            S(Strings.Mail_MarkRead, ["Ctrl", "Q"]),
            S(Strings.Mail_MarkUnread, ["Ctrl", "U"]),
            S(Strings.Shortcuts_Print, ["Ctrl", "P"]),
            S(Strings.Shortcuts_Search, ["Ctrl", "E"]),
            S(Strings.Shortcuts_SelectAll, ["Ctrl", "A"]),
            new(Strings.Shortcuts_Conversation, [["→"], ["←"]], "/"),
            S(Strings.Shortcuts_LeaveSelectMode, ["Esc"]),
            S(Strings.Mail_SendReceive, ["F9"]),
            S(Strings.Common_Refresh, ["F5"]),
        ]),
        new(Strings.Shortcuts_GroupCompose,
        [
            S(Strings.Shortcuts_SendDraft, ["Ctrl", "Enter"], ["Ctrl", "S"]),
        ]),
        new(Strings.Nav_Calendar,
        [
            S(Strings.Shortcuts_NewEvent, ["Ctrl", "N"]),
        ]),
        new(Strings.Nav_Settings,
        [
            S(Strings.Shortcuts_SearchSettings, ["Ctrl", "E"]),
        ]),
    ];
}
