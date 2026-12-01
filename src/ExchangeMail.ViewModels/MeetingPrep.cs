using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>How attendees answered, as the details color it.</summary>
public enum AttendanceKind { Accepted, Tentative, NoResponse, Declined }

/// <summary>One count of the attendance ("5 kabul") and its kind.</summary>
public sealed record AttendancePill(AttendanceKind Kind, string Text)
{
    /// <summary>The App.xaml styles of the pill and its dot.</summary>
    public string PillStyle => $"Attendance{Kind}PillStyle";
    public string DotStyle => $"Attendance{Kind}DotStyle";
}

/// <summary>
/// An attendee in a meeting's details: the name after a dot in the color of their answer, then a faint role
/// ("düzenleyen", "siz") when there is one.
/// </summary>
public sealed record AttendeeMark(string Name, AttendanceKind Kind, string Answer, string Role = "")
{
    public string DotStyle => $"Attendance{Kind}DotStyle";
    public bool HasRole => Role.Length > 0;

    /// <summary>"Elif Kaya, düzenleyen, Kabul edildi": what screen readers say instead of the dot's color.</summary>
    public string AccessibleName => AccessibleText.Join(Name, Role.Length == 0 ? null : Role, Answer.Length == 0 ? null : Answer);

    /// <param name="selfAddress">The signed-in user's address, whose row says "siz".</param>
    public static IReadOnlyList<AttendeeMark> From(IEnumerable<Attendee> attendees, string? selfAddress = null) => attendees.Select(a =>
    {
        var roles = new List<string>();
        if (a.Response == ResponseType.Organizer) roles.Add(Strings.Calendar_OrganizerRole);
        if (!string.IsNullOrEmpty(selfAddress) && string.Equals(a.Mailbox.Address, selfAddress, StringComparison.OrdinalIgnoreCase))
            roles.Add(Strings.Calendar_YouRole);
        var role = string.Join(" · ", roles);
        return a.Response switch
        {
            ResponseType.Accept => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Accepted, Strings.Response_Accepted, role),
            ResponseType.Tentative => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Tentative, Strings.Response_Tentative, role),
            ResponseType.Decline => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Declined, Strings.Response_Declined, role),
            // The organizer goes as accepted; the rest have not answered.
            ResponseType.Organizer => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Accepted, "", role),
            _ => new AttendeeMark(a.Mailbox.Display, AttendanceKind.NoResponse, Strings.Response_NotResponded, role),
        };
    }).ToList();
}

/// <summary>Getting ready for a meeting: how the attendees answered.</summary>
public static class MeetingPrep
{
    private const int MaxNames = 6;

    /// <summary>"5 kabul, 1 belirsiz, 2 yanıt yok, 1 reddetti" (the organizer and zeros left out), or null without attendees.</summary>
    public static string? AttendanceText(IEnumerable<Attendee> attendees)
    {
        var pills = AttendancePills(attendees);
        return pills.Count == 0 ? null : string.Join(", ", pills.Select(p => p.Text));
    }

    /// <summary>The same counts one by one, each with its kind (the details show them as colored pills).</summary>
    public static IReadOnlyList<AttendancePill> AttendancePills(IEnumerable<Attendee> attendees)
    {
        var answers = attendees.Where(a => a.Response != ResponseType.Organizer).Select(a => a.Response).ToList();
        var pills = new List<AttendancePill>();
        void Add(AttendanceKind kind, int count, string format)
        {
            if (count > 0) pills.Add(new AttendancePill(kind, Loc.Format(format, count)));
        }
        Add(AttendanceKind.Accepted, answers.Count(r => r == ResponseType.Accept), Strings.Prep_Accepted);
        Add(AttendanceKind.Tentative, answers.Count(r => r == ResponseType.Tentative), Strings.Prep_Tentative);
        Add(AttendanceKind.NoResponse, answers.Count(IsUnanswered), Strings.Prep_NoResponse);
        Add(AttendanceKind.Declined, answers.Count(r => r == ResponseType.Decline), Strings.Prep_Declined);
        return pills;
    }

    /// <summary>"Reddeden: Burak · Yanıt yok: Mert, Deniz" (at most six names, then "+N"), or null when nobody declined or is silent.</summary>
    public static string? PendingText(IEnumerable<Attendee> attendees)
    {
        var list = attendees.ToList();
        var declined = list.Where(a => a.Response == ResponseType.Decline).Select(a => a.Mailbox.Display).ToList();
        var unanswered = list.Where(a => IsUnanswered(a.Response)).Select(a => a.Mailbox.Display).ToList();
        var budget = MaxNames;
        string Names(List<string> names)
        {
            var shown = names.Take(budget).ToList();
            budget -= shown.Count;
            var text = string.Join(", ", shown);
            return names.Count > shown.Count ? $"{text} +{names.Count - shown.Count}" : text;
        }
        var parts = new List<string>();
        if (declined.Count > 0) parts.Add(Loc.Format(Strings.Prep_DeclinedBy, Names(declined)));
        if (unanswered.Count > 0) parts.Add(Loc.Format(Strings.Prep_NoResponseFrom, Names(unanswered)));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static bool IsUnanswered(ResponseType r) => r is ResponseType.NoResponseReceived or ResponseType.Unknown;
}
