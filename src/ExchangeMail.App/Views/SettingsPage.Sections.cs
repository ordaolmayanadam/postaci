using CommunityToolkit.WinUI.Controls;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace ExchangeMail.App.Views;

/// <summary>
/// A row of the settings search's list: the setting's icon, its name with the searched words marked, where it is
/// ("Posta › Yeni posta") and, for a keyboard shortcut, its keys.
/// </summary>
public sealed class SettingsSearchResult
{
    public string Glyph { get; init; } = "";
    public string Header { get; init; } = "";
    public string Path { get; init; } = "";
    public IReadOnlyList<string> Keys { get; init; } = [];

    /// <summary>The searched words in <see cref="Header"/>, as (start, length) pairs (see Helpers.SearchMarks).</summary>
    public object Marks { get; init; } = Array.Empty<(int, int)>();

    public bool HasPath => Path.Length > 0;
    public bool HasKeys => Keys.Count > 0;

    /// <summary>What a screen reader hears for the row: "Yazdır, Uygulama › Klavye kısayolları, Ctrl+P".</summary>
    public string Spoken => string.Join(", ", new[] { Header, Path, string.Join("+", Keys) }.Where(t => t.Length > 0));

    /// <summary>The setting it opens; null for the "no results" row.</summary>
    internal SettingsPage.SearchEntry? Entry { get; init; }

    public override string ToString() => Spoken;
}

/// <summary>
/// The section list on the left: shows one section's panel at a time, and finds settings by name or description
/// (see <see cref="SettingsSearch"/>), keyboard shortcuts too; choosing a result opens its section and brings the
/// setting into view.
/// </summary>
public sealed partial class SettingsPage
{
    private const int MaxSuggestions = 12;
    private const string FallbackGlyph = "";

    /// <summary>
    /// A setting the search can find: its card (or shortcut row), the expander it sits in (if any), its section, and
    /// what its result row shows.
    /// </summary>
    internal sealed record SearchEntry(
        FrameworkElement Card, SettingsExpander? Parent, ListViewItem Section, string Header, string? Description,
        string Glyph, string Path, IReadOnlyList<string> Keys);

    private List<SearchEntry>? _searchIndex;

    /// <summary>The shortcut list's rows, for the search: found by their action or keys, brought into view when chosen.</summary>
    private readonly List<(Helpers.Shortcut Shortcut, FrameworkElement Row)> _shortcutRows = [];

    private void SetUpSections()
    {
        if (SectionList.SelectedIndex < 0) SectionList.SelectedIndex = 0;
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionList.SelectedItem is not ListViewItem selected) return;
        foreach (var item in SectionList.Items.OfType<ListViewItem>())
        {
            if (FindName((string)item.Tag) is FrameworkElement panel)
                panel.Visibility = item == selected ? Visibility.Visible : Visibility.Collapsed;
        }
        SectionTitle.Text = AutomationProperties.GetName(selected);
        SectionScroller.ChangeView(null, 0, null, disableAnimation: true);
        // Screen readers hear the new section's name.
        FrameworkElementAutomationPeer.FromElement(SectionTitle)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Ctrl+E: to the search box, as Ctrl+E goes to the search on the Mail page (and in Outlook).</summary>
    private void OnSearchAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SettingsSearchBox.Focus(FocusState.Keyboard);
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var query = sender.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            sender.ItemsSource = null;
            return;
        }
        var results = Search(query).Take(MaxSuggestions).Select(e => Result(e, query)).ToList();
        sender.ItemsSource = results.Count > 0 ? results : [new SettingsSearchResult { Header = Strings.Settings_SearchNoResults }];
    }

    private void OnSearchSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        // Keep the typed text; the box would otherwise show the chosen row's text.
        if (args.SelectedItem is not SettingsSearchResult { Entry: not null }) sender.Text = "";
    }

    private void OnSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var entry = args.ChosenSuggestion is SettingsSearchResult chosen ? chosen.Entry
            : args.ChosenSuggestion is null ? Search(args.QueryText).FirstOrDefault() : null;
        if (entry is null) return;
        sender.Text = "";
        sender.ItemsSource = null;
        Show(entry);
    }

    private static SettingsSearchResult Result(SearchEntry entry, string query) => new()
    {
        Glyph = entry.Glyph,
        Header = entry.Header,
        Path = entry.Path,
        Keys = entry.Keys,
        Marks = SettingsSearch.MatchRanges(query, entry.Header),
        Entry = entry,
    };

    private IEnumerable<SearchEntry> Search(string query) =>
        (_searchIndex ??= BuildSearchIndex()).Where(e => SettingsSearch.Matches(query, e.Header, e.Description, string.Join("+", e.Keys)));

    /// <summary>Opens the setting's section (and expander) and brings it into view with the keyboard focus on it.</summary>
    private void Show(SearchEntry entry)
    {
        SectionList.SelectedItem = entry.Section;
        if (entry.Parent is { } parent) parent.IsExpanded = true;
        // After the section's layout, so the card has a place to scroll to.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            entry.Card.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.2, AnimationDesired = true });
            if (entry.Card is Control control) control.Focus(FocusState.Programmatic);
        });
    }

    /// <summary>
    /// Every card with a text title and every keyboard shortcut, in the order of the sections and the page; each with
    /// its icon and where it is: the section, then the group heading or the expander it is in.
    /// </summary>
    private List<SearchEntry> BuildSearchIndex()
    {
        var entries = new List<SearchEntry>();
        foreach (var section in SectionList.Items.OfType<ListViewItem>())
        {
            if (FindName((string)section.Tag) is not Panel panel) continue;
            var (sectionName, sectionGlyph) = SectionLabel(section);
            string? group = null;
            AddChildren(panel);

            void AddChildren(Panel parentPanel)
            {
                foreach (var child in parentPanel.Children)
                {
                    switch (child)
                    {
                        case TextBlock heading when AutomationProperties.GetHeadingLevel(heading) != AutomationHeadingLevel.None:
                            group = heading.Text;
                            break;
                        case SettingsExpander expander when expander.Header is string header && header.Length > 0:
                            var glyph = Glyph(expander.HeaderIcon) ?? sectionGlyph;
                            entries.Add(new SearchEntry(expander, null, section, header, expander.Description as string, glyph, Where(group), []));
                            var inside = $"{sectionName} › {header}";
                            foreach (var item in expander.Items)
                            {
                                if (item is SettingsCard { Header: string title } card && title.Length > 0)
                                    entries.Add(new SearchEntry(card, expander, section, title, card.Description as string, Glyph(card.HeaderIcon) ?? glyph, inside, []));
                            }
                            if (expander == ShortcutsExpander)
                            {
                                foreach (var (shortcut, row) in _shortcutRows)
                                    entries.Add(new SearchEntry(row, expander, section, shortcut.Action, null, glyph, inside, shortcut.Alternatives[0]));
                            }
                            break;
                        case SettingsCard card when card.Header is string title && title.Length > 0:
                            entries.Add(new SearchEntry(card, null, section, title, card.Description as string, Glyph(card.HeaderIcon) ?? sectionGlyph, Where(group), []));
                            break;
                        // A card with its own header layout (the account) says what it is in its accessible name and help.
                        case SettingsCard card when AutomationProperties.GetName(card) is { Length: > 0 } name:
                            entries.Add(new SearchEntry(card, null, section, name, AutomationProperties.GetHelpText(card), Glyph(card.HeaderIcon) ?? sectionGlyph, Where(group), []));
                            break;
                        case Panel nested:
                            AddChildren(nested);
                            break;
                    }
                }
            }

            string Where(string? heading) => heading is null ? sectionName : $"{sectionName} › {heading}";
        }
        return entries;
    }

    /// <summary>The section's name and icon as the list shows them (the short name: "Otomatik yanıtlar").</summary>
    private static (string Name, string Glyph) SectionLabel(ListViewItem section)
    {
        var parts = (section.Content as Panel)?.Children;
        var name = parts?.OfType<TextBlock>().FirstOrDefault()?.Text ?? AutomationProperties.GetName(section);
        return (name, parts?.OfType<FontIcon>().FirstOrDefault()?.Glyph ?? FallbackGlyph);
    }

    private static string? Glyph(object? icon) => (icon as FontIcon)?.Glyph;
}
