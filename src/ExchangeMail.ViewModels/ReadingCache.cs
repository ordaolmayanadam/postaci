using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// Messages read lately, as the server sent them (with their conversation and inline pictures), so that opening one
/// again shows it at once. Only in memory: nothing of the mail is written to disk. Up to <paramref name="capacity"/>
/// messages and about <paramref name="maxChars"/> characters of text and pictures; the one used longest ago goes first.
/// </summary>
public sealed class ReadingCache(int capacity = 50, long maxChars = 40_000_000)
{
    /// <param name="InlineImages">The pictures in the body, already loaded: content id and data URI.</param>
    public sealed record Entry(MailDetail Detail, IReadOnlyList<ThreadMessage>? Thread, IReadOnlyList<(string ContentId, string Data)> InlineImages)
    {
        internal long Size { get; } = Detail.Body.Length
            + (Thread?.Sum(m => (long)m.Body.Length) ?? 0)
            + InlineImages.Sum(i => (long)i.Data.Length);
    }

    private readonly LinkedList<(string Key, Entry Entry)> _order = new(); // newest first
    private readonly Dictionary<string, LinkedListNode<(string Key, Entry Entry)>> _byKey = [];
    private long _size;

    public int Count => _byKey.Count;

    /// <summary>Whether the message is kept, without counting as a use.</summary>
    public bool Contains(string key) => _byKey.ContainsKey(key);

    public Entry? Get(string key)
    {
        if (!_byKey.TryGetValue(key, out var node)) return null;
        _order.Remove(node);
        _order.AddFirst(node);
        return node.Value.Entry;
    }

    public void Put(string key, Entry entry)
    {
        Remove(key);
        if (entry.Size > maxChars) return; // would push out everything else
        _byKey[key] = _order.AddFirst((key, entry));
        _size += entry.Size;
        while (_byKey.Count > capacity || _size > maxChars) Remove(_order.Last!.Value.Key);
    }

    /// <summary>The message is kept under a new key: its change key changed with something that doesn't change what is
    /// shown (its read state, set here).</summary>
    public void Rekey(string from, string to)
    {
        if (from == to || !_byKey.TryGetValue(from, out var node)) return;
        Remove(to);
        _byKey.Remove(from);
        node.Value = (to, node.Value.Entry);
        _byKey[to] = node;
    }

    /// <summary>Kept conversations take the read state just set here (their unread messages show open).</summary>
    public void SetRead(IReadOnlyCollection<string> itemIds, bool isRead)
    {
        for (var node = _order.First; node is not null; node = node.Next)
        {
            if (node.Value.Entry.Thread is not { } thread || !thread.Any(m => itemIds.Contains(m.ItemId.Id))) continue;
            var updated = thread.Select(m => itemIds.Contains(m.ItemId.Id) ? m with { IsRead = isRead } : m).ToList();
            node.Value = (node.Value.Key, node.Value.Entry with { Thread = updated });
        }
    }

    public void Clear()
    {
        _order.Clear();
        _byKey.Clear();
        _size = 0;
    }

    private void Remove(string key)
    {
        if (!_byKey.Remove(key, out var node)) return;
        _order.Remove(node);
        _size -= node.Value.Entry.Size;
    }
}
