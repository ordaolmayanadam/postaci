using System.Collections.ObjectModel;
using System.ComponentModel;

namespace ExchangeMail.ViewModels;

/// <summary>One day heading of the message list ("Bugün", "Dün", "Bu hafta"…) and the rows under it.</summary>
public sealed class MessageGroup(string key) : ObservableCollection<MessageItemViewModel>
{
    private string _key = key;

    /// <summary>The heading; renamed in place when the day turns, so its rows keep their place (and selection).</summary>
    public string Key
    {
        get => _key;
        set
        {
            if (_key == value) return;
            _key = value;
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Key)));
        }
    }

    public override string ToString() => Key;
}

/// <summary>
/// The message list under day headings, kept in step with the flat list (which the rest of the view model edits:
/// rows are inserted, moved and removed in place). Each change is applied to the groups as a few inserts, moves and
/// removes, never a reset, so the list keeps its scroll position and selection. Messages opened under a
/// conversation go under its heading, whatever their own date.
/// </summary>
public sealed class MessageGroups
{
    private readonly ObservableCollection<MessageItemViewModel> _rows;
    private readonly Func<DateTimeOffset> _now;
    private bool _paused;

    public MessageGroups(ObservableCollection<MessageItemViewModel> rows, Func<DateTimeOffset>? now = null)
    {
        _rows = rows;
        _now = now ?? (() => DateTimeOffset.Now);
        _rows.CollectionChanged += (_, _) =>
        {
            if (!_paused) Sync();
        };
        Sync();
    }

    public ObservableCollection<MessageGroup> Groups { get; } = [];

    /// <summary>
    /// True while rows go from one heading to another. A list control reports such a row as unselected (it leaves
    /// one group for another); that report is not the user's.
    /// </summary>
    public bool IsMovingRows { get; private set; }

    /// <summary>Holds the groups as they are while the list is edited in several steps; <see cref="Resume"/> applies them at once.</summary>
    public void Pause() => _paused = true;

    /// <inheritdoc cref="Sync"/>
    public bool Resume()
    {
        _paused = false;
        return Sync();
    }

    /// <summary>Brings the groups in line with the list (and the clock); true when a row went to another heading.</summary>
    public bool Sync()
    {
        var now = _now();
        var runs = new List<(string Key, List<MessageItemViewModel> Rows)>();
        foreach (var row in _rows)
        {
            var key = MailFormat.DayGroup((row.Parent ?? row).Summary.Received, now);
            if (runs.Count == 0 || runs[^1].Key != key) runs.Add((key, []));
            runs[^1].Rows.Add(row);
        }

        var was = new Dictionary<MessageItemViewModel, MessageGroup>(ReferenceEqualityComparer.Instance);
        foreach (var group in Groups)
            foreach (var row in group) was[row] = group;

        // Each heading keeps the group its rows are in already: renamed rather than replaced, rows stay put.
        var used = new HashSet<MessageGroup>(ReferenceEqualityComparer.Instance);
        var chosen = new List<MessageGroup>(runs.Count);
        foreach (var (key, rows) in runs)
        {
            var group = rows.Select(r => was.GetValueOrDefault(r)).FirstOrDefault(g => g is not null && !used.Contains(g))
                ?? new MessageGroup(key);
            used.Add(group);
            chosen.Add(group);
        }

        var moved = false;
        for (var i = 0; i < runs.Count && !moved; i++)
            moved = runs[i].Rows.Any(r => was.TryGetValue(r, out var g) && g != chosen[i]);

        IsMovingRows = moved;
        try
        {
            // Rows leave their old group before they join a new one, so none is ever in two.
            for (var i = 0; i < runs.Count; i++)
            {
                var keep = runs[i].Rows.ToHashSet(ReferenceEqualityComparer.Instance);
                for (var k = chosen[i].Count - 1; k >= 0; k--)
                    if (!keep.Contains(chosen[i][k])) chosen[i].RemoveAt(k);
            }
            Mirror(Groups, chosen);
            for (var i = 0; i < runs.Count; i++)
            {
                chosen[i].Key = runs[i].Key;
                Mirror(chosen[i], runs[i].Rows);
            }
        }
        finally
        {
            IsMovingRows = false;
        }
        if (moved) RowsMoved?.Invoke(this, EventArgs.Empty);
        return moved;
    }

    /// <summary>Rows went under another heading (see <see cref="IsMovingRows"/>).</summary>
    public event EventHandler? RowsMoved;

    /// <summary>Edits <paramref name="shown"/> into <paramref name="wanted"/> with removes, moves and inserts.</summary>
    private static void Mirror<T>(ObservableCollection<T> shown, IReadOnlyList<T> wanted) where T : class
    {
        var keep = wanted.ToHashSet(ReferenceEqualityComparer.Instance);
        for (var i = shown.Count - 1; i >= 0; i--)
            if (!keep.Contains(shown[i])) shown.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < shown.Count && ReferenceEquals(shown[i], wanted[i])) continue;
            var at = -1;
            for (var k = i + 1; k < shown.Count && at < 0; k++)
                if (ReferenceEquals(shown[k], wanted[i])) at = k;
            if (at >= 0) shown.Move(at, i);
            else shown.Insert(i, wanted[i]);
        }
    }
}
