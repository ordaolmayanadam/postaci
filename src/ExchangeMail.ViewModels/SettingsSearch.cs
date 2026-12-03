using System.Text;

namespace ExchangeMail.ViewModels;

/// <summary>
/// Finding a setting by typing part of its name: every word of the query must appear in the name or the description,
/// ignoring case and Turkish letters (so "gorunum" finds "Görünüm" and "imza" finds "İmza").
/// </summary>
public static class SettingsSearch
{
    public static bool Matches(string query, params string?[] texts)
    {
        var words = Words(query);
        if (words.Length == 0) return false;
        var haystack = string.Join(' ', texts.Where(t => !string.IsNullOrEmpty(t)).Select(t => Fold(t!)));
        return words.All(w => haystack.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>
    /// Where the query's words are in <paramref name="text"/> (a result's name), for marking them: the same folding as
    /// <see cref="Matches"/>, so "yazdir" marks "Yazdır". Sorted, overlaps joined.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> MatchRanges(string query, string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        // One character for one: the positions in the folded text are the positions in the text.
        var folded = FoldChars(text);
        var found = new List<(int Start, int End)>();
        foreach (var word in Words(query))
        {
            for (var at = folded.IndexOf(word, StringComparison.Ordinal); at >= 0; at = folded.IndexOf(word, at + word.Length, StringComparison.Ordinal))
                found.Add((at, at + word.Length));
        }
        var ranges = new List<(int Start, int Length)>();
        foreach (var (start, end) in found.OrderBy(r => r.Start))
        {
            if (ranges.Count > 0 && start <= ranges[^1].Start + ranges[^1].Length)
            {
                var last = ranges[^1];
                ranges[^1] = (last.Start, Math.Max(last.Start + last.Length, end) - last.Start);
            }
            else
            {
                ranges.Add((start, end - start));
            }
        }
        return ranges;
    }

    /// <summary>Lower case without Turkish letters: ç→c, ğ→g, ı/İ/I→i, ö→o, ş→s, ü→u.</summary>
    public static string Fold(string text) => FoldChars(text).Trim();

    private static string[] Words(string query) => Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string FoldChars(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            folded.Append(c switch
            {
                'ç' or 'Ç' => 'c',
                'ğ' or 'Ğ' => 'g',
                'ı' or 'İ' or 'I' => 'i',
                'ö' or 'Ö' => 'o',
                'ş' or 'Ş' => 's',
                'ü' or 'Ü' => 'u',
                _ => char.ToLowerInvariant(c),
            });
        }
        return folded.ToString();
    }
}
