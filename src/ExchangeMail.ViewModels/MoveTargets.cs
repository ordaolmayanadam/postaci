using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// A line of the Move list: a folder (indented by <paramref name="Indent"/> levels), a heading, a separator, or a note
/// (a heading's look, as "no matching folder").
/// </summary>
public sealed record MoveEntry(FolderViewModel? Folder, string? Header = null, bool IsSeparator = false, int Indent = 0)
{
    public bool IsFolder => Folder is not null;
    public bool IsHeader => Header is not null;
    public string Text => Folder?.DisplayName ?? Header ?? "";
    public string Glyph => Folder?.Glyph ?? "";

    /// <summary>The left margin of a folder line.</summary>
    public double IndentWidth => Indent * 16;

    public override string ToString() => Text;
}

/// <summary>The folders offered by Move: the recently used ones first, the rest in folder order, searchable.</summary>
public static class MoveTargets
{
    /// <summary>Recently used folders remembered (and offered at the top).</summary>
    public const int RecentKept = 3;

    /// <summary>
    /// Where mail can be moved, in folder order with Junk Email last. Not Drafts or Outbox (their items are edited or
    /// on their way out), not Deleted Items or the folders in it (Delete does that), not <paramref name="except"/>
    /// (the open folder).
    /// </summary>
    public static IReadOnlyList<FolderViewModel> All(IEnumerable<FolderViewModel> folders, FolderViewModel? except)
    {
        var targets = new List<FolderViewModel>();
        FolderViewModel? junk = null;
        int? skipBelow = null;
        foreach (var folder in folders)
        {
            if (skipBelow is { } depth && folder.Depth > depth) continue;
            skipBelow = null;
            switch (folder.WellKnown)
            {
                case WellKnownFolder.DeletedItems:
                    skipBelow = folder.Depth;
                    continue;
                case WellKnownFolder.Drafts or WellKnownFolder.Outbox:
                    continue;
                case WellKnownFolder.JunkEmail:
                    if (folder != except) junk = folder;
                    continue;
            }
            if (folder != except) targets.Add(folder);
        }
        if (junk is not null) targets.Add(junk);
        return targets;
    }

    /// <summary>The remembered folders that are still there and offered, most recent first.</summary>
    public static IReadOnlyList<FolderViewModel> Recent(IReadOnlyList<FolderViewModel> targets, IEnumerable<string> recentIds) =>
        recentIds.Select(id => targets.FirstOrDefault(f => f.Id == id)).OfType<FolderViewModel>().Take(RecentKept).ToList();

    /// <summary>Folders whose name contains <paramref name="text"/> (ignoring case), those starting with it first.</summary>
    public static IReadOnlyList<FolderViewModel> Matching(IReadOnlyList<FolderViewModel> targets, string text)
    {
        text = text.Trim();
        if (text.Length == 0) return targets;
        return targets
            .Select(f => (Folder: f, At: f.DisplayName.IndexOf(text, StringComparison.CurrentCultureIgnoreCase)))
            .Where(m => m.At >= 0)
            .OrderBy(m => m.At == 0 ? 0 : 1)
            .Select(m => m.Folder)
            .ToList();
    }

    /// <summary>
    /// The lines of the Move list: with nothing typed, the recently used folders under their heading, then every
    /// folder (subfolders indented) with Junk Email set apart at the end; with <paramref name="filter"/> typed, the
    /// matching folders only, or a line saying there are none.
    /// </summary>
    public static IReadOnlyList<MoveEntry> Entries(IReadOnlyList<FolderViewModel> targets, IEnumerable<string> recentIds, string filter)
    {
        if (filter.Trim().Length > 0)
        {
            var found = Matching(targets, filter);
            return found.Count == 0 ? [new MoveEntry(null, Strings.Mail_MoveNoMatch)] : found.Select(f => new MoveEntry(f)).ToList();
        }

        var entries = new List<MoveEntry>();
        var recent = Recent(targets, recentIds);
        if (recent.Count > 0)
        {
            entries.Add(new MoveEntry(null, Strings.Mail_MoveRecent));
            entries.AddRange(recent.Select(f => new MoveEntry(f)));
            entries.Add(new MoveEntry(null, IsSeparator: true));
        }
        foreach (var folder in targets)
        {
            if (folder.WellKnown == WellKnownFolder.JunkEmail && entries.Count > 0 && !entries[^1].IsSeparator)
                entries.Add(new MoveEntry(null, IsSeparator: true));
            entries.Add(new MoveEntry(folder, Indent: folder.WellKnown == WellKnownFolder.JunkEmail ? 0 : folder.Depth));
        }
        return entries;
    }

    /// <summary>The remembered folders after a move to <paramref name="folderId"/>.</summary>
    public static List<string> Remember(IEnumerable<string> recentIds, string folderId) =>
        [.. new[] { folderId }.Concat(recentIds.Where(id => id != folderId)).Take(RecentKept)];
}
