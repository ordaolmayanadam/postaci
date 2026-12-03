namespace ExchangeMail.ViewModels;

/// <summary>
/// The emoji box of the new message editor: the emoji most used in work mail, with the ones last picked first.
/// The rest are a Windows + . away (Windows' own panel).
/// </summary>
public static class EmojiChoices
{
    /// <summary>How many of the last picked emoji move to the front.</summary>
    public const int RecentCount = 8;

    public static readonly IReadOnlyList<string> Common =
    [
        "👍", "😊", "🙏", "✅", "😂", "🎉", "👏", "❤️",
        "🙂", "😉", "😅", "🤔", "😍", "😎", "😢", "😮",
        "👌", "🤝", "👋", "💪", "🙌", "👀", "🔥", "⭐",
        "📎", "📅", "📌", "💡", "⚠️", "❌", "☕", "🚀",
    ];

    /// <summary>The box's emoji: the last picked first, then the rest of <see cref="Common"/> in its order.</summary>
    public static IReadOnlyList<string> Ordered(IEnumerable<string> recent) =>
        recent.Where(Common.Contains).Concat(Common).Distinct().ToList();

    /// <summary>The last picked emoji after picking <paramref name="emoji"/>: it first, at most <see cref="RecentCount"/>.</summary>
    public static List<string> Picked(IEnumerable<string> recent, string emoji) =>
        recent.Where(e => e != emoji).Prepend(emoji).Take(RecentCount).ToList();
}
