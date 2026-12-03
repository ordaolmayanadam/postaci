using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// A search in several folders, newest first across all of them, a page at a time. Exchange searches one folder per
/// request (searching several at once needs a search folder or a newer server), so each folder is searched on its own
/// and the results are merged: a folder's next results are fetched only when its newest unshown one could come next.
/// </summary>
public sealed class MergedSearch
{
    /// <summary>Results fetched from one folder per request.</summary>
    public const int FolderPageSize = 25;

    /// <summary>Folders searched at the same time.</summary>
    private const int Parallel = 4;

    private sealed class Source(FolderViewModel folder)
    {
        public FolderViewModel Folder { get; } = folder;
        public Queue<MailSummary> Waiting { get; } = new();
        public int Offset { get; set; }
        public int Total { get; set; }
        public bool Done { get; set; }
        public bool NeedsMore => Waiting.Count == 0 && !Done;
    }

    private readonly List<Source> _sources;
    private readonly Func<string, int, int, CancellationToken, Task<MailPage>> _find;

    /// <param name="find">Searches one folder: folder id, offset, page size.</param>
    public MergedSearch(IEnumerable<FolderViewModel> folders, Func<string, int, int, CancellationToken, Task<MailPage>> find)
    {
        _sources = folders.Select(f => new Source(f)).ToList();
        _find = find;
    }

    /// <summary>Results in all folders, as the folders searched so far report them (all of them after the first page).</summary>
    public int TotalCount => _sources.Sum(s => s.Total);

    public bool HasMore => _sources.Any(s => s.Waiting.Count > 0 || !s.Done);

    /// <summary>The next <paramref name="count"/> results (fewer at the end), newest first, with their folders.</summary>
    public async Task<IReadOnlyList<(MailSummary Item, FolderViewModel Folder)>> NextAsync(int count, CancellationToken ct)
    {
        var page = new List<(MailSummary, FolderViewModel)>();
        while (page.Count < count)
        {
            await FillAsync(ct);
            var next = _sources.Where(s => s.Waiting.Count > 0).MaxBy(s => s.Waiting.Peek().Received);
            if (next is null) break;
            page.Add((next.Waiting.Dequeue(), next.Folder));
        }
        return page;
    }

    /// <summary>Fetches the next results of every folder that has none waiting and may have more.</summary>
    private async Task FillAsync(CancellationToken ct)
    {
        var empty = _sources.Where(s => s.NeedsMore).ToList();
        if (empty.Count == 0) return;
        using var gate = new SemaphoreSlim(Parallel);
        await Task.WhenAll(empty.Select(async source =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var result = await _find(source.Folder.Id, source.Offset, FolderPageSize, ct);
                foreach (var item in result.Items) source.Waiting.Enqueue(item);
                source.Offset = result.NextOffset;
                source.Total = result.TotalCount;
                source.Done = result.IsLastPage || result.Items.Count == 0;
            }
            finally
            {
                gate.Release();
            }
        }));
    }
}
