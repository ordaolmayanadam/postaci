using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>A block of someone's day on the strip: where it starts and ends (0 to 1 of the strip) and what it is.</summary>
public sealed record DayStripBlock(double From, double To, BusyInterval Interval)
{
    public FreeBusyStatus Status => Interval.Status;
}

/// <summary>
/// Today between 8 and 18 as one strip on the person card, from the free/busy the card has read anyway: the blocks, and
/// where now is (null before 8).
/// </summary>
public sealed record DayStrip(IReadOnlyList<DayStripBlock> Blocks, double? Now)
{
    public const int FirstHour = 8;
    public const int LastHour = 18;

    /// <summary>The strip of <paramref name="now"/>'s day; null once it is over.</summary>
    public static DayStrip? Of(IReadOnlyList<BusyInterval> busy, DateTimeOffset now)
    {
        var start = new DateTimeOffset(now.Date.AddHours(FirstHour), now.Offset);
        var length = TimeSpan.FromHours(LastHour - FirstHour);
        if (now >= start + length) return null;
        double Place(DateTimeOffset time) => Math.Clamp((time - start) / length, 0, 1);
        var blocks = busy
            .Where(b => b.Status is not (FreeBusyStatus.Free or FreeBusyStatus.NoData) && b.End > start && b.Start < start + length)
            .OrderBy(b => b.Start)
            .Select(b => new DayStripBlock(Place(b.Start), Place(b.End), b))
            .ToList();
        return new DayStrip(blocks, now < start ? null : Place(now));
    }
}
