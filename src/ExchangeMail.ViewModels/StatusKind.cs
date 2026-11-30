using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>What a calendar block or event means, for picking its color (views decide the color).</summary>
public enum StatusKind { Busy, Tentative, Away, Free, Cancelled }

public static class StatusKinds
{
    /// <summary>
    /// A cancelled event is cancelled whatever its free/busy; working elsewhere and no information read as free.
    /// </summary>
    public static StatusKind Of(FreeBusyStatus status, bool cancelled = false) => cancelled ? StatusKind.Cancelled : status switch
    {
        FreeBusyStatus.Busy => StatusKind.Busy,
        FreeBusyStatus.Tentative => StatusKind.Tentative,
        FreeBusyStatus.OOF => StatusKind.Away,
        _ => StatusKind.Free,
    };
}
