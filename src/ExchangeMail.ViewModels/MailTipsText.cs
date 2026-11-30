using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// The recipient warnings a new message shows (from Exchange's MailTips): problems first (unknown address, no right
/// to send, full mailbox, too large), then automatic replies, outside recipients, large lists, moderation and the
/// company's own tips. At most <see cref="MaxLines"/> lines, then "+N more".
/// </summary>
public static class MailTipsText
{
    public const int MaxLines = 5;

    /// <summary>Lists at least this large get a warning (Exchange's default "large audience" size).</summary>
    public const int LargeAudience = 25;

    private const int MaxReplyLength = 160;

    public static IReadOnlyList<string> Lines(IReadOnlyList<RecipientMailTips> tips, IReadOnlyList<MailboxAddress> recipients, long messageBytes)
    {
        string Name(string address) =>
            recipients.FirstOrDefault(r => string.Equals(r.Address, address, StringComparison.OrdinalIgnoreCase))?.Name is { Length: > 0 } name ? name : address;

        var lines = new List<(int Rank, string Text)>();
        foreach (var tip in tips)
        {
            var who = Name(tip.Address);
            if (tip.InvalidRecipient) lines.Add((0, Loc.Format(Strings.MailTips_Invalid, who)));
            if (tip.DeliveryRestricted) lines.Add((1, Loc.Format(Strings.MailTips_Restricted, who)));
            if (tip.MailboxFull) lines.Add((2, Loc.Format(Strings.MailTips_MailboxFull, who)));
            if (tip.MaxMessageSize is { } max && max > 0 && messageBytes > max)
                lines.Add((3, Loc.Format(Strings.MailTips_TooLarge, who, MailFormat.FileSize(max))));
            if (tip.OutOfOffice is { } reply) lines.Add((4, AutoReply(who, reply)));
            if (tip.ExternalMemberCount is > 0 and var outside)
                lines.Add((5, tip.TotalMemberCount is > 1
                    ? Loc.Format(Strings.MailTips_ExternalInList, who, outside)
                    : Loc.Format(Strings.MailTips_ExternalOne, who)));
            if (tip.TotalMemberCount is { } total && total >= LargeAudience) lines.Add((6, Loc.Format(Strings.MailTips_LargeAudience, who, total)));
            if (tip.IsModerated) lines.Add((7, Loc.Format(Strings.MailTips_Moderated, who)));
            if (tip.CustomTip is { } custom) lines.Add((8, Loc.Format(Strings.MailTips_Custom, who, MailFormat.HtmlToPlainText(custom).Trim())));
        }

        var ordered = lines.OrderBy(l => l.Rank).Select(l => l.Text).ToList();
        if (ordered.Count <= MaxLines) return ordered;
        return [.. ordered.Take(MaxLines), Loc.Format(Strings.MailTips_More, ordered.Count - MaxLines)];
    }

    private static string AutoReply(string who, AutomaticReply reply)
    {
        var text = string.Join(' ', MailFormat.HtmlToPlainText(reply.Message).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > MaxReplyLength) text = text[..MaxReplyLength].TrimEnd() + "…";
        return reply.End is { } end
            ? Loc.Format(Strings.MailTips_AutoReplyUntil, who, end.ToLocalTime().ToString("d MMMM", System.Globalization.CultureInfo.CurrentCulture), text)
            : Loc.Format(Strings.MailTips_AutoReply, who, text);
    }
}
