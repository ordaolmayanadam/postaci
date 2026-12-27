using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Which months the calendar's small month reads: each once, and one that failed again only after a reload.</summary>
public class BusyMonthsTests
{
    private static readonly DateTime December = new(2026, 12, 1);

    [Fact]
    public void A_month_is_read_once_for_all_its_days()
    {
        var months = new BusyMonths();

        var asked = Enumerable.Range(0, 31).Where(d => months.TryStart(December.AddDays(d), out _)).ToList();

        Assert.Equal([0], asked);
        Assert.True(months.TryStart(new DateTime(2027, 1, 15), out var january));
        Assert.Equal(new DateTime(2027, 1, 1), january);
    }

    [Fact]
    public void A_month_that_failed_is_not_asked_for_again_by_its_other_days()
    {
        // The password was refused: every request fails at once, and each day of the month asked (and logged) again.
        var months = new BusyMonths();
        var asked = 0;
        for (var day = December; day.Month == 12; day = day.AddDays(1))
        {
            if (!months.TryStart(day, out var month)) continue;
            asked++;
            months.Failed(month);
        }

        Assert.Equal(1, asked);
    }

    [Fact]
    public void After_a_reload_only_the_months_that_failed_are_read_again()
    {
        var months = new BusyMonths();
        months.TryStart(December, out var failed);
        months.Failed(failed);
        months.TryStart(December.AddMonths(1), out _);

        months.Reloaded();

        Assert.True(months.TryStart(December.AddDays(3), out _));
        Assert.False(months.TryStart(December.AddMonths(1), out _));
    }
}
