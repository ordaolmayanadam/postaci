namespace ExchangeMail.ViewModels;

/// <summary>
/// Which of the soft initials colors a person gets (App.xaml AvatarStyle0..5): from the address, ignoring case, so the
/// same person has the same color in every list and card and across runs (string.GetHashCode changes per run).
/// </summary>
public static class AvatarColor
{
    public const int Count = 6;

    /// <summary>
    /// The light theme's fill and text colors (App.xaml AvatarFill0..5 / AvatarText0..5 in the Light dictionary), for
    /// initials drawn in HTML (a conversation's messages). A dark page adapts them itself (see DarkMessageColors), as
    /// it does a message's own colors.
    /// </summary>
    public static IReadOnlyList<(string Fill, string Text)> LightColors { get; } =
    [
        ("#DBE7F6", "#1D4A85"), ("#DCF1E2", "#1A6634"), ("#FBE6D2", "#874710"),
        ("#ECE1F6", "#682D8C"), ("#F9DEE3", "#982236"), ("#F5ECC8", "#6E5600"),
    ];

    /// <summary>
    /// Initials as WinUI's PersonPicture draws them: the first letters of the first and last words, leaving out what
    /// is in parentheses or brackets ("Emma Clarke (Operations)" → "EC"); one letter for a single word.
    /// </summary>
    public static string Initials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var text = System.Text.RegularExpressions.Regex.Replace(name, @"[\(\[\{<][^\)\]\}>]*[\)\]\}>]", " ");
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetterOrDigit(w[0])).ToList();
        if (words.Count == 0) return "";
        var first = words[0][..1];
        var initials = words.Count > 1 ? first + words[^1][..1] : first;
        return initials.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
    }

    /// <summary>0 to <see cref="Count"/> - 1; an address (or a name when there is none) as the key.</summary>
    public static int Index(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return 0;
        // FNV-1a over the lower-case text: stable, and spreads similar addresses apart.
        var hash = 2166136261u;
        foreach (var c in key.Trim().ToLowerInvariant())
        {
            hash ^= c;
            hash *= 16777619u;
        }
        // The high bits: FNV's low bits follow single characters (the lowest is just their parity), so "% Count"
        // would put most addresses of one company on two colors.
        return (int)(((ulong)hash * Count) >> 32);
    }
}
