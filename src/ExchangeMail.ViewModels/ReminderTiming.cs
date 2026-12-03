using ExchangeMail.Core.Localization;

namespace ExchangeMail.ViewModels;

/// <summary>A choice in a reminder's snooze list: what the notification sends back, and what it shows.</summary>
public sealed record SnoozeChoice(string Value, string Label);

/// <summary>
/// A meeting reminder's timing: how long until the meeting starts ("10 dk sonra"), and snoozing until a few minutes
/// before it starts rather than for a fixed time.
/// </summary>
public static class ReminderTiming
{
    private static readonly int[] MinutesBeforeStart = [15, 10, 5, 0];
    private static readonly int[] SnoozeMinutes = [5, 10, 15, 30, 60];
    private const string BeforePrefix = "before:";
    private const string ForPrefix = "for:";

    /// <summary>"10 dk sonra", "Şimdi" (within a minute of the start), "5 dk önce başladı".</summary>
    public static string StartsIn(DateTimeOffset start, DateTimeOffset now)
    {
        var left = start - now;
        if (Math.Abs(left.TotalMinutes) < 1) return Strings.Reminder_Now;
        var length = left > TimeSpan.Zero
            ? CalendarFormat.Duration(now.DateTime, start.DateTime, allDay: false)
            : CalendarFormat.Duration(start.DateTime, now.DateTime, allDay: false);
        return Loc.Format(left > TimeSpan.Zero ? Strings.Reminder_StartsIn : Strings.Reminder_StartedAgo, length);
    }

    /// <summary>
    /// The snooze list: for a meeting still ahead, until 15, 10 or 5 minutes before it starts or until it starts (those
    /// still more than a minute away), 5 minutes before by default; otherwise (a task, a meeting under way) for 5 to
    /// 60 minutes.
    /// </summary>
    public static (IReadOnlyList<SnoozeChoice> Choices, string Selected) SnoozeChoices(DateTimeOffset start, DateTimeOffset now, bool isMeeting)
    {
        if (isMeeting)
        {
            var before = MinutesBeforeStart
                .Where(m => start.AddMinutes(-m) > now.AddMinutes(1))
                .Select(m => new SnoozeChoice(BeforePrefix + m, m == 0 ? Strings.Reminder_SnoozeAtStart : Loc.Format(Strings.Reminder_SnoozeBefore, m)))
                .ToList();
            if (before.Count > 0)
                return (before, before.FirstOrDefault(c => c.Value == BeforePrefix + 5)?.Value ?? before[0].Value);
        }
        var fixedTimes = SnoozeMinutes
            .Select(m => new SnoozeChoice(ForPrefix + m, m == 60 ? Strings.Reminder_SnoozeHour : Loc.Format(Strings.Reminder_SnoozeMinutes, m)))
            .ToList();
        return (fixedTimes, ForPrefix + 5);
    }

    /// <summary>
    /// How long to snooze for the chosen <paramref name="value"/>, worked out when Snooze is clicked: until the
    /// chosen time before the start (at least a minute), or the chosen minutes. A plain number (a notification shown
    /// by an earlier version) is minutes; anything else, 5 minutes.
    /// </summary>
    public static TimeSpan SnoozeDelay(string? value, DateTimeOffset start, DateTimeOffset now)
    {
        if (value is not null && value.StartsWith(BeforePrefix, StringComparison.Ordinal) && int.TryParse(value[BeforePrefix.Length..], out var before))
        {
            var delay = start.AddMinutes(-before) - now;
            return delay < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : delay;
        }
        var minutes = value?.StartsWith(ForPrefix, StringComparison.Ordinal) == true ? value[ForPrefix.Length..] : value;
        return TimeSpan.FromMinutes(int.TryParse(minutes, out var m) && m > 0 ? m : 5);
    }
}
