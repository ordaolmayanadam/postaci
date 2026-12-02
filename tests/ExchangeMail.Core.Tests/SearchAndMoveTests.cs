using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Mail search (filters, all folders, marked words) and moving mail (the folder list, Undo).</summary>
public class SearchAndMoveTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 48, 0, TimeSpan.FromHours(3));

    [Fact]
    public void Filters_are_added_to_the_words_searched_for()
    {
        Assert.Equal("report isread:false hasattachment:true", SearchQuery.Build(" report ", MailFilter.Unread | MailFilter.Attachments));
        Assert.Equal("importance:high isflagged:true", SearchQuery.Build("", MailFilter.Important | MailFilter.Flagged));
        Assert.Null(SearchQuery.Build("  ", MailFilter.None));
    }

    [Fact]
    public void Only_plain_words_are_marked()
    {
        Assert.Equal(["rapor", "yıl sonu"], SearchQuery.HighlightTerms("rapor from:ali \"yıl sonu\" -taslak OR hasattachment:yes a"));
        Assert.Equal(["ekim"], SearchQuery.HighlightTerms("subject:\"bütçe planı\" ekim"));
        Assert.Empty(SearchQuery.HighlightTerms(null));
    }

    [Fact]
    public void Words_are_marked_where_a_word_starts()
    {
        // As Exchange matches: "rapor" finds "raporu", case ignored, not inside a word.
        Assert.Equal([(16, 5)], SearchQuery.HighlightRanges("Ekim ayı masraf raporu", ["rapor"]));
        Assert.Equal([(0, 5)], SearchQuery.HighlightRanges("RAPOR", ["rapor"]));
        Assert.Empty(SearchQuery.HighlightRanges("Daporlar", ["por"]));
        // Overlapping matches are joined into one mark.
        Assert.Equal([(0, 9)], SearchQuery.HighlightRanges("operasyon", ["oper", "operasyon"]));
        Assert.Equal([(0, 3), (8, 3)], SearchQuery.HighlightRanges("abc def abc", ["abc"]));
    }

    [Fact]
    public async Task A_search_in_several_folders_is_merged_newest_first()
    {
        var a = Folder("a");
        var b = Folder("b");
        // Folder a: 10:00, 8:00, 6:00, 4:00; b: 9:00, 7:00 (pages of two, so more is fetched as needed).
        var items = new Dictionary<string, List<MailSummary>>
        {
            ["a"] = [Mail("a10", 10), Mail("a8", 8), Mail("a6", 6), Mail("a4", 4)],
            ["b"] = [Mail("b9", 9), Mail("b7", 7)],
        };
        var requests = 0;
        var search = new MergedSearch([a, b], (id, offset, size, _) =>
        {
            requests++;
            var all = items[id];
            var page = all.Skip(offset).Take(2).ToList();
            return Task.FromResult(new MailPage(page, all.Count, offset + page.Count, offset + page.Count >= all.Count));
        });

        var first = await search.NextAsync(3, TestContext.Current.CancellationToken);
        Assert.Equal(["a10", "b9", "a8"], first.Select(r => r.Item.ItemId.Id));
        Assert.Equal(b, first[1].Folder);
        Assert.Equal(6, search.TotalCount);
        Assert.True(search.HasMore);

        var rest = await search.NextAsync(10, TestContext.Current.CancellationToken);
        Assert.Equal(["b7", "a6", "a4"], rest.Select(r => r.Item.ItemId.Id));
        Assert.False(search.HasMore);
        Assert.Equal(3, requests); // a folder is asked again only when its next result could come next
    }

    [Fact]
    public void Move_offers_the_folders_mail_can_go_to()
    {
        var inbox = Folder("inbox", WellKnownFolder.Inbox);
        var drafts = Folder("drafts", WellKnownFolder.Drafts);
        var junk = Folder("junk", WellKnownFolder.JunkEmail);
        var deleted = Folder("deleted", WellKnownFolder.DeletedItems);
        var inDeleted = Folder("old", depth: 1);
        var outbox = Folder("outbox", WellKnownFolder.Outbox);
        var projects = Folder("projects");
        var routes = Folder("routes", depth: 1);
        var invoices = Folder("invoices");
        FolderViewModel[] folders = [inbox, drafts, junk, deleted, inDeleted, outbox, projects, routes, invoices];

        var targets = MoveTargets.All(folders, except: inbox);
        Assert.Equal([projects, routes, invoices, junk], targets);

        var entries = MoveTargets.Entries(targets, ["invoices", "gone"], "");
        Assert.Equal(["Recent", "invoices", "", "projects", "routes", "invoices", "", "junk"],
            entries.Select(e => e.IsSeparator ? "" : e.Folder?.Id ?? (e.IsHeader ? "Recent" : "?")));
        Assert.Equal(1, entries.Single(e => e.Folder == routes).Indent);

        Assert.Equal([routes], MoveTargets.Entries(targets, [], "rou").Select(e => e.Folder));
        Assert.False(MoveTargets.Entries(targets, [], "zzz").Single().IsFolder);
        Assert.Equal(["b", "a", "c"], MoveTargets.Remember(["a", "b", "c"], "b"));
        Assert.Equal(["d", "a", "b"], MoveTargets.Remember(["a", "b", "c"], "d"));
    }

    [Fact]
    public async Task Quick_filters_narrow_the_list_and_the_title_says_so()
    {
        var (vm, _, _) = await OpenAsync();
        vm.FilterUnread = true;
        await WaitUntil(() => !vm.IsLoadingList && vm.IsSearchActive);

        Assert.NotEmpty(vm.Messages);
        Assert.All(vm.Messages, m => Assert.False(m.IsRead));
        Assert.Equal("Gelen Kutusu", vm.ListTitle); // the interface is in Turkish in the tests
        Assert.Equal($"· Okunmamış · {vm.Messages.Count} sonuç", vm.ListTitleDetail);
        Assert.False(vm.ShowConversationToggle);

        vm.FilterUnread = false;
        await WaitUntil(() => !vm.IsLoadingList && !vm.IsSearchActive);
        Assert.Equal("", vm.ListTitleDetail);
    }

    [Fact]
    public async Task A_search_in_all_folders_shows_where_each_result_is()
    {
        var (vm, _, _) = await OpenAsync();
        vm.SearchText = "meeting agenda";
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Messages.Count); // the inbox
        Assert.All(vm.Messages, m => Assert.False(m.HasResultFolder));
        Assert.Equal("“meeting agenda”", vm.ListTitle);
        Assert.Equal(["meeting", "agenda"], vm.HighlightTerms);

        vm.SearchScopeIndex = 1;
        await WaitUntil(() => !vm.IsLoadingList && vm.Messages.Count == 3);
        Assert.Contains(vm.Messages, m => m.ResultFolder?.WellKnown == WellKnownFolder.SentItems);
        Assert.Equal("· 3 sonuç", vm.ListTitleDetail);

        // Clearing the box ends the search.
        vm.SearchText = "";
        await WaitUntil(() => !vm.IsLoadingList && !vm.IsSearchActive);
        Assert.Equal("Gelen Kutusu", vm.ListTitle); // the interface is in Turkish in the tests
        Assert.All(vm.Messages, m => Assert.False(m.HasResultFolder));
    }

    [Fact]
    public async Task A_move_can_be_undone()
    {
        var (vm, mailbox, preferences) = await OpenAsync();
        var row = vm.Messages.First(m => m.Subject == "October expense report");
        var invoices = vm.Folders.First(f => f.Id == "invoices");
        var inboxCount = vm.Messages.Count;
        vm.SetSelection([row]);

        await vm.MoveToCommand.ExecuteAsync(invoices);

        Assert.Equal(inboxCount - 1, vm.Messages.Count);
        Assert.Equal("invoices", mailbox.Messages.Single(m => m.Subject == "October expense report").FolderId);
        Assert.Equal("“October expense report”, Invoices klasörüne taşındı", vm.UndoText);
        Assert.Equal(["invoices"], preferences.RecentMoveFolders);

        await vm.UndoCommand.ExecuteAsync(null);

        Assert.Equal("inbox", mailbox.Messages.Single(m => m.Subject == "October expense report").FolderId);
        Assert.Equal(inboxCount, vm.Messages.Count);
        Assert.Equal("October expense report", vm.SelectedMessage?.Subject);
        Assert.False(vm.HasUndo);
    }

    [Fact]
    public async Task A_delete_can_be_undone()
    {
        var (vm, mailbox, preferences) = await OpenAsync();
        var rows = vm.Messages.Take(2).ToList();
        var ids = rows.Select(r => r.Id.Id).ToList();
        vm.SetSelection(rows);

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.All(ids, id => Assert.Equal("deleteditems", mailbox.Messages.Single(m => m.Id == id).FolderId));
        Assert.Equal("2 ileti silindi", vm.UndoText);
        Assert.Empty(preferences.RecentMoveFolders); // Deleted Items is not offered by Move

        await vm.UndoCommand.ExecuteAsync(null);
        Assert.All(ids, id => Assert.Equal("inbox", mailbox.Messages.Single(m => m.Id == id).FolderId));
    }

    private static async Task<(MainViewModel Vm, DemoMailbox Mailbox, UserPreferences Preferences)> OpenAsync()
    {
        var mailbox = new DemoMailbox("en", Now);
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = "alex.morgan@harbor.example" });
        session.Preferences.ConversationView = false;
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        return (vm, mailbox, session.Preferences);
    }

    private static FolderViewModel Folder(string id, WellKnownFolder kind = WellKnownFolder.None, int depth = 0) =>
        new(new MailFolder { Id = id, DisplayName = id, WellKnown = kind }, depth);

    private static MailSummary Mail(string id, int hour) =>
        new(new EwsItemId(id, null), id, null, "", Now.Date.AddHours(hour), true, false, Importance.Normal, "", "IPM.Note");

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
