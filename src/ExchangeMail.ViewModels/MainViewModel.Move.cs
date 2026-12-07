using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>Deleting and moving mail, and undoing the last of these for a few seconds.</summary>
public sealed partial class MainViewModel
{
    /// <summary>How long "Undo" is offered after a move or delete.</summary>
    public static readonly TimeSpan UndoOffered = TimeSpan.FromSeconds(10);

    /// <summary>Items moved out of one folder, by the ids they got in the target folder.</summary>
    private sealed record MovedItems(FolderViewModel From, IReadOnlyList<EwsItemId> Ids, int Unread);

    private sealed record LastMove(FolderViewModel Target, IReadOnlyList<MovedItems> Moves);

    private LastMove? _lastMove;
    private CancellationTokenSource? _undoCts;

    /// <summary>What the last move or delete did ("… moved to Invoices"), while it can be undone; else null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUndo))]
    private string? _undoText;

    public bool HasUndo => UndoText is not null;

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private async Task DeleteAsync()
    {
        var items = _selection.ToList();
        if (items.Count == 0) return;
        var deleted = Folders.FirstOrDefault(f => f.WellKnown == WellKnownFolder.DeletedItems);
        var permanent = items.All(i => FolderOf(i)?.WellKnown == WellKnownFolder.DeletedItems);
        if (permanent)
        {
            if (ConfirmAsync is not null
                && !await ConfirmAsync(Strings.Mail_PermanentDeleteTitle,
                    items.Count == 1 ? Strings.Mail_PermanentDeleteQuestion : Loc.Format(Strings.Mail_PermanentDeleteManyQuestion, items.Count),
                    Strings.Mail_PermanentDeleteTitle))
                return;
            var ids = items.SelectMany(i => i.ItemIds).ToList();
            await RemoveFromListAsync(items, () => Client.DeleteItemsAsync(ids, DeleteMode.SoftDelete));
            return;
        }
        // To Deleted Items as a move (what Delete does there anyway): the move gives the items' new ids, for Undo.
        if (deleted is not null) await MoveAsync(items, deleted);
        else await RemoveFromListAsync(items, () => Client.DeleteItemsAsync(items.SelectMany(i => i.ItemIds).ToList(), DeleteMode.MoveToDeletedItems));
    }

    [RelayCommand(CanExecute = nameof(CanActOnSelection))]
    private Task MoveToAsync(FolderViewModel? target) => target is null ? Task.CompletedTask : MoveAsync(_selection.ToList(), target);

    /// <summary>
    /// Moves rows to <paramref name="target"/> (Move, rows dropped on a folder, or Delete to Deleted Items) and offers
    /// to undo it. Rows already in <paramref name="target"/> stay.
    /// </summary>
    public async Task MoveAsync(IReadOnlyList<MessageItemViewModel> items, FolderViewModel target)
    {
        items = items.Where(i => FolderOf(i) != target).ToList();
        if (items.Count == 0) return;
        var ids = items.SelectMany(i => i.ItemIds).ToList();
        var unread = items.Sum(i => i.UnreadItems);
        var from = items.Select(i => (Folder: FolderOf(i), Count: i.ItemIds.Count, i.UnreadItems)).ToList();
        IReadOnlyList<EwsItemId?> moved = [];
        if (!await RemoveFromListAsync(items, async () => moved = await Client.MoveItemsAsync(ids, target.Id))) return;

        target.UnreadCount += unread;
        target.TotalCount += ids.Count;
        var isDelete = target.WellKnown == WellKnownFolder.DeletedItems;
        if (!isDelete) _session.Preferences.RecentMoveFolders = MoveTargets.Remember(_session.Preferences.RecentMoveFolders, target.Id);
        // Mail moved into the inbox is not new mail (it got new ids there): no notification for it.
        if (target == Inbox) _knownInboxIds?.UnionWith(moved.OfType<EwsItemId>().Select(i => i.Id));

        // The new ids (in request order, a row's items together), by the folder they came from, for Undo.
        var byFolder = new Dictionary<FolderViewModel, (List<EwsItemId> Ids, int Unread)>();
        var offset = 0;
        foreach (var (folder, count, rowUnread) in from)
        {
            var rowIds = moved.Skip(offset).Take(count).OfType<EwsItemId>();
            offset += count;
            if (folder is null) continue;
            var entry = byFolder.TryGetValue(folder, out var known) ? known : ([], 0);
            entry.Ids.AddRange(rowIds);
            byFolder[folder] = (entry.Ids, entry.Unread + rowUnread);
        }
        var moves = byFolder.Where(kv => kv.Value.Ids.Count > 0).Select(kv => new MovedItems(kv.Key, kv.Value.Ids, kv.Value.Unread)).ToList();
        if (moves.Count == 0) return;

        var subject = items.Count == 1 ? items[0].Subject : null;
        OfferUndo(new LastMove(target, moves), isDelete
            ? subject is not null ? Loc.Format(Strings.Mail_UndoDeleted, subject) : Loc.Format(Strings.Mail_UndoDeletedMany, ids.Count)
            : subject is not null ? Loc.Format(Strings.Mail_UndoMoved, subject, target.DisplayName) : Loc.Format(Strings.Mail_UndoMovedMany, ids.Count, target.DisplayName));
    }

    private void OfferUndo(LastMove move, string text)
    {
        _undoCts?.Cancel();
        var cts = _undoCts = new CancellationTokenSource();
        _lastMove = move;
        UndoText = text;
        _ = HideUndoAsync(cts.Token);
    }

    private async Task HideUndoAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(UndoOffered, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        DismissUndo();
    }

    /// <summary>The Undo offer goes (its time is up, or it was closed).</summary>
    [RelayCommand]
    private void DismissUndo()
    {
        _undoCts?.Cancel();
        _lastMove = null;
        UndoText = null;
    }

    /// <summary>Moves the last moved or deleted mail back where it was, and shows it there again.</summary>
    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_lastMove is not { } last) return;
        DismissUndo();
        var restored = new HashSet<string>();
        try
        {
            foreach (var move in last.Moves)
            {
                var back = await Client.MoveItemsAsync(move.Ids, move.From.Id);
                restored.UnionWith(back.OfType<EwsItemId>().Select(i => i.Id));
                move.From.TotalCount += move.Ids.Count;
                move.From.UnreadCount += move.Unread;
                last.Target.TotalCount = Math.Max(0, last.Target.TotalCount - move.Ids.Count);
                last.Target.UnreadCount = Math.Max(0, last.Target.UnreadCount - move.Unread);
                if (move.From == Inbox) _knownInboxIds?.UnionWith(back.OfType<EwsItemId>().Select(i => i.Id));
            }
        }
        catch (EwsException ex)
        {
            ErrorMessage = ex.Message;
        }
        await LoadMessagesAsync(reset: true);
        if (Messages.FirstOrDefault(m => m.ItemIds.Any(i => restored.Contains(i.Id))) is { } row) SelectedMessage = row;
    }
}
