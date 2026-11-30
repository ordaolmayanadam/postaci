namespace ExchangeMail.ViewModels;

/// <summary>
/// Which of the soft initials colors a person gets (App.xaml AvatarStyle0..5): from the address, ignoring case, so the
/// same person has the same color in every list and card and across runs (string.GetHashCode changes per run).
/// </summary>
public static class AvatarColor
{
    public const int Count = 6;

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
