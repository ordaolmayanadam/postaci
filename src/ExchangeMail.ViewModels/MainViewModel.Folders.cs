using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// A folder as a whole (its menu: mark all read, empty Deleted Items or Junk Email), and what the empty reading pane
/// says about the open folder.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Only Deleted Items and Junk Email can be emptied, as in Outlook.</summary>
    public static bool CanEmpty(FolderViewModel folder) => folder.WellKnown is WellKnownFolder.DeletedItems or WellKnownFolder.JunkEmail;

    /// <summary>Folders whose messages count as read or unread (not Sent Items, Drafts, Outbox).</summary>
    private static bool CountsUnread(FolderViewModel folder) =>
        folder.WellKnown is not (WellKnownFolder.SentItems or WellKnownFolder.Drafts or WellKnownFolder.Outbox);

    /// <summary>Marks everything in <paramref name="folder"/> read on the server; its rows and count follow.</summary>
    public async Task MarkFolderReadAsync(FolderViewModel folder)
    {
        try
        {
            await Client.MarkAllReadAsync(folder.Id);
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Mail_MarkAllReadFailed, ex.Message);
            return;
        }
        folder.UnreadCount = 0;
        ForgetList(folder.Id);
        var rows = Messages.Where(m => !m.IsPlaceholder && !m.IsRead && FolderOf(m) == folder).ToList();
        var ids = rows.SelectMany(r => r.ItemIds).Select(i => i.Id).ToHashSet();
        SetKnownThreadsRead(ids, true);
        foreach (var row in rows) row.SetRead(true);
        if (ids.Count > 0) MessagesRead?.Invoke(this, ids);
        OnReadStateChanged();
    }

    /// <summary>
    /// Empties Deleted Items or Junk Email (the view asks first): its messages and subfolders go. Undo is no longer
    /// offered, as what it would bring back may be gone.
    /// </summary>
    public async Task EmptyFolderAsync(FolderViewModel folder)
    {
        if (!CanEmpty(folder)) return;
        var hadSubfolders = Folders.SkipWhile(f => f != folder).Skip(1).FirstOrDefault()?.Depth > folder.Depth;
        try
        {
            await Client.EmptyFolderAsync(folder.Id);
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Mail_EmptyFolderFailed, ex.Message);
            return;
        }
        Undo.Dismiss();
        ForgetList(folder.Id);
        folder.UnreadCount = 0;
        folder.TotalCount = 0;
        if (hadSubfolders)
        {
            // Reloading keeps the open folder; one that was emptied away opens the folder that held it.
            await LoadFoldersAsync();
            SelectedFolder ??= Folders.FirstOrDefault(f => f.Id == folder.Id);
        }
        else if (SelectedFolder == folder || IsSearchActive)
        {
            await LoadMessagesAsync(reset: true);
        }
    }

    /// <summary>
    /// The empty reading pane's second line: how many unread messages the open folder has, or that all are read;
    /// empty with several messages selected, while searching, and in folders without unread mail (Sent Items…).
    /// </summary>
    public string PlaceholderDetail
    {
        get
        {
            if (IsMultiSelect || IsSearchActive || SelectedFolder is not { } folder || !CountsUnread(folder)) return "";
            if (folder.UnreadCount > 0) return Loc.Count(folder.UnreadCount, Strings.Mail_FolderUnread_One, Strings.Mail_FolderUnread);
            return Messages.Any(m => !m.IsPlaceholder) ? Strings.Mail_FolderAllRead : "";
        }
    }

    public bool HasPlaceholderDetail => PlaceholderDetail.Length > 0;

    /// <summary>The first unread row the list has loaded, which "Open the first unread" opens.</summary>
    private MessageItemViewModel? FirstUnread =>
        HasPlaceholderDetail ? Messages.FirstOrDefault(m => !m.IsPlaceholder && !m.IsRead) : null;

    public bool CanOpenFirstUnread => FirstUnread is not null;

    [RelayCommand]
    private void OpenFirstUnread()
    {
        if (FirstUnread is { } row) SelectedMessage = row;
    }

    /// <summary>The open folder, its unread count, the list or the selection changed: the empty pane's text follows.</summary>
    private void OnPlaceholderDetailChanged()
    {
        OnPropertyChanged(nameof(PlaceholderDetail));
        OnPropertyChanged(nameof(HasPlaceholderDetail));
        OnPropertyChanged(nameof(CanOpenFirstUnread));
    }

    private void OnFolderCountChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FolderViewModel.UnreadCount)) OnPlaceholderDetailChanged();
    }

    partial void OnSelectedFolderChanging(FolderViewModel? oldValue, FolderViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnFolderCountChanged;
            KeepList(oldValue);
        }
        if (newValue is null) return;
        newValue.PropertyChanged += OnFolderCountChanged;
        // A folder opened from elsewhere (a notification, the folders reloading) inside a closed one: its folders open.
        for (var p = newValue.Parent; p is not null; p = p.Parent) SetFolderExpanded(p, true);
    }

    /// <summary>
    /// The rows of the folder list: every folder but those inside a closed one. <see cref="Folders"/> keeps them all
    /// (moving, counts, search).
    /// </summary>
    public ObservableCollection<FolderViewModel> VisibleFolders { get; } = [];

    private void ShowFolders()
    {
        VisibleFolders.Clear();
        foreach (var f in Folders.Where(IsShown)) VisibleFolders.Add(f);
    }

    private static bool IsShown(FolderViewModel folder)
    {
        for (var p = folder.Parent; p is not null; p = p.Parent)
            if (!p.IsExpanded) return false;
        return true;
    }

    /// <summary>
    /// Shows or hides a folder's subfolders, and remembers it. Closing the folder that holds the open one opens it
    /// instead, as in File Explorer.
    /// </summary>
    public void SetFolderExpanded(FolderViewModel folder, bool expanded)
    {
        if (!folder.HasChildren || folder.IsExpanded == expanded) return;
        folder.IsExpanded = expanded;
        var collapsed = _session.Preferences.CollapsedFolders.Where(id => id != folder.Id).ToList();
        if (!expanded) collapsed.Add(folder.Id);
        _session.Preferences.CollapsedFolders = collapsed;

        if (!VisibleFolders.Contains(folder)) return;
        if (expanded)
        {
            var at = VisibleFolders.IndexOf(folder) + 1;
            foreach (var f in Folders.Where(f => f.IsInside(folder) && IsShown(f))) VisibleFolders.Insert(at++, f);
        }
        else
        {
            if (SelectedFolder?.IsInside(folder) == true) SelectedFolder = folder;
            foreach (var f in VisibleFolders.Where(f => f.IsInside(folder)).ToList()) VisibleFolders.Remove(f);
        }
    }
}
