using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// The mail search: the words typed (<see cref="ActiveQuery"/>), the quick filters, where it looks (the open folder or
/// all folders) and how the list's title sums it up.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Set while the search is reset (another folder): the changes then reload the list only once.</summary>
    private bool _resettingSearch;

    /// <summary>The search in all folders being shown, for its next page.</summary>
    private MergedSearch? _merged;

    /// <summary>Results of the search shown; null while it loads or when not searching.</summary>
    private int? _resultCount;

    [ObservableProperty]
    private MailFilter _filters;

    partial void OnFiltersChanged(MailFilter value)
    {
        OnSearchChanged();
        OnPropertyChanged(nameof(FilterUnread));
        OnPropertyChanged(nameof(FilterAttachments));
        OnPropertyChanged(nameof(FilterImportant));
        if (!_resettingSearch) _ = LoadMessagesAsync(reset: true);
    }

    public bool FilterUnread { get => Filters.HasFlag(MailFilter.Unread); set => SetFilter(MailFilter.Unread, value); }
    public bool FilterAttachments { get => Filters.HasFlag(MailFilter.Attachments); set => SetFilter(MailFilter.Attachments, value); }
    public bool FilterImportant { get => Filters.HasFlag(MailFilter.Important); set => SetFilter(MailFilter.Important, value); }

    private void SetFilter(MailFilter filter, bool on) => Filters = on ? Filters | filter : Filters & ~filter;

    /// <summary>What is sent to Exchange: the words typed and the filters; null when the folder is simply listed.</summary>
    private string? ServerQuery => SearchQuery.Build(ActiveQuery, Filters);

    public bool IsSearchActive => ServerQuery is not null;

    /// <summary>The conversation button does nothing while searching (results are single messages): hidden then.</summary>
    public bool ShowConversationToggle => !IsSearchActive;

    /// <summary>A search looks in all folders (else in the open one); the choice is kept for the next search.</summary>
    [ObservableProperty]
    private bool _searchAllFolders;

    partial void OnSearchAllFoldersChanged(bool value)
    {
        if (!_resettingSearch) _session.Preferences.SearchAllFolders = value;
        OnPropertyChanged(nameof(SearchScopeIndex));
        OnPropertyChanged(nameof(ListTitle));
        if (IsSearchActive && !_resettingSearch) _ = LoadMessagesAsync(reset: true);
    }

    /// <summary><see cref="SearchAllFolders"/> for the scope buttons: 0 the open folder, 1 all folders.</summary>
    public int SearchScopeIndex
    {
        get => SearchAllFolders ? 1 : 0;
        set
        {
            if (value >= 0) SearchAllFolders = value == 1;
        }
    }

    /// <summary>The search in all folders is the one shown.</summary>
    private bool SearchesAllFolders => IsSearchActive && SearchAllFolders;

    /// <summary>The words searched for, in quotes; else the folder's name ("All folders" for filters in all folders).</summary>
    public string ListTitle =>
        !string.IsNullOrWhiteSpace(ActiveQuery) ? $"“{ActiveQuery}”"
        : SearchesAllFolders ? Strings.Mail_AllFolders
        : SelectedFolder?.DisplayName ?? "";

    /// <summary>
    /// After the title while searching: the filters on and the number of results ("· Ekli · 3 sonuç"). No "0 sonuç":
    /// the empty list says so in its middle.
    /// </summary>
    public string ListTitleDetail
    {
        get
        {
            if (!IsSearchActive) return "";
            var parts = SearchQuery.FilterNames(Filters).ToList();
            if (_resultCount is > 0 and var count) parts.Add(Loc.Count(count, Strings.Common_ResultCount_One, Strings.Common_ResultCount));
            return parts.Count == 0 ? "" : "· " + string.Join(" · ", parts);
        }
    }

    /// <summary>The words to mark in the results' rows (none when not searching).</summary>
    public IReadOnlyList<string> HighlightTerms { get; private set; } = [];

    partial void OnActiveQueryChanged(string? value) => OnSearchChanged();

    /// <summary>
    /// Clearing the box (its ✕, or deleting the words) ends the search for words; the filters stay. A new search
    /// needs Enter, as before.
    /// </summary>
    partial void OnSearchTextChanged(string value)
    {
        if (_resettingSearch || !string.IsNullOrEmpty(value) || string.IsNullOrEmpty(ActiveQuery)) return;
        ActiveQuery = null;
        RestoreScope();
        _ = LoadMessagesAsync(reset: true);
    }

    /// <summary>Back to where you chose to search, after <see cref="ShowMessagesFromAsync"/> looked in all folders.</summary>
    private void RestoreScope()
    {
        var resetting = _resettingSearch;
        _resettingSearch = true;
        SearchAllFolders = _session.Preferences.SearchAllFolders;
        _resettingSearch = resetting;
    }

    /// <summary>The folders a person card looks in for the person's latest messages: the inbox, and the open folder.</summary>
    public IReadOnlyList<string> PersonMailFolders =>
        SelectedFolder is { ShowsRecipients: false } folder && folder.WellKnown != WellKnownFolder.Inbox
            ? [EwsClient.InboxFolder, folder.Id]
            : [EwsClient.InboxFolder];

    /// <summary>
    /// The messages from <paramref name="person"/> in all folders (this once: where you search stays your choice), with
    /// <paramref name="itemId"/> selected. A message already in the list is selected there instead.
    /// </summary>
    public async Task ShowMessagesFromAsync(MailboxAddress person, string? itemId = null)
    {
        MessageItemViewModel? Find() => itemId is null ? null : Messages.FirstOrDefault(m => m.ItemIds.Any(i => i.Id == itemId));
        if (Find() is { } listed)
        {
            SelectedMessage = listed;
            return;
        }
        if (SearchQuery.From(person.Address) is not { } query) return;
        ResetSearch();
        _resettingSearch = true;
        SearchAllFolders = true;
        SearchText = query;
        _resettingSearch = false;
        await SearchAsync();
        if (Find() is { } found) SelectedMessage = found;
    }

    private void OnSearchChanged()
    {
        HighlightTerms = SearchQuery.HighlightTerms(ActiveQuery);
        _resultCount = null;
        OnPropertyChanged(nameof(IsSearchActive));
        OnPlaceholderDetailChanged();
        OnPropertyChanged(nameof(ShowConversationToggle));
        OnEmptyListChanged();
        OnPropertyChanged(nameof(HighlightTerms));
        OnTitleChanged();
    }

    private void OnTitleChanged()
    {
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(ListTitleDetail));
    }

    private void SetResultCount(int? count)
    {
        _resultCount = count;
        OnPropertyChanged(nameof(ListTitleDetail));
    }

    /// <summary>Another folder: the words and filters go, without reloading for each.</summary>
    private void ResetSearch()
    {
        _resettingSearch = true;
        try
        {
            SearchText = "";
            ActiveQuery = null;
            Filters = MailFilter.None;
            RestoreScope();
        }
        finally
        {
            _resettingSearch = false;
        }
        OnTitleChanged();
    }

    [RelayCommand]
    private Task SearchAsync()
    {
        ActiveQuery = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim();
        return LoadMessagesAsync(reset: true);
    }

    /// <summary>Ends the search (Esc, going to the inbox): the words and the filters.</summary>
    [RelayCommand]
    private Task ClearSearchAsync()
    {
        var wasActive = IsSearchActive;
        ResetSearch();
        return wasActive ? LoadMessagesAsync(reset: true) : Task.CompletedTask;
    }

    /// <summary>Where a row's message is: the folder of a result in all folders, else the open folder.</summary>
    private FolderViewModel? FolderOf(MessageItemViewModel row) => row.ResultFolder ?? SelectedFolder;

    /// <summary>The folders a search in all folders looks in: not Deleted Items, Junk Email or Outbox.</summary>
    private IEnumerable<FolderViewModel> SearchedFolders()
    {
        int? skipBelow = null;
        foreach (var folder in Folders)
        {
            if (skipBelow is { } depth && folder.Depth > depth) continue;
            skipBelow = null;
            if (folder.WellKnown is WellKnownFolder.DeletedItems or WellKnownFolder.JunkEmail or WellKnownFolder.Outbox)
            {
                skipBelow = folder.Depth;
                continue;
            }
            yield return folder;
        }
    }

    /// <summary>A page of the search in all folders: the first one (<paramref name="reset"/>) or the next.</summary>
    private async Task LoadMergedResultsAsync(bool reset, string query, CancellationToken ct)
    {
        if (reset || _merged is null)
            _merged = new MergedSearch(SearchedFolders().ToList(), (folderId, offset, size, token) => Client.FindItemsAsync(folderId, offset, size, query, token));
        var merged = _merged;
        var page = await merged.NextAsync(PageSize, ct);
        if (ct.IsCancellationRequested || merged != _merged) return;

        if (reset)
        {
            SelectedMessage = null;
            Messages.Clear();
        }
        foreach (var (item, folder) in page)
            Messages.Add(new MessageItemViewModel(item, folder.ShowsRecipients) { ResultFolder = folder });
        HasMore = merged.HasMore;
        StatusText = "";
        SetResultCount(merged.TotalCount);
    }
}
