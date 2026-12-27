using System.Globalization;
using ExchangeMail.Core.Localization;

namespace ExchangeMail.ViewModels;

/// <summary>The quick filters under the search box; several can be on at once.</summary>
[Flags]
public enum MailFilter
{
    None = 0,
    Unread = 1,
    Attachments = 2,
    Important = 4,
}

/// <summary>
/// A mail search as Exchange takes it (an AQS string: the words typed plus the quick filters), and the words to mark in
/// the results.
/// </summary>
public static class SearchQuery
{
    private static readonly (MailFilter Filter, string Aqs)[] FilterTerms =
    [
        (MailFilter.Unread, "isread:false"),
        (MailFilter.Attachments, "hasattachment:true"),
        (MailFilter.Important, "importance:high"),
    ];

    /// <summary>What is sent to Exchange; null when there is nothing to search for (the folder is listed).</summary>
    public static string? Build(string? text, MailFilter filters)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(text)) parts.Add(text.Trim());
        parts.AddRange(FilterTerms.Where(f => filters.HasFlag(f.Filter)).Select(f => f.Aqs));
        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    /// <summary>The search for messages from <paramref name="address"/>; null when it is not an e-mail address.</summary>
    public static string? From(string? address) =>
        address?.Trim() is { } a && a.Contains('@') && !a.Any(c => char.IsWhiteSpace(c) || c == '"') ? "from:" + a : null;

    /// <summary>The names of the filters that are on, in the order of the buttons.</summary>
    public static IEnumerable<string> FilterNames(MailFilter filters) => FilterTerms
        .Where(f => filters.HasFlag(f.Filter))
        .Select(f => f.Filter switch
        {
            MailFilter.Unread => Strings.Mail_FilterUnread,
            MailFilter.Attachments => Strings.Mail_FilterAttachments,
            _ => Strings.Mail_FilterImportant,
        });

    /// <summary>
    /// The plain words (and "quoted phrases") of a search, to mark in the results. Property terms (from:ali,
    /// hasattachment:yes), excluded words (-word), the AND/OR/NOT operators and single letters are left out.
    /// </summary>
    public static IReadOnlyList<string> HighlightTerms(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var terms = new List<string>();
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }
            string token;
            if (text[i] == '"')
            {
                var end = text.IndexOf('"', i + 1);
                token = end < 0 ? text[(i + 1)..] : text[(i + 1)..end];
                i = end < 0 ? text.Length : end + 1;
                token = token.Trim();
            }
            else
            {
                var end = i;
                while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
                token = text[i..end];
                i = end;
                // A property term, possibly with a quoted value ("subject:"yıl sonu""): skip its value too.
                if (token.Contains(':'))
                {
                    if (token.EndsWith(":\"", StringComparison.Ordinal) || (token.Count(c => c == '"') % 2 == 1))
                    {
                        var close = text.IndexOf('"', i);
                        i = close < 0 ? text.Length : close + 1;
                    }
                    continue;
                }
                if (token.StartsWith('-') || token is "AND" or "OR" or "NOT") continue;
                token = token.Trim('(', ')', '*', '"');
            }
            if (token.Length >= 2 && !terms.Contains(token, StringComparer.CurrentCultureIgnoreCase)) terms.Add(token);
        }
        return terms;
    }

    /// <summary>
    /// Where <paramref name="terms"/> occur in <paramref name="text"/> at the start of a word (as Exchange matches them:
    /// "rapor" finds "raporu"), ignoring case; overlapping matches are joined. Sorted by start.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> HighlightRanges(string? text, IReadOnlyList<string> terms)
    {
        if (string.IsNullOrEmpty(text) || terms.Count == 0) return [];
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        var found = new List<(int Start, int Length)>();
        foreach (var term in terms)
        {
            var from = 0;
            while (from < text.Length)
            {
                var at = compare.IndexOf(text.AsSpan(from), term, CompareOptions.IgnoreCase, out var length);
                if (at < 0 || length == 0) break;
                at += from;
                if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) found.Add((at, length));
                from = at + length;
            }
        }
        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        var joined = new List<(int Start, int Length)>();
        foreach (var range in found)
        {
            if (joined.Count > 0 && range.Start <= joined[^1].Start + joined[^1].Length)
            {
                var last = joined[^1];
                joined[^1] = (last.Start, Math.Max(last.Start + last.Length, range.Start + range.Length) - last.Start);
            }
            else joined.Add(range);
        }
        return joined;
    }
}
