using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>An empty message list says why: the folder is empty (with its own icon and words), or the filters left nothing.</summary>
public class EmptyListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(3));

    private static async Task<(MainViewModel Vm, DemoMailbox Mailbox)> OpenAsync()
    {
        var mailbox = new DemoMailbox("tr", Now);
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = mailbox.Me.Address });
        session.Preferences.ConversationView = false;
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        return (vm, mailbox);
    }

    [Theory]
    [InlineData(WellKnownFolder.DeletedItems)]
    [InlineData(WellKnownFolder.Outbox)]
    public async Task An_empty_folder_shows_its_own_icon_and_words(WellKnownFolder kind)
    {
        var (vm, _) = await OpenAsync();
        var folder = vm.Folders.First(f => f.WellKnown == kind);

        vm.SelectedFolder = folder;
        await WaitUntil(() => !vm.IsLoadingList && vm.IsListEmpty);

        Assert.Equal(Loc.Format(Strings.Mail_FolderEmpty, folder.DisplayName), vm.EmptyListText);
        Assert.Equal(folder.Glyph, vm.EmptyListGlyph);
        Assert.True(vm.HasEmptyListDetail);
        Assert.Equal(kind == WellKnownFolder.DeletedItems ? Strings.Mail_EmptyDeletedItems : Strings.Mail_EmptyOutbox, vm.EmptyListDetail);
        Assert.False(vm.CanClearFilters);
        Assert.Equal("", vm.StatusText); // no "0 konuşma" under the empty state
    }

    [Fact]
    public async Task An_empty_folder_leaves_the_reading_pane_blank()
    {
        var (vm, _) = await OpenAsync();
        Assert.True(vm.ShowPlaceholder); // "Okumak için bir ileti seçin" while the list has messages
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SelectedFolder = vm.Folders.First(f => f.WellKnown == WellKnownFolder.DeletedItems);
        await WaitUntil(() => !vm.IsLoadingList && vm.IsListEmpty);

        // Nothing to choose: the list's own empty state says so, and the reading pane shows nothing.
        Assert.False(vm.ShowPlaceholder);
        Assert.Contains(nameof(MainViewModel.ShowPlaceholder), changed);

        vm.SelectedFolder = vm.Folders.First(f => f.WellKnown == WellKnownFolder.Inbox);
        await WaitUntil(() => !vm.IsLoadingList && vm.Messages.Count > 0);
        Assert.True(vm.ShowPlaceholder);
    }

    [Fact]
    public async Task A_filter_that_leaves_nothing_says_so_and_can_be_taken_off()
    {
        var (vm, _) = await OpenAsync();
        vm.SelectedFolder = vm.Folders.First(f => f.Id == "invoices");
        await WaitUntil(() => !vm.IsLoadingList && vm.Messages.Count > 0);
        Assert.All(vm.Messages, m => Assert.True(m.IsRead));

        vm.FilterUnread = true;
        await WaitUntil(() => !vm.IsLoadingList && vm.IsSearchActive && vm.IsListEmpty);

        Assert.Equal(Strings.Mail_NoUnread, vm.EmptyListText);
        Assert.Equal(Strings.Mail_AllRead, vm.EmptyListDetail);
        Assert.True(vm.CanClearFilters);
        Assert.Equal(Strings.Mail_ClearFilter, vm.ClearFiltersText);
        Assert.Equal("· " + Strings.Mail_FilterUnread, vm.ListTitleDetail); // no "0 sonuç": the empty state says it

        vm.FilterAttachments = true;
        await WaitUntil(() => !vm.IsLoadingList && vm.IsListEmpty);
        Assert.Equal(Strings.Mail_NoFilterMatch, vm.EmptyListText);
        Assert.Equal(Strings.Mail_ClearFilters, vm.ClearFiltersText);

        await vm.ClearFiltersCommand.ExecuteAsync(null);
        await WaitUntil(() => !vm.IsLoadingList && vm.Messages.Count > 0);
        Assert.Equal(MailFilter.None, vm.Filters);
        Assert.False(vm.IsSearchActive);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 150 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
