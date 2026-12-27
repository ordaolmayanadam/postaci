namespace ExchangeMail.ViewModels;

/// <summary>
/// Which months the calendar's small month has read. Every day cell asks for its month; each month is read once, and
/// one that could not be read is tried again only after the next reload, not by its other days.
/// </summary>
public sealed class BusyMonths
{
    private readonly HashSet<DateTime> _started = [];
    private readonly HashSet<DateTime> _failed = [];

    /// <summary>True when <paramref name="day"/>'s month is to be read now; <paramref name="month"/> is its first day.</summary>
    public bool TryStart(DateTime day, out DateTime month)
    {
        month = new DateTime(day.Year, day.Month, 1);
        return _started.Add(month);
    }

    /// <summary>The month could not be read.</summary>
    public void Failed(DateTime month) => _failed.Add(month);

    /// <summary>The calendar was loaded again: the months that failed may be tried again.</summary>
    public void Reloaded()
    {
        _started.ExceptWith(_failed);
        _failed.Clear();
    }
}
