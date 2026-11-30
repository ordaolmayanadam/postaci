using CommunityToolkit.WinUI.Controls;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace ExchangeMail.App.Views;

/// <summary>
/// The section list on the left: shows one section's panel at a time, and finds settings by name or description
/// (see <see cref="SettingsSearch"/>); choosing a result opens its section and brings the setting into view.
/// </summary>
public sealed partial class SettingsPage
{
    private const int MaxSuggestions = 12;

    /// <summary>A setting the search can find: its card, the expander it sits in (if any) and its section.</summary>
    private sealed record SearchEntry(FrameworkElement Card, SettingsExpander? Parent, ListViewItem Section, string Header, string? Description)
    {
        public override string ToString() => $"{Header} · {AutomationProperties.GetName(Section)}";
    }

    private List<SearchEntry>? _searchIndex;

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

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var query = sender.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            sender.ItemsSource = null;
            return;
        }
        var results = Search(query).Take(MaxSuggestions).Cast<object>().ToList();
        sender.ItemsSource = results.Count > 0 ? results : new List<object> { Strings.Settings_SearchNoResults };
    }

    private void OnSearchSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        // Keep the typed text; the box would otherwise show the chosen entry's text.
        if (args.SelectedItem is not SearchEntry) sender.Text = "";
    }

    private void OnSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var entry = args.ChosenSuggestion as SearchEntry ?? (args.ChosenSuggestion is null ? Search(args.QueryText).FirstOrDefault() : null);
        if (entry is null) return;
        sender.Text = "";
        sender.ItemsSource = null;
        Show(entry);
    }

    private IEnumerable<SearchEntry> Search(string query) =>
        (_searchIndex ??= BuildSearchIndex()).Where(e => SettingsSearch.Matches(query, e.Header, e.Description));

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

    /// <summary>Every card with a text title, in the order of the sections and the page.</summary>
    private List<SearchEntry> BuildSearchIndex()
    {
        var entries = new List<SearchEntry>();
        foreach (var section in SectionList.Items.OfType<ListViewItem>())
        {
            if (FindName((string)section.Tag) is not Panel panel) continue;
            foreach (var child in panel.Children) Add(child, null, section);
        }
        return entries;

        void Add(object element, SettingsExpander? parent, ListViewItem section)
        {
            switch (element)
            {
                case SettingsExpander expander:
                    if (expander.Header is string header && header.Length > 0)
                        entries.Add(new SearchEntry(expander, parent, section, header, expander.Description as string));
                    foreach (var item in expander.Items) Add(item, expander, section);
                    break;
                case SettingsCard card when card.Header is string title && title.Length > 0:
                    entries.Add(new SearchEntry(card, parent, section, title, card.Description as string));
                    break;
                case Panel nested:
                    foreach (var child in nested.Children) Add(child, parent, section);
                    break;
            }
        }
    }
}
