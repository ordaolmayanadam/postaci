using System.Text.RegularExpressions;
using ExchangeMail.Core.Ews;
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

/// <summary>An attendee in a meeting's details: the name after a dot in the color of their answer.</summary>
public sealed record AttendeeMark(string Name, AttendanceKind Kind, string Answer)
{
    public string DotStyle => $"Attendance{Kind}DotStyle";

    /// <summary>"Elif Kaya, Kabul edildi": what screen readers say instead of the dot's color.</summary>
    public string AccessibleName => Answer.Length == 0 ? Name : $"{Name}, {Answer}";

    public static IReadOnlyList<AttendeeMark> From(IEnumerable<Attendee> attendees) => attendees.Select(a => a.Response switch
    {
        ResponseType.Accept => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Accepted, Strings.Response_Accepted),
        ResponseType.Tentative => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Tentative, Strings.Response_Tentative),
        ResponseType.Decline => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Declined, Strings.Response_Declined),
        // The organizer goes as accepted; the rest have not answered.
        ResponseType.Organizer => new AttendeeMark(a.Mailbox.Display, AttendanceKind.Accepted, ""),
        _ => new AttendeeMark(a.Mailbox.Display, AttendanceKind.NoResponse, Strings.Response_NotResponded),
    }).ToList();
}

/// <summary>A message related to a meeting, with the folder it was found in (to open it there).</summary>
public sealed record RelatedMessage(MailSummary Mail, WellKnownFolder Folder);

/// <summary>
/// Getting ready for a meeting: how the attendees answered, and the recent messages that belong to it (same subject in
/// the last 30 days, then messages from the attendees in the last 7 days; at most five).
/// </summary>
public static partial class MeetingPrep
{
    public const int MaxRelated = 5;
    private const int MaxNames = 6;
    private static readonly TimeSpan SubjectWindow = TimeSpan.FromDays(30);
    private static readonly TimeSpan PeopleWindow = TimeSpan.FromDays(7);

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

    /// <summary>The subject without reply and forward prefixes (RE:, FW:, YNT:, İLT:, AW:, WG: …).</summary>
    public static string CleanSubject(string subject)
    {
        var s = subject.Trim();
        while (Prefix().Match(s) is { Success: true } m) s = s[m.Length..].TrimStart();
        return s.Trim();
    }

    /// <summary>An AQS search for the subject, or null when nothing is left of it.</summary>
    public static string? SubjectQuery(string subject)
    {
        var clean = CleanSubject(subject).Replace("\"", "", StringComparison.Ordinal);
        clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? null : $"subject:\"{clean}\"";
    }

    /// <summary>An AQS search for messages from any of the addresses, or null without addresses.</summary>
    public static string? PeopleQuery(IReadOnlyList<string> addresses) =>
        addresses.Count == 0 ? null : $"from:({string.Join(" OR ", addresses)})";

    /// <summary>The related messages to show: subject matches first, then the attendees' messages; newest first.</summary>
    public static IReadOnlyList<RelatedMessage> Merge(IEnumerable<RelatedMessage> bySubject, IEnumerable<RelatedMessage> byPeople, DateTimeOffset now)
    {
        var chosen = new List<RelatedMessage>();
        void Take(IEnumerable<RelatedMessage> source, TimeSpan window)
        {
            foreach (var m in source.Where(m => now - m.Mail.Received <= window).OrderByDescending(m => m.Mail.Received))
            {
                if (chosen.Count >= MaxRelated) return;
                if (chosen.All(c => c.Mail.ItemId.Id != m.Mail.ItemId.Id)) chosen.Add(m);
            }
        }
        Take(bySubject, SubjectWindow);
        Take(byPeople, PeopleWindow);
        return chosen.OrderByDescending(m => m.Mail.Received).ToList();
    }

    /// <summary>Searches the inbox and Sent Items for the meeting's related messages.</summary>
    public static async Task<IReadOnlyList<RelatedMessage>> FindRelatedAsync(EwsClient client, CalendarEventDetail detail, string self,
        DateTimeOffset now, CancellationToken ct)
    {
        var folders = await client.GetWellKnownFolderIdsAsync(ct);
        var places = new List<(string Id, WellKnownFolder Kind)>();
        if (folders.TryGetValue("inbox", out var inbox)) places.Add((inbox, WellKnownFolder.Inbox));
        if (folders.TryGetValue("sentitems", out var sent)) places.Add((sent, WellKnownFolder.SentItems));
        var people = detail.RequiredAttendees.Concat(detail.OptionalAttendees).Select(a => a.Mailbox.Address)
            .Append(detail.Event.Organizer?.Address ?? "")
            .Where(a => a.Length > 0 && !string.Equals(a, self, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();

        async Task<List<RelatedMessage>> Search(string? query, bool inboxOnly)
        {
            var found = new List<RelatedMessage>();
            if (query is null) return found;
            foreach (var (id, kind) in places)
            {
                if (inboxOnly && kind != WellKnownFolder.Inbox) continue;
                var page = await client.FindItemsAsync(id, 0, 10, query, ct);
                // The meeting's own invitations and responses are no reading material.
                found.AddRange(page.Items.Where(i => !i.ItemClass.StartsWith("IPM.Schedule", StringComparison.OrdinalIgnoreCase))
                    .Select(i => new RelatedMessage(i, kind)));
            }
            return found;
        }

        var bySubject = await Search(SubjectQuery(detail.Event.Subject), inboxOnly: false);
        var byPeople = await Search(PeopleQuery(people), inboxOnly: true);
        return Merge(bySubject, byPeople, now);
    }

    // İ is the Turkish capital dotted I ("İLT:").
    [GeneratedRegex(@"^(re|fw|fwd|ynt|[i\u0130]lt|aw|wg|sv|vs|tr)\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Prefix();
}
