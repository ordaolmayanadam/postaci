using System.Xml.Linq;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// Messages read lately stay in memory and show again without asking the server; the message under the one shown is
/// read ahead, without marking it read.
/// </summary>
public class ReadingCacheTests
{
    /// <summary>Counts the requests to the demo mailbox by operation.</summary>
    private sealed class Counter(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly List<string> _operations = [];

        public int Count(string operation)
        {
            lock (_operations) return _operations.Count(o => o == operation);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            var op = XDocument.Parse(body).Root!.Elements().Last().Elements().First().Name.LocalName;
            lock (_operations) _operations.Add(op);
            return await base.SendAsync(request, ct);
        }
    }

    private static async Task<(MainViewModel Vm, Counter Counter)> LoadAsync(bool conversations = false)
    {
        var mailbox = new DemoMailbox("tr");
        var counter = new Counter(new DemoEwsHandler(mailbox));
        var client = new EwsClient(DemoEwsHandler.EwsUrl, counter) { ConnectionRetryDelays = [] };
        var vm = new MainViewModel(new MailSession(client, new AccountSettings { Email = mailbox.Me.Address },
            new UserPreferences { ConversationView = conversations }));
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 2 && !vm.IsLoadingList);
        return (vm, counter);
    }

    /// <summary>Plain messages (no invitations, no conversations), as the reading cache keeps them.</summary>
    private static List<MessageItemViewModel> Plain(MainViewModel vm) =>
        vm.Messages.Where(m => m.Parent is null && !m.CanExpand && m.Summary.ItemClass?.StartsWith("IPM.Schedule", StringComparison.Ordinal) != true).ToList();

    private static async Task ShowAsync(MainViewModel vm, MessageItemViewModel row)
    {
        vm.SetSelection([row]);
        await WaitUntil(() => !vm.IsLoadingMessage && vm.Current is { } c && c.Detail.ItemId.Id == row.Id.Id);
    }

    [Fact]
    public async Task A_message_read_before_shows_again_without_asking_the_server()
    {
        var (vm, counter) = await LoadAsync();
        var rows = Plain(vm);
        await ShowAsync(vm, rows[0]);
        await ShowAsync(vm, rows[2]);
        await Task.Delay(200, TestContext.Current.CancellationToken); // reading ahead settles
        var asked = counter.Count("GetItem");

        await ShowAsync(vm, rows[0]);

        Assert.Equal(asked, counter.Count("GetItem"));
        Assert.Equal(rows[0].Summary.Subject, vm.Current!.Detail.Subject);
    }

    [Fact]
    public async Task The_message_below_is_read_ahead_and_opens_without_a_wait()
    {
        var (vm, counter) = await LoadAsync();
        var rows = Plain(vm);
        var index = vm.Messages.IndexOf(rows[0]);
        var below = vm.Messages[index + 1];
        await ShowAsync(vm, rows[0]);
        await WaitUntil(() => counter.Count("GetItem") >= 2);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var asked = counter.Count("GetItem");

        vm.SetSelection([below]);

        Assert.False(vm.IsLoadingMessage); // shown at once, no loading ring
        await WaitUntil(() => vm.Current is { } c && c.Detail.ItemId.Id == below.Id.Id);
        Assert.Equal(asked, counter.Count("GetItem"));
    }

    [Fact]
    public async Task The_message_above_is_read_ahead_too()
    {
        var (vm, counter) = await LoadAsync();
        var plain = Plain(vm);
        var shown = plain.First(r => vm.Messages.IndexOf(r) > 0 && plain.Contains(vm.Messages[vm.Messages.IndexOf(r) - 1]));
        var above = vm.Messages[vm.Messages.IndexOf(shown) - 1];
        await ShowAsync(vm, shown);
        await WaitUntil(() => counter.Count("GetItem") >= 2); // itself, then the ones around it
        await Task.Delay(300, TestContext.Current.CancellationToken);
        var asked = counter.Count("GetItem");

        vm.SetSelection([above]);

        Assert.False(vm.IsLoadingMessage);
        await WaitUntil(() => vm.Current is { } c && c.Detail.ItemId.Id == above.Id.Id);
        Assert.Equal(asked, counter.Count("GetItem"));
    }

    [Fact]
    public async Task Reading_ahead_does_not_mark_the_message_read()
    {
        var (vm, counter) = await LoadAsync();
        var index = vm.Messages.ToList().FindIndex(m => m.Parent is null && vm.Messages.IndexOf(m) + 1 < vm.Messages.Count
            && !vm.Messages[vm.Messages.IndexOf(m) + 1].IsRead);
        Assert.True(index >= 0, "the demo inbox has an unread message under another one");
        var below = vm.Messages[index + 1];
        await ShowAsync(vm, vm.Messages[index]);
        await WaitUntil(() => counter.Count("GetItem") >= 2);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.False(below.IsRead);
    }

    [Fact]
    public async Task A_message_opened_again_takes_the_read_state_it_has_now()
    {
        var (vm, _) = await LoadAsync();
        var unread = Plain(vm).First(r => !r.IsRead);
        await ShowAsync(vm, unread);
        await WaitUntil(() => unread.IsRead); // marked read when selected
        await ShowAsync(vm, Plain(vm).First(r => r != unread));

        await ShowAsync(vm, unread);

        Assert.True(unread.IsRead);
    }

    private static MailDetail Detail(string id, string body = "<p>x</p>") =>
        new(new EwsItemId(id, "ck"), "Konu", null, [], [], [], null, null, body, true, true, Importance.Normal, []);

    [Fact]
    public void The_cache_keeps_the_messages_used_last()
    {
        var cache = new ReadingCache(capacity: 3);
        foreach (var id in new[] { "a", "b", "c" }) cache.Put(id, new ReadingCache.Entry(Detail(id), null, []));
        Assert.NotNull(cache.Get("a")); // used again: now the newest

        cache.Put("d", new ReadingCache.Entry(Detail("d"), null, []));

        Assert.Null(cache.Get("b"));
        Assert.NotNull(cache.Get("a"));
        Assert.NotNull(cache.Get("c"));
        Assert.NotNull(cache.Get("d"));
    }

    [Fact]
    public void The_cache_stays_under_its_size_counting_inline_pictures()
    {
        var cache = new ReadingCache(capacity: 50, maxChars: 1000);
        cache.Put("a", new ReadingCache.Entry(Detail("a"), null, [("p1", new string('x', 600))]));
        cache.Put("b", new ReadingCache.Entry(Detail("b"), null, [("p2", new string('x', 600))]));

        Assert.Null(cache.Get("a"));
        Assert.NotNull(cache.Get("b"));
    }

    [Fact]
    public void A_message_larger_than_the_whole_cache_is_not_kept()
    {
        var cache = new ReadingCache(capacity: 50, maxChars: 1000);
        cache.Put("a", new ReadingCache.Entry(Detail("a"), null, []));
        cache.Put("big", new ReadingCache.Entry(Detail("big", new string('x', 5000)), null, []));

        Assert.Null(cache.Get("big"));
        Assert.NotNull(cache.Get("a"));
    }

    [Fact]
    public void A_kept_message_moves_to_its_new_key_and_conversations_take_the_new_read_state()
    {
        var cache = new ReadingCache();
        cache.Put("m|a|1", new ReadingCache.Entry(Detail("a"), null, []));
        var thread = new[]
        {
            new ThreadMessage(new EwsItemId("t1", "1"), "S", null, [], null, "b", true, "", "IPM.Note", IsRead: false),
            new ThreadMessage(new EwsItemId("t2", "1"), "S", null, [], null, "b", true, "", "IPM.Note", IsRead: false),
        };
        cache.Put("c|x", new ReadingCache.Entry(Detail("t1"), thread, []));

        cache.Rekey("m|a|1", "m|a|2");
        cache.SetRead(new HashSet<string> { "t1" }, true);

        Assert.Null(cache.Get("m|a|1"));
        Assert.NotNull(cache.Get("m|a|2"));
        var kept = cache.Get("c|x")!.Thread!;
        Assert.True(kept[0].IsRead);
        Assert.False(kept[1].IsRead);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 150 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
