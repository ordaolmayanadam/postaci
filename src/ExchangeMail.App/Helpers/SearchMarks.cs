using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace ExchangeMail.App.Helpers;

/// <summary>
/// Marks the searched words in a text with a light yellow (dark yellow in the dark theme, with white text: 8:1), as in
/// the message list's search results and the settings search; a high contrast theme gets its own highlight colors.
/// <see cref="RangesProperty"/> sets them from a binding.
/// </summary>
public static class SearchMarks
{
    public static readonly DependencyProperty RangesProperty = DependencyProperty.RegisterAttached(
        "Ranges", typeof(object), typeof(SearchMarks), new PropertyMetadata(null, OnRangesChanged));

    public static object? GetRanges(TextBlock block) => block.GetValue(RangesProperty);

    /// <summary>The marked parts, as (start, length) pairs in the block's text.</summary>
    public static void SetRanges(TextBlock block, object? value) => block.SetValue(RangesProperty, value);

    private static void OnRangesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock block) Apply(block, e.NewValue as IReadOnlyList<(int Start, int Length)> ?? []);
    }

    /// <summary>Sets the marks (or clears them); recycled rows call this every time.</summary>
    public static void Apply(TextBlock block, IReadOnlyList<(int Start, int Length)> ranges)
    {
        block.TextHighlighters.Clear();
        if (ranges.Count == 0) return;
        var dark = Ui.ThemeOf(block) == ElementTheme.Dark;
        var highlighter = Palette.IsHighContrast
            ? new TextHighlighter
            {
                Background = new SolidColorBrush(Palette.SystemColor("SystemColorHighlightColor")),
                Foreground = new SolidColorBrush(Palette.SystemColor("SystemColorHighlightTextColor")),
            }
            : new TextHighlighter
            {
                Background = new SolidColorBrush(dark ? Windows.UI.Color.FromArgb(255, 0x5C, 0x4A, 0x00) : Windows.UI.Color.FromArgb(255, 0xFC, 0xE8, 0xA1)),
                Foreground = new SolidColorBrush(dark ? Microsoft.UI.Colors.White : Windows.UI.Color.FromArgb(255, 0x1B, 0x1B, 0x1B)),
            };
        foreach (var (start, length) in ranges) highlighter.Ranges.Add(new TextRange { StartIndex = start, Length = length });
        block.TextHighlighters.Add(highlighter);
    }
}
