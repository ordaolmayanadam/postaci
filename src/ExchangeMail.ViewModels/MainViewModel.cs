using System.Collections.ObjectModel;
using System.Globalization;
using Stopwatch = System.Diagnostics.Stopwatch;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private const int PageSize = 50;

    private readonly MailSession _session;
    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _detailCts;
    private int _nextOffset;
    private bool _backgroundRefreshRunning;
    private bool _pollAgain;

    /// <summary>A poll found the list loading and skipped it; it runs again once the list has loaded.</summary>
    private bool _pollAfterLoad;

    /// <summary>Rows selected in the list (Ctrl/Shift-click); <see cref="SelectedMessage"/> is set only when it is one.</summary>
    private IReadOnlyList<MessageItemViewModel> _selection = [];
    private bool _settingSelection;

    public MainViewModel(MailSession session)
    {
        _session = session;
        _isConversationView = session.Preferences.ConversationView;
        _searchAllFolders = session.Preferences.SearchAllFolders;
        MessageGroups = new MessageGroups(Messages);
        Messages.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsListEmpty));
            OnPropertyChanged(nameof(ShowListSkeleton));
            OnPropertyChanged(nameof(ShowPlaceholder));
            OnPlaceholderDetailChanged();
        };
        // A row that went under another heading may have lost its selection in the list; it takes it back from here.
        MessageGroups.RowsMoved += (_, _) =>
        {
            if (!_isReorderingList) OnPropertyChanged(nameof(SelectedItems)); // the reorder says so itself when done
        };
    }

    /// <summary>The list under day headings, as the view shows it; <see cref="Messages"/> stays the flat list.</summary>
    public MessageGroups MessageGroups { get; }

    public string AccountEmail => _session.Account.Email;

    /// <summary>
    /// The account's name in the company directory, over the folders with the address under it; null until it is
    /// known (or when the directory has none), and then the address stands alone.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountTitle), nameof(HasAccountName))]
    private string? _accountName;

    public string AccountTitle => AccountName ?? AccountEmail;
    public bool HasAccountName => AccountName is not null;
    public EwsClient Client => _session.Client;

    public ObservableCollection<FolderViewModel> Folders { get; } = [];

    private FolderViewModel? Inbox => Folders.FirstOrDefault(f => f.WellKnown == WellKnownFolder.Inbox);

    /// <summary>Unread mail in the inbox, for the taskbar badge.</summary>
    public int InboxUnreadCount => Inbox?.UnreadCount ?? 0;

    /// <summary>Ids already seen in the inbox; null until the inbox was first loaded.</summary>
    private HashSet<string>? _knownInboxIds;

    /// <summary>Raised by the background poll for unread mail that arrived in the inbox since the last poll.</summary>
    public event EventHandler<IReadOnlyList<MailSummary>>? NewMailArrived;

    /// <summary>
    /// Item ids of messages that are read now: marked read here, or seen read in the inbox by the background poll
    /// (read in Outlook or on a phone). Their new mail notifications can go.
    /// </summary>
    public event EventHandler<IReadOnlyCollection<string>>? MessagesRead;
    public ObservableCollection<MessageItemViewModel> Messages { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDraftsFolder))]
    [NotifyCanExecuteChangedFor(nameof(EditDraftCommand))]
    private FolderViewModel? _selectedFolder;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RespondToMeetingCommand))]
    [NotifyPropertyChangedFor(nameof(IsMeetingRequest), nameof(IsMeetingCancellation), nameof(IsMeetingReply), nameof(ShowsMeetingBand), nameof(MeetingBandName))]
    private MessageItemViewModel? _selectedMessage;

    public IReadOnlyList<MessageItemViewModel> SelectedItems => _selection;
    public bool HasSelection => _selection.Count > 0;
    public bool IsMultiSelect => _selection.Count > 1;

    /// <summary>Text of the empty reading pane.</summary>
    public string PlaceholderText => IsMultiSelect ? Loc.Format(Strings.Mail_ItemsSelected, _selection.Count) : Strings.Mail_SelectItem;

    /// <summary>Called by the view when the list selection changes.</summary>
    public void SetSelection(IReadOnlyList<MessageItemViewModel> items)
    {
        _settingSelection = true;
        try
        {
            _selection = items.Where(i => !i.IsPlaceholder).ToList(); // stand-ins for loading messages are no choice
            SelectedMessage = _selection.Count == 1 ? _selection[0] : null;
        }
        finally
        {
            _settingSelection = false;
        }
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedItems));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(IsMultiSelect));
        OnPropertyChanged(nameof(PlaceholderText));
        DeleteCommand.NotifyCanExecuteChanged();
        ToggleReadCommand.NotifyCanExecuteChanged();
        MoveToCommand.NotifyCanExecuteChanged();
        OnReadStateChanged();
    }

    /// <summary>The read button marks the selection read (some of it is unread), else unread.</summary>
    public bool ToggleMarksRead => _selection.Any(i => !i.IsRead);

    /// <summary>What the read button does (its name for screen readers).</summary>
    public string ToggleReadLabel => ToggleMarksRead ? Strings.Mail_MarkRead : Strings.Mail_MarkUnread;

    /// <summary>The read button's shortcut: the one that does the same as the button now.</summary>
    public string ToggleReadShortcut => ToggleMarksRead ? "Ctrl+Q" : "Ctrl+U";

    /// <summary>The read button's tooltip: what it does and its shortcut.</summary>
    public string ToggleReadToolTip => $"{ToggleReadLabel} ({ToggleReadShortcut})";

    /// <summary>The selection was marked read or unread (here or in another client): what the read button does changes.</summary>
    private void OnReadStateChanged()
    {
        OnPropertyChanged(nameof(ToggleMarksRead));
        OnPropertyChanged(nameof(ToggleReadLabel));
        OnPropertyChanged(nameof(ToggleReadShortcut));
        OnPropertyChanged(nameof(ToggleReadToolTip));
        MarkReadCommand.NotifyCanExecuteChanged();
        MarkUnreadCommand.NotifyCanExecuteChanged();
        OnPlaceholderDetailChanged();
    }

    /// <summary>The list shows conversations instead of messages (saved in the preferences).</summary>
    [ObservableProperty]
    private bool _isConversationView;

    partial void OnIsConversationViewChanged(bool value)
    {
        _session.Preferences.ConversationView = value;
        _ = LoadMessagesAsync(reset: true);
    }

    /// <summary>
    /// Conversations are listed unless searching (results are messages) or in Drafts/Outbox, whose items are edited
    /// one by one.
    /// </summary>
    private bool UsesConversations =>
        IsConversationView && !IsSearchActive && SelectedFolder?.WellKnown is not (WellKnownFolder.Drafts or WellKnownFolder.Outbox);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent), nameof(ShowPlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(ReplyCommand), nameof(ReplyAllCommand), nameof(ForwardCommand), nameof(RespondToMeetingCommand), nameof(EditDraftCommand))]
    [NotifyPropertyChangedFor(nameof(IsMeetingRequest), nameof(IsMeetingCancellation), nameof(IsMeetingReply), nameof(ShowsMeetingBand), nameof(MeetingBandName))]
    private MessageDetailViewModel? _current;

    /// <summary>The open message is a meeting invitation that can be accepted or declined.</summary>
    public bool IsMeetingRequest => Current is not null && IsInvitation(Current.Detail.ItemClass ?? SelectedMessage?.Summary.ItemClass);

    /// <summary>The open message cancels a meeting: its band says so and offers to take it off the calendar.</summary>
    public bool IsMeetingCancellation => Current is not null && IsCancellation(Current.Detail.ItemClass ?? SelectedMessage?.Summary.ItemClass);

    /// <summary>The open message is an attendee's answer to a meeting you organize: its band says who answered what.</summary>
    public bool IsMeetingReply => Current is not null && MeetingReply.ResponseOf(Current.Detail.ItemClass ?? SelectedMessage?.Summary.ItemClass) is not null;

    /// <summary>
    /// The meeting band shows: for an invitation (with the answers alone if its meeting could not be read), or for a
    /// cancellation or an answer whose meeting was read (without it there is nothing to show: it reads as a message).
    /// </summary>
    public bool ShowsMeetingBand => IsMeetingRequest || (IsMeetingCancellation || IsMeetingReply) && HasInvitation;

    public string MeetingBandName =>
        IsMeetingCancellation ? Strings.Mail_MeetingCancelled : IsMeetingReply ? Strings.Mail_MeetingResponse : Strings.Mail_MeetingInvitation;

    private static bool IsInvitation(string? itemClass) =>
        itemClass?.StartsWith("IPM.Schedule.Meeting.Request", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsCancellation(string? itemClass) =>
        itemClass?.StartsWith("IPM.Schedule.Meeting.Canceled", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>A message whose band shows a meeting (read with it when opened, never kept or read ahead).</summary>
    private static bool IsMeetingMessage(string? itemClass) =>
        IsInvitation(itemClass) || IsCancellation(itemClass) || MeetingReply.ResponseOf(itemClass) is not null;

    /// <summary>
    /// The open meeting message's meeting (when, where, whether the time is free, the answer given), or null: none
    /// open, or its meeting could not be read (an invitation's band then offers the answers alone).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInvitation), nameof(IsInvitationOver), nameof(ShowsMeetingBand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveFromCalendarCommand))]
    private MeetingInvitationViewModel? _invitation;

    public bool HasInvitation => Invitation is not null;
    public bool IsInvitationOver => Invitation is { IsOver: true };

    partial void OnCurrentChanged(MessageDetailViewModel? value)
    {
        if (value is null) Invitation = null;
    }

    /// <param name="from">Who sent it: for an answer, who answered.</param>
    private async Task<MeetingInvitationViewModel?> InvitationAsync(EwsItemId id, string? itemClass, MailboxAddress? from, CancellationToken ct)
    {
        try
        {
            if (await Client.GetMeetingInvitationAsync(id, ct) is not { } meeting) return null;
            var calendar = await Client.FindAppointmentsAsync(meeting.Start, meeting.End, ct);
            var reply = MeetingReply.ResponseOf(itemClass) is { } response ? new MeetingReply(from?.Display ?? "", response) : null;
            return new MeetingInvitationViewModel(meeting, calendar, IsCancellation(itemClass), reply);
        }
        catch (EwsException ex)
        {
            Diagnostics.Log("Reading a meeting invitation's meeting", ex);
            return null;
        }
    }

    public bool HasCurrent => Current is not null;
    /// <summary>"Okumak için bir ileti seçin": nothing open, and something in the list to open (an empty list says so itself).</summary>
    public bool ShowPlaceholder => Current is null && !IsLoadingMessage && !IsListEmpty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    private bool _hasMore;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    [NotifyPropertyChangedFor(nameof(IsListEmpty), nameof(ShowListSkeleton), nameof(ShowPlaceholder))]
    private bool _isLoadingList;

    public bool IsListEmpty => Messages.Count == 0 && !IsLoadingList;

    /// <summary>Placeholder rows while a list loads with nothing to show yet (later loads keep the rows on screen).</summary>
    public bool ShowListSkeleton => Messages.Count == 0 && IsLoadingList;

    /// <summary>
    /// Why the list is empty: offline, nothing found for the words, nothing left by the filters ("Okunmamış ileti
    /// yok"), or the folder is empty ("Silinmiş Öğeler boş").
    /// </summary>
    public string EmptyListText => EmptyKind switch
    {
        ListEmptiness.Offline => Strings.Mail_ListOffline,
        ListEmptiness.NoResults => Strings.Mail_NoSearchResults,
        ListEmptiness.Filtered => Filters switch
        {
            MailFilter.Unread => Strings.Mail_NoUnread,
            MailFilter.Attachments => Strings.Mail_NoAttachments,
            MailFilter.Important => Strings.Mail_NoImportant,
            _ => Strings.Mail_NoFilterMatch,
        },
        _ => SelectedFolder is { } folder ? Loc.Format(Strings.Mail_FolderEmpty, folder.DisplayName) : Strings.Mail_Empty,
    };

    /// <summary>The line under <see cref="EmptyListText"/>: what shows up in the folder, or what to try.</summary>
    public string EmptyListDetail => EmptyKind switch
    {
        ListEmptiness.Offline => "",
        ListEmptiness.NoResults => Strings.Mail_SearchTryOther,
        ListEmptiness.Filtered => Filters == MailFilter.Unread ? Strings.Mail_AllRead : "",
        _ => SelectedFolder?.WellKnown switch
        {
            null => "",
            WellKnownFolder.Inbox => Strings.Mail_EmptyInbox,
            WellKnownFolder.Drafts => Strings.Mail_EmptyDrafts,
            WellKnownFolder.SentItems => Strings.Mail_EmptySent,
            WellKnownFolder.DeletedItems => Strings.Mail_EmptyDeletedItems,
            WellKnownFolder.JunkEmail => Strings.Mail_EmptyJunk,
            WellKnownFolder.Outbox => Strings.Mail_EmptyOutbox,
            _ => Strings.Mail_EmptyFolder,
        },
    };

    public bool HasEmptyListDetail => EmptyListDetail.Length > 0;

    /// <summary>Segoe Fluent glyph above <see cref="EmptyListText"/>: the folder's own, a search, a check (all read), a filter.</summary>
    public string EmptyListGlyph => EmptyKind switch
    {
        ListEmptiness.Offline => "",
        ListEmptiness.NoResults => "",
        ListEmptiness.Filtered => Filters == MailFilter.Unread ? "" : "",
        _ => SelectedFolder?.Glyph ?? "",
    };

    private enum ListEmptiness { Folder, Offline, NoResults, Filtered }

    private ListEmptiness EmptyKind =>
        IsOffline ? ListEmptiness.Offline
        : !string.IsNullOrWhiteSpace(ActiveQuery) ? ListEmptiness.NoResults
        : Filters != MailFilter.None ? ListEmptiness.Filtered
        : ListEmptiness.Folder;

    /// <summary>The filters are why the list is (or may be) empty: "Süzgeci kaldır" shows under the empty state.</summary>
    public bool CanClearFilters => Filters != MailFilter.None;

    public string ClearFiltersText => (Filters & (Filters - 1)) == 0 ? Strings.Mail_ClearFilter : Strings.Mail_ClearFilters;

    [RelayCommand]
    private Task ClearFiltersAsync()
    {
        Filters = MailFilter.None; // reloads the list
        return Task.CompletedTask;
    }

    private void OnEmptyListChanged()
    {
        OnPropertyChanged(nameof(EmptyListText));
        OnPropertyChanged(nameof(EmptyListDetail));
        OnPropertyChanged(nameof(HasEmptyListDetail));
        OnPropertyChanged(nameof(EmptyListGlyph));
        OnPropertyChanged(nameof(CanClearFilters));
        OnPropertyChanged(nameof(ClearFiltersText));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    private bool _isLoadingMessage;

    [ObservableProperty]
    private string _searchText = "";

    /// <summary>The words searched for (Enter in the search box); null when not searching for words.</summary>
    [ObservableProperty]
    private string? _activeQuery;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private string? _errorMessage;

    /// <summary>Asks the user to confirm (title, question, the action's button); supplied by the view.</summary>
    public Func<string, string, string, Task<bool>>? ConfirmAsync { get; set; }

    public event EventHandler<ComposeViewModel>? ComposeRequested;

    /// <summary>An inbox message to show once the folders are loaded (the app was started from its notification).</summary>
    public string? OpenWhenLoaded { get; set; }

    public async Task InitializeAsync()
    {
        _ = LoadAccountNameAsync();
        StartInbox();
        await LoadFoldersAsync();
        SelectedFolder ??= Folders.FirstOrDefault(f => f.WellKnown == WellKnownFolder.Inbox) ?? Folders.FirstOrDefault();
        if (OpenWhenLoaded is { } id)
        {
            OpenWhenLoaded = null;
            await OpenInboxMessageAsync(id);
        }
    }

    private async Task LoadAccountNameAsync()
    {
        try
        {
            var person = await Client.GetDirectoryPersonAsync(AccountEmail);
            var name = person?.DisplayName?.Trim();
            AccountName = string.IsNullOrEmpty(name) || string.Equals(name, AccountEmail, StringComparison.OrdinalIgnoreCase) ? null : name;
        }
        catch (Exception ex) when (ex is EwsException or HttpRequestException or TaskCanceledException)
        {
            // Only the header's first line: the address shows instead.
            Diagnostics.Log("Reading the account's name", ex);
        }
    }

    private async Task LoadFoldersAsync()
    {
        try
        {
            var tree = await Client.GetFolderTreeAsync();
            var selectedId = SelectedFolder?.Id;
            Folders.Clear();
            var collapsed = _session.Preferences.CollapsedFolders.ToHashSet();
            foreach (var f in FolderViewModel.Flatten(tree))
            {
                if (f.HasChildren && collapsed.Contains(f.Id)) f.IsExpanded = false;
                Folders.Add(f);
            }
            ShowFolders();
            if (Inbox is { } inbox)
            {
                inbox.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(FolderViewModel.UnreadCount)) OnPropertyChanged(nameof(InboxUnreadCount));
                };
            }
            OnPropertyChanged(nameof(InboxUnreadCount));
            if (selectedId is not null)
                SelectedFolder = Folders.FirstOrDefault(f => f.Id == selectedId);
            IsOffline = false;
        }
        catch (EwsException ex)
        {
            ShowLoadError(ex, Loc.Format(Strings.Mail_FoldersLoadFailed, ex.Message));
        }
    }

    partial void OnSelectedFolderChanged(FolderViewModel? value)
    {
        ResetSearch();
        OnPlaceholderDetailChanged();
        OnEmptyListChanged();
        _ = LoadMessagesAsync(reset: true);
    }

    /// <summary>"12 konuşma" under the list; nothing when it is empty (the empty state says so).</summary>
    private static string ListCount(int total, string one, string many) => total == 0 ? "" : Loc.Count(total, one, many);

    partial void OnSelectedMessageChanged(MessageItemViewModel? value)
    {
        // Set directly (after a delete, from a notification): the selection becomes that one row.
        if (!_settingSelection)
        {
            _selection = value is null ? [] : [value];
            OnSelectionChanged();
        }
        _ = LoadDetailAsync(value);
    }

    private async Task LoadMessagesAsync(bool reset)
    {
        var folder = SelectedFolder;
        _listCts?.Cancel();
        if (folder is null)
        {
            Messages.Clear();
            return;
        }

        var cts = _listCts = new CancellationTokenSource();
        IsLoadingList = true;
        ErrorMessage = null;
        // A folder opened again shortly after: its list as it was left at once, then brought up to date.
        var kept = reset && !IsSearchActive && ShowKeptList(folder);
        try
        {
            if (kept)
            {
                await UpdateKeptListAsync(folder, cts.Token);
                IsOffline = false;
                return;
            }
            if (UsesConversations)
            {
                await LoadConversationsAsync(folder, reset, cts.Token);
                IsOffline = false;
                return;
            }
            var query = ServerQuery;
            if (query is not null && SearchAllFolders)
            {
                await LoadMergedResultsAsync(reset, query, cts.Token);
                return;
            }
            _merged = null;

            var page = await (TakeStart(ref _inboxItemsStart, folder, reset)
                ?? Client.FindItemsAsync(folder.Id, reset ? 0 : _nextOffset, PageSize, query, cts.Token));
            if (cts.IsCancellationRequested) return;
            IsOffline = false;

            if (reset)
            {
                SelectedMessage = null;
                Messages.Clear();
            }
            foreach (var item in page.Items) Messages.Add(new MessageItemViewModel(item, folder.ShowsRecipients));
            if (reset && folder.WellKnown == WellKnownFolder.Inbox && !IsSearchActive)
                _knownInboxIds ??= page.Items.Select(i => i.ItemId.Id).ToHashSet();
            _nextOffset = page.NextOffset;
            HasMore = !page.IsLastPage;
            // While searching the count is in the title.
            StatusText = IsSearchActive ? "" : ListCount(page.TotalCount, Strings.Mail_ItemCount_One, Strings.Mail_ItemCount);
            SetResultCount(IsSearchActive ? page.TotalCount : null);
        }
        catch (OperationCanceledException)
        {
        }
        catch (EwsException ex) when (!cts.IsCancellationRequested)
        {
            // Without a connection, another folder's rows must not stay under this folder's name.
            if (ex is EwsConnectionException && reset && !kept)
            {
                SelectedMessage = null;
                Messages.Clear();
                HasMore = false;
                StatusText = "";
            }
            ShowLoadError(ex);
        }
        catch (EwsException)
        {
        }
        finally
        {
            if (_listCts == cts)
            {
                IsLoadingList = false;
                if (_pollAfterLoad)
                {
                    _pollAfterLoad = false;
                    _ = BackgroundRefreshAsync();
                }
            }
        }
    }

    private async Task LoadConversationsAsync(FolderViewModel folder, bool reset, CancellationToken ct)
    {
        var page = await (TakeStart(ref _inboxThreadsStart, folder, reset)
            ?? Client.FindConversationsAsync(folder.Id, reset ? 0 : _nextOffset, PageSize, ct));
        var (newest, counts) = await RowDetailsAsync(page.Items, ct);
        if (ct.IsCancellationRequested) return;
        if (reset)
        {
            SelectedMessage = null;
            Messages.Clear();
        }
        var rows = page.Items.Select(c => ConversationRow(c, folder, newest, counts)).ToList();
        foreach (var row in rows) Messages.Add(row);
        PrefetchThreads(rows, ct);
        // What is already in the inbox is not new mail; the conversations list every item they have here.
        if (reset && folder.WellKnown == WellKnownFolder.Inbox)
            _knownInboxIds ??= page.Items.SelectMany(c => c.ItemIds).Select(i => i.Id).ToHashSet();
        _nextOffset = page.NextOffset;
        HasMore = !page.IsLastPage;
        StatusText = ListCount(page.TotalCount, Strings.Mail_ConversationCount_One, Strings.Mail_ConversationCount);
    }

    private static MessageItemViewModel ConversationRow(
        ConversationSummary c, FolderViewModel folder, Dictionary<string, MailSummary> newest, IReadOnlyDictionary<string, int> counts) =>
        MessageItemViewModel.ForConversation(c, folder.ShowsRecipients, newest.GetValueOrDefault(c.ConversationId),
            counts.TryGetValue(c.ConversationId, out var count) ? count : null);

    /// <summary>What conversation rows show beyond FindConversation: newest messages and real message counts.</summary>
    private async Task<(Dictionary<string, MailSummary> Newest, IReadOnlyDictionary<string, int> Counts)> RowDetailsAsync(
        IReadOnlyList<ConversationSummary> conversations, CancellationToken ct)
    {
        var newest = NewestMessagesAsync(conversations, ct);
        var counts = MessageCountsAsync(conversations, ct);
        return (await newest, await counts);
    }

    /// <summary>
    /// Message counts of the conversations the server reports more than one item for. Its count includes every copy,
    /// so a message sent to oneself (in Sent Items and the Inbox) would look like a two-message conversation. Only ids
    /// are asked for, which keeps the list's wait short; the messages follow in the background (<see cref="PrefetchThreads"/>).
    /// On failure the server's counts are used.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, int>> MessageCountsAsync(IReadOnlyList<ConversationSummary> conversations, CancellationToken ct)
    {
        var ids = conversations.Where(c => c.GlobalMessageCount > 1).Select(c => c.ConversationId).ToList();
        if (ids.Count == 0) return new Dictionary<string, int>();
        try
        {
            return await Client.CountConversationMessagesAsync(ids, ct);
        }
        catch (EwsException)
        {
            return new Dictionary<string, int>();
        }
    }

    /// <summary>
    /// Conversations whose messages are on their way in the background, by <see cref="ThreadKey"/>: opening one of them
    /// waits for that answer instead of asking again.
    /// </summary>
    private readonly Dictionary<string, Task> _threadsComing = [];

    /// <summary>
    /// Once listed rows are on screen, asks for the messages of those that can be opened, all in one request, and
    /// keeps them: opening one then needs no wait. Failure only means opening asks for itself.
    /// </summary>
    private void PrefetchThreads(IEnumerable<MessageItemViewModel> rows, CancellationToken ct)
    {
        var folderId = SelectedFolder?.Id;
        var wanted = rows.Where(r => r is { CanExpand: true, Conversation: { } c } && KnownThread(c) is null)
            .Select(r => r.Conversation!).ToList();
        if (wanted.Count == 0) return;
        var task = FetchAsync();
        if (task.IsCompleted) return;
        foreach (var c in wanted) _threadsComing[ThreadKey(folderId, c)] = task;
        _ = ForgetWhenDoneAsync();

        async Task ForgetWhenDoneAsync()
        {
            await task;
            foreach (var c in wanted)
            {
                var key = ThreadKey(folderId, c);
                if (_threadsComing.TryGetValue(key, out var coming) && coming == task) _threadsComing.Remove(key);
            }
        }

        async Task FetchAsync()
        {
            try
            {
                var lists = await Client.GetConversationsMessagesAsync(wanted.Select(c => c.ConversationId).ToList(), folderId, ct);
                foreach (var c in wanted)
                    if (lists.TryGetValue(c.ConversationId, out var messages)) Remember(folderId, c, messages);
            }
            catch (Exception ex) when (ex is EwsException or OperationCanceledException)
            {
                // opening asks for itself
            }
        }
    }

    /// <summary>
    /// The newest message of each conversation in this folder, for the row's preview and sender. FindConversation does
    /// not return previews, so the conversations' items are looked up in one batch; on failure rows just lack previews.
    /// </summary>
    private async Task<Dictionary<string, MailSummary>> NewestMessagesAsync(IReadOnlyList<ConversationSummary> conversations, CancellationToken ct)
    {
        var owner = new Dictionary<string, string>();
        foreach (var c in conversations)
            foreach (var id in c.ItemIds) owner.TryAdd(id.Id, c.ConversationId);
        if (owner.Count == 0) return [];
        try
        {
            var summaries = await Client.GetItemSummariesAsync(conversations.SelectMany(c => c.ItemIds).ToList(), ct);
            return summaries
                .Where(s => owner.ContainsKey(s.ItemId.Id))
                .GroupBy(s => owner[s.ItemId.Id])
                .ToDictionary(g => g.Key, g => g.MaxBy(s => s.Received)!);
        }
        catch (EwsException)
        {
            return [];
        }
    }

    /// <summary>Opens or closes a conversation in the list: its messages appear indented under it.</summary>
    // Concurrent: a conversation still loading its messages can be closed again.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleConversationAsync(MessageItemViewModel? row)
    {
        if (row is not { CanExpand: true, Conversation: { } conversation }) return;
        if (row.IsExpanded)
        {
            Collapse(row);
            return;
        }
        // Opened before, or just read in the reading pane, with nothing new since: its messages open at once.
        if (KnownThread(conversation) is { } known)
        {
            ShowThread(row, known);
            return;
        }

        // Otherwise the conversation opens now with faint stand-in rows (as many as it has messages, up to five) that
        // its messages replace when they arrive. They are listed without their text, which the rows don't show.
        var index = Messages.IndexOf(row);
        var placeholders = Enumerable.Range(0, Math.Clamp(row.MessageCount, 1, MaxPlaceholders))
            .Select(_ => MessageItemViewModel.ForPlaceholder(row)).ToList();
        foreach (var placeholder in placeholders) Messages.Insert(++index, placeholder);
        row.IsExpanded = true;
        try
        {
            // Asked for already with the rest of the page: that answer, rather than a second request.
            if (_threadsComing.TryGetValue(ThreadKey(SelectedFolder?.Id, conversation), out var coming)) await coming;
            var thread = KnownThread(conversation)
                ?? Remember(conversation, await Client.GetConversationItemsAsync(conversation.ConversationId, SelectedFolder?.Id, withBodies: false));
            foreach (var placeholder in placeholders) Messages.Remove(placeholder);
            if (row.IsExpanded && Messages.Contains(row)) ShowThread(row, thread); // not closed or gone meanwhile
        }
        catch (EwsException ex)
        {
            foreach (var placeholder in placeholders) Messages.Remove(placeholder);
            row.IsExpanded = false;
            ShowLoadError(ex, Loc.Format(Strings.Mail_OpenFailed, ex.Message));
        }
    }

    private const int MaxPlaceholders = 5;

    /// <summary>Lists a conversation's messages under its row and marks it open.</summary>
    private void ShowThread(MessageItemViewModel row, IReadOnlyList<ThreadMessage> thread)
    {
        var index = Messages.IndexOf(row);
        if (index < 0) return;
        row.IsExpanded = true;
        if (Messages.Any(m => m.Parent == row && !m.IsPlaceholder)) return; // already listed (by the background check)
        foreach (var message in thread) Messages.Insert(++index, MessageItemViewModel.ForThreadMessage(message, row));
    }

    /// <summary>
    /// Conversations' messages as last listed here (opened in the list or read in the reading pane), by folder and
    /// conversation, with the conversation's newest delivery then: opening one again uses them while nothing has
    /// arrived since. A change of read state here is applied to them too.
    /// </summary>
    private readonly Dictionary<string, (DateTimeOffset LastDelivery, IReadOnlyList<ThreadMessage> Messages, long Used)> _threads = [];
    private const int KnownThreadsKept = 500;
    private long _threadUse;

    private static string ThreadKey(string? folderId, ConversationSummary c) => $"{folderId}|{c.ConversationId}";

    private IReadOnlyList<ThreadMessage>? KnownThread(ConversationSummary c)
    {
        var key = ThreadKey(SelectedFolder?.Id, c);
        if (!_threads.TryGetValue(key, out var known) || known.LastDelivery != c.LastDelivery) return null;
        _threads[key] = known with { Used = ++_threadUse };
        return known.Messages;
    }

    private IReadOnlyList<ThreadMessage> Remember(ConversationSummary c, IReadOnlyList<ThreadMessage> messages) =>
        Remember(SelectedFolder?.Id, c, messages);

    private IReadOnlyList<ThreadMessage> Remember(string? folderId, ConversationSummary c, IReadOnlyList<ThreadMessage> messages)
    {
        // Full: the quarter used longest ago makes room (the page on screen, just listed, stays).
        if (_threads.Count >= KnownThreadsKept)
            foreach (var old in _threads.OrderBy(t => t.Value.Used).Take(KnownThreadsKept / 4).Select(t => t.Key).ToList())
                _threads.Remove(old);
        _threads[ThreadKey(folderId, c)] = (c.LastDelivery, messages, ++_threadUse);
        return messages;
    }

    /// <summary>Kept conversations' messages take the read state just set here.</summary>
    private void SetKnownThreadsRead(IReadOnlyCollection<string> itemIds, bool isRead)
    {
        _reading.SetRead(itemIds, isRead);
        foreach (var (key, known) in _threads.Where(t => t.Value.Messages.Any(m => itemIds.Contains(m.ItemId.Id))).ToList())
            _threads[key] = known with { Messages = known.Messages.Select(m => itemIds.Contains(m.ItemId.Id) ? m with { IsRead = isRead } : m).ToList() };
    }

    private void Collapse(MessageItemViewModel row)
    {
        foreach (var child in Messages.Where(m => m.Parent == row).ToList()) Messages.Remove(child);
        row.IsExpanded = false;
    }

    /// <summary>
    /// For a conversation: all its messages (including sent replies) for the reading pane, and the message replies go
    /// to — the newest one from someone else, as in Outlook, or simply the newest when every message is ours.
    /// </summary>
    private async Task<(EwsItemId Id, IReadOnlyList<ThreadMessage>? Thread)> ResolveConversationAsync(MessageItemViewModel item, CancellationToken ct)
    {
        if (item is not { Conversation: { } conversation, MessageCount: > 1 }) return (item.Id, null);
        var thread = Remember(conversation, await Client.GetConversationItemsAsync(conversation.ConversationId, SelectedFolder?.Id, ct));
        if (thread.Count <= 1) return (item.Id, null);
        var self = _session.Account.Email;
        var target = thread.FirstOrDefault(m => !string.Equals(m.From?.Address, self, StringComparison.OrdinalIgnoreCase)) ?? thread[0];
        return (target.ItemId, thread);
    }

    /// <param name="again">The shown conversation is read again because new messages arrived in it: no loading
    /// indicator, images stay shown if they were, and on failure what is shown stays.</param>
    private async Task LoadDetailAsync(MessageItemViewModel? item, bool again = false)
    {
        _detailCts?.Cancel();
        if (item is null)
        {
            Current = null;
            return;
        }

        var cts = _detailCts = new CancellationTokenSource();
        var ct = cts.Token;
        var showImages = again && Current?.AllowRemoteContent == true;
        var steps = new OpenSteps(item.CanExpand ? "conversation" : "message", _backgroundRefreshRunning);
        try
        {
            var preferences = _session.Preferences;
            var allowImages = preferences.AlwaysShowRemoteImages || showImages;
            // Read before (or being read ahead right now): shown without asking the server, and without a loading ring.
            var kept = !again && ReadingKey(item) is { } key ? _reading.Get(key) ?? await ComingAsync(key) : null;
            steps.Done("reading ahead");
            if (kept is null && !again) IsLoadingMessage = true;

            MessageDetailViewModel detail;
            Task marking;
            MeetingInvitationViewModel? meeting = null;
            if (kept is not null)
            {
                marking = MarkWhenSelected(item, ct);
                detail = new MessageDetailViewModel(kept.Detail, allowImages, kept.Thread);
                detail.ApplyInlineImages(kept.InlineImages);
            }
            else
            {
                // A conversation's messages are read first, so the ones still unread show open (MailFormat.BuildThreadHtml).
                var (id, thread) = await ResolveConversationAsync(item, ct);
                steps.Done("conversation");
                marking = MarkWhenSelected(item, ct);

                // An invitation's meeting is read alongside the message when the row already says it is one.
                var invitation = IsMeetingMessage(item.Summary.ItemClass) ? InvitationAsync(id, item.Summary.ItemClass, item.Summary.From, ct) : null;
                detail = new MessageDetailViewModel(await Client.GetItemAsync(id, ct), allowImages, thread);
                steps.Done("message");
                await detail.LoadInlineImagesAsync(Client, ct);
                steps.Done("images");
                if (invitation is null && IsMeetingMessage(detail.Detail.ItemClass)) invitation = InvitationAsync(id, detail.Detail.ItemClass, detail.Detail.From, ct);
                meeting = invitation is null ? null : await invitation;
                steps.Done("meeting");
                // Kept under the key it has now: marking it read may have changed it meanwhile.
                if (invitation is null && ReadingKey(item) is { } now) _reading.Put(now, new(detail.Detail, thread, detail.InlineImages.ToList()));
            }
            if (ct.IsCancellationRequested) return;
            // Before the message, so its band shows complete rather than filling in.
            Invitation = meeting;
            Current = detail;
            IsOffline = false;
            if (!again && steps.Took >= SlowOpenLogged) Diagnostics.Log(steps.Report("took"));
            if (!again) ReadAhead(item);
            await marking;

            if (!item.IsRead && preferences.MarkAsRead == MarkAsReadMode.AfterDelay)
                _ = MarkReadAfterDelayAsync(item, TimeSpan.FromSeconds(Math.Max(1, preferences.MarkAsReadDelaySeconds)), ct);
        }
        catch (OperationCanceledException)
        {
            // Another one was opened meanwhile, often because this one had not come yet.
            if (!again && steps.Took >= SlowOpenLogged) Diagnostics.Log(steps.Report("was left after"));
        }
        catch (EwsException ex) when (again)
        {
            Diagnostics.Log("Reading the shown conversation again", ex); // the next new message tries again
        }
        catch (EwsException ex)
        {
            if (!ct.IsCancellationRequested)
            {
                Current = null;
                ShowLoadError(ex, Loc.Format(Strings.Mail_OpenFailed, ex.Message));
            }
        }
        finally
        {
            if (_detailCts == cts) IsLoadingMessage = false;
        }
    }

    /// <summary>Opening a message that took at least this long is written to the log, step by step.</summary>
    public TimeSpan SlowOpenLogged { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How long each step of opening a message took, for the log: no subject or address.</summary>
    private sealed class OpenSteps(string kind, bool checking)
    {
        private readonly long _started = Stopwatch.GetTimestamp();
        private readonly List<string> _done = [];
        private long _last = Stopwatch.GetTimestamp();

        public TimeSpan Took => Stopwatch.GetElapsedTime(_started);

        public void Done(string step)
        {
            var now = Stopwatch.GetTimestamp();
            _done.Add($"{step} {Seconds(Stopwatch.GetElapsedTime(_last, now))}");
            _last = now;
        }

        public string Report(string how) =>
            $"Opening a {kind} {how} {Seconds(Took)}{(checking ? " (a check for new mail was under way)" : "")}: {string.Join(", ", _done)}";

        private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.0 s", CultureInfo.InvariantCulture);
    }

    /// <summary>Messages read lately, shown again without asking the server (only in memory).</summary>
    private readonly ReadingCache _reading = new();

    /// <summary>Messages being read ahead, by <see cref="ReadingKey"/>: opening one waits for that answer instead of asking again.</summary>
    private readonly Dictionary<string, Task<ReadingCache.Entry?>> _readingComing = [];

    private CancellationTokenSource? _readAheadCts;

    /// <summary>
    /// What the reading pane shows for a row, as kept in <see cref="_reading"/>: a single message by its id and change
    /// key (a change on the server gives it a new one), a conversation by its newest delivery (a new message arrived).
    /// Null for meeting invitations and cancellations: their calendar can change without them changing.
    /// </summary>
    private string? ReadingKey(MessageItemViewModel item) =>
        item.IsPlaceholder || IsMeetingMessage(item.Summary.ItemClass) ? null
        : item is { Conversation: { } c, MessageCount: > 1 } ? $"c|{SelectedFolder?.Id}|{c.ConversationId}|{c.LastDelivery.UtcTicks}"
        : $"m|{item.Id.Id}|{item.Id.ChangeKey}";

    private async Task<ReadingCache.Entry?> ComingAsync(string key) =>
        _readingComing.TryGetValue(key, out var coming) ? await coming : null;

    /// <summary>Marks the row read as it is shown, when that is the setting. Its failure shows by itself.</summary>
    private Task MarkWhenSelected(MessageItemViewModel item, CancellationToken ct) =>
        !item.IsRead && _session.Preferences.MarkAsRead == MarkAsReadMode.WhenSelected
            ? Ignore(TryMarkReadAsync(item, ct))
            : Task.CompletedTask;

    /// <summary>
    /// The messages under and above the one just shown are read in the background, without marking them read: moving
    /// to either then shows it at once. Another message shown stops them.
    /// </summary>
    private void ReadAhead(MessageItemViewModel shown)
    {
        _readAheadCts?.Cancel();
        var index = Messages.IndexOf(shown);
        if (index < 0) return;
        var cts = _readAheadCts = new CancellationTokenSource();
        // The one below first: reading usually goes down the list.
        foreach (var neighbour in new[] { index + 1, index - 1 })
            if (neighbour >= 0 && neighbour < Messages.Count) ReadAhead(Messages[neighbour], cts.Token);
    }

    private void ReadAhead(MessageItemViewModel row, CancellationToken ct)
    {
        if (ReadingKey(row) is not { } key || _reading.Contains(key) || _readingComing.ContainsKey(key)) return;
        var task = ReadAheadAsync(row, ct);
        if (task.IsCompleted) return;
        _readingComing[key] = task;
        _ = ForgetWhenDoneAsync();

        async Task ForgetWhenDoneAsync()
        {
            await task;
            if (_readingComing.TryGetValue(key, out var coming) && coming == task) _readingComing.Remove(key);
        }
    }

    private async Task<ReadingCache.Entry?> ReadAheadAsync(MessageItemViewModel item, CancellationToken ct)
    {
        try
        {
            var (id, thread) = await ResolveConversationAsync(item, ct);
            var detail = await Client.GetItemAsync(id, ct);
            if (IsMeetingMessage(detail.ItemClass)) return null; // its meeting is read when it is opened
            var shown = new MessageDetailViewModel(detail, thread: thread);
            await shown.LoadInlineImagesAsync(Client, ct);
            var entry = new ReadingCache.Entry(detail, thread, shown.InlineImages.ToList());
            if (ReadingKey(item) is { } key) _reading.Put(key, entry);
            return entry;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            // Only a head start: opening the message asks for itself and shows what goes wrong.
            Diagnostics.Log("Reading the next message ahead", ex);
            return null;
        }
    }

    private static async Task Ignore(Task task)
    {
        try { await task; }
        catch (OperationCanceledException) { }
    }

    private async Task TryMarkReadAsync(MessageItemViewModel item, CancellationToken ct)
    {
        try
        {
            await SetReadAsync(item, true, ct);
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Mail_MarkReadFailed, ex.Message); // the message is still shown
        }
    }

    private async Task MarkReadAfterDelayAsync(MessageItemViewModel item, TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, ct);
            if (SelectedMessage == item && !item.IsRead) await TryMarkReadAsync(item, ct);
        }
        catch (OperationCanceledException)
        {
            // another message was selected before the delay elapsed
        }
    }

    private Task SetReadAsync(MessageItemViewModel item, bool isRead, CancellationToken ct = default) => SetReadAsync([item], isRead, ct);

    /// <summary>Marks rows read or unread with one request; conversations cover all their items in this folder.</summary>
    private async Task SetReadAsync(IReadOnlyList<MessageItemViewModel> items, bool isRead, CancellationToken ct = default)
    {
        var ids = await Client.SetReadStateAsync(items.SelectMany(i => i.ItemIds).ToList(), isRead, ct);
        SetKnownThreadsRead(items.SelectMany(i => i.ItemIds).Select(i => i.Id).ToHashSet(), isRead);
        var index = 0;
        foreach (var item in items)
        {
            // New change keys come back in request order; only single messages keep theirs.
            if (item.Conversation is null && index < ids.Count)
            {
                var kept = ReadingKey(item);
                item.Id = ids[index];
                // The read state is no change to what the reading pane shows: the kept copy stays usable.
                if (kept is not null && ReadingKey(item) is { } now) _reading.Rekey(kept, now);
            }
            index += item.ItemIds.Count;

            var before = item.UnreadItems;
            item.SetRead(isRead);
            if (FolderOf(item) is { } folder) folder.UnreadCount = Math.Max(0, folder.UnreadCount + item.UnreadItems - before);
        }
        if (isRead) MessagesRead?.Invoke(this, items.SelectMany(i => i.ItemIds).Select(i => i.Id).ToList());
        OnReadStateChanged();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadFoldersAsync();
        await LoadMessagesAsync(reset: true);
    }

    private bool CanLoadMore() => HasMore && !IsLoadingList;

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    private Task LoadMoreAsync() => LoadMessagesAsync(reset: false);

    [RelayCommand]
    private void NewMail() => RequestCompose(new ComposeViewModel(_session, ComposeMode.New, null));

    /// <summary>
    /// The company directory photo of <paramref name="address"/>, or null (external sender, no photo, error). Each
    /// address is looked up once per session (shared with the contacts page).
    /// </summary>
    public Task<byte[]?> GetPhotoAsync(string address) => _session.Photos.GetAsync(address);

    /// <summary>You, as the company directory lists you (name and photo); null when it doesn't or can't be reached.</summary>
    public async Task<DirectoryPerson?> GetAccountPersonAsync()
    {
        try
        {
            return await Client.GetDirectoryPersonAsync(AccountEmail);
        }
        catch (EwsException)
        {
            return null;
        }
    }

    /// <summary>A new message to <paramref name="address"/> (from a person card).</summary>
    public void NewMailTo(MailboxAddress address) =>
        RequestCompose(new ComposeViewModel(_session, ComposeMode.New, null) { To = ComposeViewModel.FormatRecipient(address) + "; " });

    /// <summary>A new message to a person with files attached (a person card's "Send file").</summary>
    public void NewMailTo(MailboxAddress address, IReadOnlyList<(string Name, byte[] Content)> files)
    {
        var compose = new ComposeViewModel(_session, ComposeMode.New, null) { To = ComposeViewModel.FormatRecipient(address) + "; " };
        foreach (var (name, content) in files) compose.AddAttachment(name, content);
        RequestCompose(compose);
    }

    private void RequestCompose(ComposeViewModel compose)
    {
        // Sending or saving changes the Drafts folder; keep it current if it is on screen. The sent copy (and, for
        // mail to oneself, the delivery) is reported by the mailbox's change notifications like any other mail.
        compose.Sent += (_, _) => RefreshDraftsIfShown();
        compose.DraftSaved += (_, _) => RefreshDraftsIfShown();
        ComposeRequested?.Invoke(this, compose);
    }

    private void RefreshDraftsIfShown()
    {
        if (IsDraftsFolder && !IsLoadingList && !IsSearchActive) _ = LoadMessagesAsync(reset: true);
    }

    public bool IsDraftsFolder => SelectedFolder?.WellKnown == WellKnownFolder.Drafts;

    private bool CanEditDraft() => IsDraftsFolder && Current is not null;

    /// <summary>Opens the selected draft in the compose window.</summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private void EditDraft() => RequestCompose(ComposeViewModel.ForDraft(_session, Current!.Detail));

    private bool CanRespond() => Current is not null;

    [RelayCommand(CanExecute = nameof(CanRespond))]
    private void Reply() => RequestCompose(new ComposeViewModel(_session, ComposeMode.Reply, Current!.Detail));

    [RelayCommand(CanExecute = nameof(CanRespond))]
    private void ReplyAll() => RequestCompose(new ComposeViewModel(_session, ComposeMode.ReplyAll, Current!.Detail));

    [RelayCommand(CanExecute = nameof(CanRespond))]
    private void Forward() => RequestCompose(new ComposeViewModel(_session, ComposeMode.Forward, Current!.Detail));

    private bool CanActOnSelection() => _selection.Count > 0;


    /// <summary>Marks the selection read, or unread when all of it is read already.</summary>
    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private Task ToggleReadAsync() => SetSelectionReadAsync(_selection.Any(i => !i.IsRead), onlyChanged: false);

    private bool CanMarkRead() => _selection.Any(i => !i.IsRead);

    private bool CanMarkUnread() => _selection.Any(i => i.IsRead);

    /// <summary>Marks the selection read (the unread ones in it).</summary>
    [RelayCommand(CanExecute = nameof(CanMarkRead))]
    private Task MarkReadAsync() => SetSelectionReadAsync(true);

    /// <summary>Marks the selection unread (the read ones in it).</summary>
    [RelayCommand(CanExecute = nameof(CanMarkUnread))]
    private Task MarkUnreadAsync() => SetSelectionReadAsync(false);

    /// <summary>Marks the selection read or unread; with <paramref name="onlyChanged"/> only the rows that change.</summary>
    private async Task SetSelectionReadAsync(bool isRead, bool onlyChanged = true)
    {
        var items = _selection.Where(i => !onlyChanged || i.IsRead != isRead).ToList();
        if (items.Count == 0) return;
        try
        {
            await SetReadAsync(items, isRead);
        }
        catch (EwsException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    /// <summary>
    /// Mark as read on a message's new mail notification. A row of the list showing just that message is updated
    /// as if marked here; otherwise (a conversation row, another folder shown) Exchange is told and the next poll
    /// brings the counts.
    /// </summary>
    public async Task MarkReadFromNotificationAsync(string itemId)
    {
        try
        {
            if (Messages.FirstOrDefault(m => m.Conversation is null && m.Id.Id == itemId) is { } row)
            {
                if (!row.IsRead) await SetReadAsync(row, true);
                return;
            }
            await Client.SetReadStateAsync([new EwsItemId(itemId, null)], true);
            MessagesRead?.Invoke(this, [itemId]);
            await BackgroundRefreshAsync();
        }
        catch (EwsException ex)
        {
            Diagnostics.Log("Mark as read from a notification", ex);
        }
    }

    /// <summary>
    /// An answer on a meeting invitation's notification: sent as from the reading pane. Exchange then files the
    /// invitation in Deleted Items, so a row showing just it leaves the list; the next poll brings the rest.
    /// </summary>
    public async Task RespondFromNotificationAsync(string itemId, MeetingResponse response)
    {
        var row = Messages.FirstOrDefault(m => m.Conversation is null && m.Id.Id == itemId);
        try
        {
            if (row is not null)
            {
                if (!await RemoveFromListAsync([row], () => Client.RespondToMeetingAsync(row.Id, response), reselect: _selection.Contains(row)))
                    return;
            }
            else await Client.RespondToMeetingAsync(new EwsItemId(itemId, null), response);
        }
        catch (EwsException ex)
        {
            Diagnostics.Log("Answering an invitation from its notification", ex);
            return;
        }
        StatusText = response switch
        {
            MeetingResponse.Accept => Strings.Meeting_Accepted,
            MeetingResponse.Tentative => Strings.Meeting_TentativeSent,
            _ => Strings.Meeting_Declined,
        };
        await BackgroundRefreshAsync();
    }

    /// <summary>
    /// The meeting of a newly arrived invitation, for its notification, if Exchange tells within two seconds; the
    /// notification never waits longer (it then shows as other new mail does).
    /// </summary>
    public async Task<MeetingInvitation?> InvitationForNotificationAsync(MailSummary mail)
    {
        if (!IsInvitation(mail.ItemClass)) return null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            return await Client.GetMeetingInvitationAsync(mail.ItemId, timeout.Token);
        }
        catch (Exception ex) when (ex is EwsException or OperationCanceledException or HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>
    /// Delete on a message's new mail notification: moves it to Deleted Items. Its row leaves the list; the
    /// selection only moves on if that row was selected.
    /// </summary>
    public async Task DeleteFromNotificationAsync(string itemId)
    {
        var row = Messages.FirstOrDefault(m => m.Conversation is null && m.Id.Id == itemId);
        var id = row?.Id ?? new EwsItemId(itemId, null);
        if (row is not null)
        {
            if (!await RemoveFromListAsync([row], () => Client.DeleteItemsAsync([id], DeleteMode.MoveToDeletedItems),
                    reselect: _selection.Contains(row)))
                return;
        }
        else
        {
            try
            {
                await Client.DeleteItemsAsync([id], DeleteMode.MoveToDeletedItems);
            }
            catch (EwsException ex)
            {
                Diagnostics.Log("Delete from a notification", ex);
                return;
            }
        }
        if (Folders.FirstOrDefault(f => f.WellKnown == WellKnownFolder.DeletedItems) is { } deleted) deleted.TotalCount++;
        await BackgroundRefreshAsync();
    }

    /// <summary>
    /// Runs <paramref name="action"/> and, if it worked, takes the rows out of the list. False on failure. With
    /// <paramref name="reselect"/> the row that moves into the first removed one's place is selected.
    /// </summary>
    private async Task<bool> RemoveFromListAsync(IReadOnlyList<MessageItemViewModel> items, Func<Task> action, bool reselect = true)
    {
        try
        {
            await action();
        }
        catch (EwsException ex)
        {
            ErrorMessage = ex.Message;
            return false;
        }

        var first = items.Select(Messages.IndexOf).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
        foreach (var item in items)
        {
            if (item.IsExpanded) Collapse(item); // its messages leave with it
            if (!Messages.Remove(item)) continue;
            if (FolderOf(item) is { } folder) folder.UnreadCount = Math.Max(0, folder.UnreadCount - item.UnreadItems);
            _nextOffset = Math.Max(0, _nextOffset - 1);
        }
        // Keep working down the list: select what moved into the first removed row's place.
        if (reselect && first >= 0) SelectedMessage = Messages.Count == 0 ? null : Messages[Math.Min(first, Messages.Count - 1)];
        return true;
    }

    /// <param name="response">"Accept", "Tentative" or "Decline" (from the view's CommandParameter).</param>
    [RelayCommand(CanExecute = nameof(IsMeetingRequest))]
    private async Task RespondToMeetingAsync(string? response)
    {
        if (SelectedMessage is not { } item || Current is not { } current || !Enum.TryParse<MeetingResponse>(response, out var kind)) return;
        // Exchange moves an answered invitation to Deleted Items. A plain message row leaves the list; a conversation
        // row (the invitation was one of its messages) is reloaded instead.
        if (item.Conversation is null)
        {
            await RemoveFromListAsync([item], () => Client.RespondToMeetingAsync(item.Id, kind));
        }
        else
        {
            try
            {
                await Client.RespondToMeetingAsync(current.Detail.ItemId, kind);
            }
            catch (EwsException ex)
            {
                ErrorMessage = ex.Message;
                return;
            }
            await LoadMessagesAsync(reset: true);
        }
        StatusText = kind switch
        {
            MeetingResponse.Accept => Strings.Meeting_Accepted,
            MeetingResponse.Tentative => Strings.Meeting_TentativeSent,
            _ => Strings.Meeting_Declined,
        };
    }

    /// <summary>
    /// Takes the open cancellation's meeting off the calendar (nothing is sent to the organizer). The band then says
    /// it is removed; if Exchange also moves the cancellation away, the next refresh takes its row off the list.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemoveFromCalendar))]
    private async Task RemoveFromCalendarAsync()
    {
        if (Current is not { } current || Invitation is not { } invitation) return;
        try
        {
            await Client.RemoveMeetingFromCalendarAsync(current.Detail.ItemId);
        }
        catch (EwsException ex)
        {
            ErrorMessage = ex.Message;
            return;
        }
        invitation.MarkRemovedFromCalendar();
        RemoveFromCalendarCommand.NotifyCanExecuteChanged();
        StatusText = Strings.Meeting_RemovedFromCalendar;
    }

    private bool CanRemoveFromCalendar() => Invitation?.CanRemoveFromCalendar == true;

    public Task<AttachmentContent> DownloadAttachmentAsync(AttachmentViewModel attachment) =>
        Client.GetAttachmentAsync(attachment.Info);

    /// <summary>
    /// Periodic poll: refreshes unread counts, prepends newly arrived messages to the current list and raises
    /// <see cref="NewMailArrived"/> for new unread inbox mail. Returns the number of messages added to the current list.
    /// </summary>
    public async Task<int> BackgroundRefreshAsync()
    {
        try
        {
            return await PollAsync();
        }
        catch (EwsException ex)
        {
            Diagnostics.Log("Background refresh", ex);
            if (ex is EwsConnectionException) IsOffline = true;
            // Not transient: nothing more is sent until the user signs in again, so they have to know.
            if (ex is EwsAuthenticationException) ShowLoadError(ex);
            return 0; // transient; the next tick will try again
        }
    }

    /// <summary>
    /// Manual "Send/Receive": the same check as the background poll, but failures are shown. Messages are sent the
    /// moment they are written, so there is nothing queued to send; if the folders never loaded, everything reloads.
    /// </summary>
    [RelayCommand]
    private async Task SendReceiveAsync()
    {
        if (Folders.Count == 0)
        {
            await LoadEverythingAsync();
            return;
        }
        try
        {
            await PollAsync();
        }
        catch (EwsException ex)
        {
            ShowCheckError(ex);
        }
    }

    private async Task<int> PollAsync()
    {
        if (Folders.Count == 0) return 0;
        if (_backgroundRefreshRunning)
        {
            // A change was reported while a check is under way; it may have missed it, so check once more after.
            _pollAgain = true;
            return 0;
        }
        _backgroundRefreshRunning = true;
        try
        {
            var counts = await Client.GetFolderCountsAsync(Folders.Select(f => f.Id));
            foreach (var f in Folders)
            {
                if (counts.TryGetValue(f.Id, out var c))
                {
                    f.UnreadCount = c.Unread;
                    f.TotalCount = c.Total;
                }
            }

            var inbox = Inbox;
            MailPage? inboxPage = null;
            var added = 0;
            if (SelectedFolder is not null && IsLoadingList) _pollAfterLoad = true;
            if (SelectedFolder is { } folder && !IsSearchActive && !IsLoadingList)
            {
                if (UsesConversations)
                {
                    var conversations = await Client.FindConversationsAsync(folder.Id, 0, 25);
                    var changed = conversations.Items.Where(c => !Messages.Any(m => m.Conversation is { } k && Unchanged(k, c))).ToList();
                    var (newest, messageCounts) = await RowDetailsAsync(changed, CancellationToken.None);
                    if (folder == SelectedFolder && !IsLoadingList && UsesConversations)
                    {
                        var reading = SelectedMessage is { Parent: null, Conversation: { } shown } ? (Row: SelectedMessage, Before: shown) : default;
                        added = MergeConversations(folder, conversations, newest, messageCounts, out var opened);
                        await RefreshOpenedConversationsAsync(opened);
                        // New messages in the conversation being read appear in the reading pane too.
                        if (reading.Row is { Conversation: { } now } && reading.Row == SelectedMessage && HasNewMessages(reading.Before, now))
                            await LoadDetailAsync(reading.Row, again: true);
                        // The other changed conversations are ready to open again without a wait.
                        var changedIds = changed.Select(c => c.ConversationId).ToHashSet();
                        PrefetchThreads(Messages.Where(m => m is { Parent: null, IsExpanded: false, Conversation: { } c } && changedIds.Contains(c.ConversationId)), CancellationToken.None);
                    }
                }
                else
                {
                    var page = await Client.FindItemsAsync(folder.Id, 0, 25);
                    if (folder == SelectedFolder && !IsLoadingList) added = MergeNewItems(folder, page);
                    if (folder == inbox) inboxPage = page;
                }
            }

            if (inbox is not null)
            {
                inboxPage ??= await Client.FindItemsAsync(inbox.Id, 0, 25);
                DetectNewInboxMail(inboxPage);
            }
            IsOffline = false;
            ClearCheckError();
            return added;
        }
        finally
        {
            _backgroundRefreshRunning = false;
            if (_pollAgain)
            {
                _pollAgain = false;
                _ = BackgroundRefreshAsync();
            }
        }
    }

    /// <summary>
    /// Brings the first conversations up to date: new ones are inserted, ones with new activity get fresh counts and
    /// preview and move up to their place. Rows are updated in place, so the selected row stays selected (with the
    /// reading pane as it is) and an opened one keeps its messages under it; <paramref name="opened"/> returns the
    /// opened rows with new activity, whose messages need listing again.
    /// </summary>
    private int MergeConversations(FolderViewModel folder, ConversationPage page, Dictionary<string, MailSummary> newest,
        IReadOnlyDictionary<string, int> counts, out List<MessageItemViewModel> opened)
    {
        opened = [];
        RemoveVanishedRows(page.Items.Select(c => c.ConversationId).ToHashSet(), page.IsLastPage,
            page.Items.Count > 0 ? page.Items[^1].LastDelivery : DateTimeOffset.MaxValue,
            m => (m.Conversation?.ConversationId, m.Conversation?.LastDelivery ?? DateTimeOffset.MinValue));

        var added = 0;
        var updated = new List<MessageItemViewModel>();
        var index = 0; // where the next conversation goes; everything before it is in place
        _isReorderingList = true;
        MessageGroups.Pause(); // the headings follow once, after all the moves
        try
        {
            for (var i = 0; i < page.Items.Count && index <= Messages.Count; i++)
            {
                var fresh = page.Items[i];
                var row = Messages.FirstOrDefault(m => m.Parent is null && m.Conversation?.ConversationId == fresh.ConversationId);
                if (row is null)
                {
                    Messages.Insert(index++, ConversationRow(fresh, folder, newest, counts));
                    added++;
                    continue;
                }
                if (!Unchanged(row.Conversation!, fresh))
                {
                    row.UpdateConversation(ConversationRow(fresh, folder, newest, counts));
                    updated.Add(row);
                    if (row.IsExpanded) opened.Add(row);
                }
                index = MoveWithMessages(row, index);
            }
        }
        finally
        {
            MessageGroups.Resume();
            _isReorderingList = false;
        }
        // The list may have dropped the selection of rows it moved; it takes it back from here.
        OnPropertyChanged(nameof(SelectedItems));
        if (updated.Count > 0) RowsUpdated?.Invoke(this, updated);
        _nextOffset += added;
        return added;
    }

    /// <summary>
    /// True while the background check reorders the list, or rows go under another day heading. A list control may
    /// report moved rows as unselected; those reports are not the user's and are ignored (the selection is shown again
    /// afterwards).
    /// </summary>
    public bool IsReorderingList => _isReorderingList || MessageGroups.IsMovingRows;
    private bool _isReorderingList;

    /// <summary>
    /// Rows brought up to date in place by the background check. Their bound text follows on its own; what the view
    /// sets on a row itself (the sender's photo, whether the preview shows) is set again.
    /// </summary>
    public event EventHandler<IReadOnlyList<MessageItemViewModel>>? RowsUpdated;

    /// <summary>Moves a conversation row and the messages opened under it to <paramref name="index"/>; returns the index after them.</summary>
    private int MoveWithMessages(MessageItemViewModel row, int index)
    {
        var start = Messages.IndexOf(row);
        var length = 1;
        while (start + length < Messages.Count && Messages[start + length].Parent == row) length++;
        if (start < index) return index; // already placed (listed twice by the server)
        if (start != index)
            for (var k = 0; k < length; k++) Messages.Move(start + k, index + k);
        return index + length;
    }

    /// <summary>
    /// Lists the messages of opened conversations again after new activity: new ones appear in their place under the
    /// row, ones gone elsewhere leave (unless selected), read state follows.
    /// </summary>
    private async Task RefreshOpenedConversationsAsync(IReadOnlyList<MessageItemViewModel> rows)
    {
        foreach (var row in rows)
        {
            IReadOnlyList<ThreadMessage> thread;
            try
            {
                thread = Remember(row.Conversation!, await Client.GetConversationItemsAsync(row.Conversation!.ConversationId, SelectedFolder?.Id, withBodies: false));
            }
            catch (EwsException ex)
            {
                Diagnostics.Log("Listing an opened conversation again", ex);
                continue; // its messages stay as they were; the next activity tries again
            }
            if (!row.IsExpanded || !Messages.Contains(row)) continue; // closed or gone meanwhile
            if (Messages.Any(m => m.Parent == row && m.IsPlaceholder)) continue; // still opening: it lists them itself

            var children = new Dictionary<string, MessageItemViewModel>();
            foreach (var child in Messages.Where(m => m.Parent == row)) children.TryAdd(child.Id.Id, child);
            var listed = thread.Select(m => m.ItemId.Id).ToHashSet();
            foreach (var child in children.Values.Where(c => !listed.Contains(c.Id.Id) && c != SelectedMessage && !_selection.Contains(c)))
                Messages.Remove(child);

            var index = Messages.IndexOf(row);
            foreach (var message in thread)
            {
                if (children.TryGetValue(message.ItemId.Id, out var child) && Messages.IndexOf(child) is var at and >= 0)
                {
                    child.IsRead = message.IsRead;
                    index = at;
                }
                else Messages.Insert(++index, MessageItemViewModel.ForThreadMessage(message, row));
            }
        }
        OnReadStateChanged();
    }

    /// <summary>
    /// Messages were added (or taken out) since <paramref name="before"/>; a change of read state alone (reading it
    /// here marks it read) is not one, so the reading pane isn't reloaded for it.
    /// </summary>
    private static bool HasNewMessages(ConversationSummary before, ConversationSummary now) =>
        before.LastDelivery != now.LastDelivery || before.MessageCount != now.MessageCount
        || before.GlobalMessageCount != now.GlobalMessageCount;

    /// <summary>Same conversation with no new activity. The record holds lists, so compare what can change.</summary>
    private static bool Unchanged(ConversationSummary a, ConversationSummary b) =>
        a.ConversationId == b.ConversationId && a.LastDelivery == b.LastDelivery && a.UnreadCount == b.UnreadCount
        && a.MessageCount == b.MessageCount && a.GlobalMessageCount == b.GlobalMessageCount;

    /// <summary>
    /// Whether streamed changes concern mail folders (and are worth a refresh). Calendar and contact changes don't;
    /// an empty batch (reported after a reconnect) always does.
    /// </summary>
    public bool ConcernsMail(IReadOnlyList<MailboxEvent> events)
    {
        if (events.Count == 0) return true;
        var ids = Folders.Select(f => f.Id).ToHashSet();
        return events.Any(e => e.Kind == MailboxEventKind.NewMail
            || (e.ParentFolderId is { } p && ids.Contains(p))
            || (e.OldParentFolderId is { } o && ids.Contains(o))
            || (e.FolderId is { } f && ids.Contains(f)));
    }

    /// <summary>
    /// Takes out rows of messages that left the folder in another client (deleted, moved) while the list stayed
    /// open. The fresh first page tells: a row it doesn't list is gone if the page covers the whole folder or the
    /// row is newer than the page's oldest; older rows may just be on the next page. The open and selected rows
    /// stay, so nothing disappears under the user; acting on them is harmless as Exchange reports them as gone.
    /// </summary>
    private void RemoveVanishedRows(IReadOnlySet<string> listed, bool wholeFolder, DateTimeOffset oldest,
        Func<MessageItemViewModel, (string? Key, DateTimeOffset When)> keyOf)
    {
        var gone = Messages.Where(m => m.Parent is null && m != SelectedMessage && !_selection.Contains(m))
            .Where(m => keyOf(m) is { Key: { } key } row && !listed.Contains(key) && (wholeFolder || row.When > oldest))
            .ToList();
        foreach (var row in gone)
        {
            if (row.IsExpanded) Collapse(row); // its messages leave with it
            Messages.Remove(row);
        }
        _nextOffset = Math.Max(0, _nextOffset - gone.Count);
    }

    private int MergeNewItems(FolderViewModel folder, MailPage page)
    {
        RemoveVanishedRows(page.Items.Select(i => i.ItemId.Id).ToHashSet(), page.IsLastPage,
            page.Items.Count > 0 ? page.Items[^1].Received : DateTimeOffset.MaxValue,
            m => (m.Conversation is null ? m.Id.Id : null, m.Summary.Received));

        var existing = new Dictionary<string, MessageItemViewModel>();
        foreach (var m in Messages) existing.TryAdd(m.Id.Id, m);
        // Each new message goes after the one the server lists before it: on top when it just arrived, in its place
        // when it was moved here from another folder.
        var added = 0;
        var index = 0;
        foreach (var summary in page.Items)
        {
            if (existing.TryGetValue(summary.ItemId.Id, out var row))
            {
                index = Math.Max(index, Messages.IndexOf(row) + 1);
                continue;
            }
            Messages.Insert(index++, new MessageItemViewModel(summary, folder.ShowsRecipients));
            added++;
        }
        _nextOffset += added;

        // Pick up read/unread changes made in other clients (Outlook, OWA, phone).
        foreach (var summary in page.Items)
        {
            if (existing.TryGetValue(summary.ItemId.Id, out var vm) && vm.IsRead != summary.IsRead)
            {
                vm.IsRead = summary.IsRead;
                vm.Id = summary.ItemId;
                if (_selection.Contains(vm)) OnReadStateChanged();
            }
        }
        return added;
    }

    private void DetectNewInboxMail(MailPage inboxPage)
    {
        // The first look at the inbox only records what is already there.
        if (_knownInboxIds is null)
        {
            _knownInboxIds = inboxPage.Items.Select(i => i.ItemId.Id).ToHashSet();
            return;
        }
        var fresh = inboxPage.Items.Where(i => _knownInboxIds.Add(i.ItemId.Id) && !i.IsRead).ToList();
        if (fresh.Count > 0) NewMailArrived?.Invoke(this, fresh);
        var read = inboxPage.Items.Where(i => i.IsRead).Select(i => i.ItemId.Id).ToList();
        if (read.Count > 0) MessagesRead?.Invoke(this, read);
    }

    /// <summary>Goes to the inbox (Ctrl+Shift+I, as in Outlook), leaving a search there.</summary>
    [RelayCommand]
    private async Task GoToInboxAsync()
    {
        if (Inbox is not { } inbox) return;
        if (SelectedFolder != inbox) SelectedFolder = inbox;
        else if (IsSearchActive) await ClearSearchAsync();
    }

    /// <summary>Shows a message of the inbox, e.g. after its notification was clicked.</summary>
    public Task OpenInboxMessageAsync(string itemId) => OpenMessageAsync(itemId, WellKnownFolder.Inbox);

    /// <summary>Shows a message of a well-known folder: the folder is selected, its first page loaded if needed.</summary>
    private async Task OpenMessageAsync(string itemId, WellKnownFolder folderKind)
    {
        if (Folders.FirstOrDefault(f => f.WellKnown == folderKind) is not { } folder) return;
        if (SelectedFolder != folder) SelectedFolder = folder;
        else if (IsSearchActive) await ClearSearchAsync();

        for (var i = 0; i < 100 && IsLoadingList; i++) await Task.Delay(100);
        MessageItemViewModel? Find() => Messages.FirstOrDefault(m => m.ItemIds.Any(i => i.Id == itemId));
        var item = Find();
        if (item is null)
        {
            await LoadMessagesAsync(reset: true);
            item = Find();
        }
        if (item is not null) SelectedMessage = item;
    }
}
