using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// Speed and a lost connection: the inbox asked for at start-up alongside the folders, the lists of recently opened
/// folders kept to show again at once, and a calm line instead of an error while the server cannot be reached.
/// </summary>
public sealed partial class MainViewModel
{
    #region Lost connection

    /// <summary>
    /// The server cannot be reached: the folder pane says so quietly and what is on screen stays. Loads that fail
    /// for this reason show no error; actions that fail (sending, deleting…) still do, as they did not happen.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OfflineDetail), nameof(HasOfflineDetail), nameof(EmptyListText), nameof(EmptyListDetail), nameof(HasEmptyListDetail), nameof(EmptyListGlyph))]
    private bool _isOffline;

    /// <summary>When the server last answered ("Son güncelleme 14:32"); empty if it never did.</summary>
    public string OfflineDetail => IsOffline && Client.LastContact is { } at
        ? Loc.Format(Strings.Mail_OfflineSince, at.ToLocalTime().DateTime.Date == DateTime.Today
            ? at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)
            : $"{MailFormat.DayMonth(at.LocalDateTime)} {at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}")
        : "";

    public bool HasOfflineDetail => OfflineDetail.Length > 0;

    /// <summary>Whether the server answers, as the client last saw (the view passes its changes on).</summary>
    public void SetReachable(bool reachable)
    {
        if (IsOffline == !reachable) return;
        IsOffline = !reachable;
    }

    /// <summary>
    /// A load failed: a lost connection shows as <see cref="IsOffline"/>, a refused password as what to do about it,
    /// anything else as an error.
    /// </summary>
    private void ShowLoadError(EwsException ex, string? text = null)
    {
        if (ex is EwsConnectionException)
        {
            IsOffline = true;
            return;
        }
        ErrorMessage = ex is EwsAuthenticationException ? Strings.Mail_PasswordRefused : text ?? ex.Message;
    }

    // The error a failed check for new mail left on screen; a check that gets through takes it away again. An action's
    // error stays: that action still did not happen.
    private string? _checkError;

    private void ShowCheckError(EwsException ex)
    {
        // The bar goes with the next check that gets through (after waking, often seconds later): the log keeps it.
        Diagnostics.Log("Check for new mail", ex);
        ShowLoadError(ex, Loc.Format(Strings.Mail_SendReceiveFailed, ex.Message));
        _checkError = ex is EwsConnectionException or EwsAuthenticationException ? null : ErrorMessage;
    }

    private void ClearCheckError()
    {
        if (_checkError is not null && ErrorMessage == _checkError) ErrorMessage = null;
        _checkError = null;
    }

    /// <summary>
    /// "Try again", and what happens when the network comes back or the computer wakes: loads what is missing
    /// (the folders, the open list) or checks for changes.
    /// </summary>
    [RelayCommand]
    public async Task ReconnectAsync()
    {
        if (Folders.Count == 0)
        {
            await LoadEverythingAsync();
            return;
        }
        if (Messages.Count == 0 && !IsLoadingList)
        {
            await LoadMessagesAsync(reset: true);
            return;
        }
        try
        {
            await PollAsync();
            IsOffline = false;
        }
        catch (EwsException ex)
        {
            ShowCheckError(ex);
        }
    }

    /// <summary>The folders never loaded (no connection at start-up): they load, and the inbox opens as at start-up.</summary>
    private async Task LoadEverythingAsync()
    {
        await LoadFoldersAsync();
        if (SelectedFolder is null) SelectedFolder = Inbox ?? Folders.FirstOrDefault();
        else await LoadMessagesAsync(reset: true);
    }

    #endregion

    #region The inbox at start-up

    // The inbox's first page, asked for by its well-known name while the folders load; taken by the first list load.
    private Task<MailPage>? _inboxItemsStart;
    private Task<ConversationPage>? _inboxThreadsStart;

    /// <summary>Asks for the inbox's first page now, before its id is known (the list shows that much sooner).</summary>
    private void StartInbox()
    {
        if (IsConversationView) _inboxThreadsStart = Observed(Client.FindConversationsAsync(EwsClient.InboxFolder, 0, PageSize));
        else _inboxItemsStart = Observed(Client.FindItemsAsync(EwsClient.InboxFolder, 0, PageSize));
    }

    /// <summary>The page asked for at start-up, if this load is the inbox's first page; either way it is used once.</summary>
    private Task<T>? TakeStart<T>(ref Task<T>? start, FolderViewModel folder, bool reset)
    {
        var task = start;
        _inboxItemsStart = null;
        _inboxThreadsStart = null;
        // One that already failed (no connection at start-up) is not an answer: the load asks again.
        return task is { IsFaulted: false, IsCanceled: false } && reset && folder.WellKnown == WellKnownFolder.Inbox && !IsSearchActive
            ? task
            : null;
    }

    /// <summary>A task whose failure is reported to whoever awaits it, and not as unobserved if no one does.</summary>
    private static Task<T> Observed<T>(Task<T> task)
    {
        _ = task.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return task;
    }

    #endregion

    #region Recently opened lists

    /// <summary>A folder's list as it was left: shown again at once on return, then brought up to date.</summary>
    private sealed record RecentList(List<MessageItemViewModel> Rows, bool Conversations, int NextOffset, bool HasMore, string StatusText);

    // In memory only, for this session; never written to disk. Most recent last.
    private readonly List<(string FolderId, RecentList List)> _recentLists = [];
    private const int RecentListCount = 5;

    /// <summary>Keeps the list of the folder being left, if it is that folder's own complete list (not a search).</summary>
    private void KeepList(FolderViewModel folder)
    {
        ForgetList(folder.Id);
        if (IsSearchActive || IsLoadingList || _merged is not null || Messages.Count == 0) return;
        var rows = Messages.Where(m => m.Parent is null && !m.IsPlaceholder).ToList();
        _recentLists.Add((folder.Id, new RecentList(rows, UsesConversations, _nextOffset, HasMore, StatusText)));
        if (_recentLists.Count > RecentListCount) _recentLists.RemoveAt(0);
    }

    private void ForgetList(string folderId) => _recentLists.RemoveAll(r => r.FolderId == folderId);

    /// <summary>Shows the kept list of <paramref name="folder"/>, if there is one for how it is shown now.</summary>
    private bool ShowKeptList(FolderViewModel folder)
    {
        var index = _recentLists.FindIndex(r => r.FolderId == folder.Id && r.List.Conversations == UsesConversations);
        if (index < 0) return false;
        var kept = _recentLists[index].List;
        _recentLists.RemoveAt(index);

        SelectedMessage = null;
        Messages.Clear();
        foreach (var row in kept.Rows)
        {
            row.IsExpanded = false; // the messages opened under it were not kept
            Messages.Add(row);
        }
        _nextOffset = kept.NextOffset;
        HasMore = kept.HasMore;
        StatusText = kept.StatusText;
        return true;
    }

    /// <summary>Brings a kept list up to date in place: new mail comes in, gone mail leaves, read state follows.</summary>
    private async Task UpdateKeptListAsync(FolderViewModel folder, CancellationToken ct)
    {
        if (UsesConversations)
        {
            var page = await Client.FindConversationsAsync(folder.Id, 0, PageSize, ct);
            var changed = page.Items.Where(c => !Messages.Any(m => m.Conversation is { } k && Unchanged(k, c))).ToList();
            var (newest, counts) = await RowDetailsAsync(changed, ct);
            if (ct.IsCancellationRequested) return;
            MergeConversations(folder, page, newest, counts, out _);
            if (page.IsLastPage) HasMore = false;
            StatusText = ListCount(page.TotalCount, Strings.Mail_ConversationCount_One, Strings.Mail_ConversationCount);
            var changedIds = changed.Select(c => c.ConversationId).ToHashSet();
            PrefetchThreads(Messages.Where(m => m is { Parent: null, Conversation: { } c } && changedIds.Contains(c.ConversationId)), ct);
        }
        else
        {
            var page = await Client.FindItemsAsync(folder.Id, 0, PageSize, null, ct);
            if (ct.IsCancellationRequested) return;
            MergeNewItems(folder, page);
            if (page.IsLastPage) HasMore = false;
            StatusText = ListCount(page.TotalCount, Strings.Mail_ItemCount_One, Strings.Mail_ItemCount);
        }
    }

    #endregion
}
