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
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return false;
        var haystack = string.Join(' ', texts.Where(t => !string.IsNullOrEmpty(t)).Select(t => Fold(t!)));
        return words.All(w => haystack.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>Lower case without Turkish letters: ç→c, ğ→g, ı/İ/I→i, ö→o, ş→s, ü→u.</summary>
    public static string Fold(string text)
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
        return folded.ToString().Trim();
    }
}
