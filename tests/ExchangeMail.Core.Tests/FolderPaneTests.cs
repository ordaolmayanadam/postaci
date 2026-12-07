using System.Xml.Linq;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// The folder pane: a folder's menu (mark all read, empty), subfolders shown or hidden, the Outbox icon, and what the
/// empty reading pane says about the open folder.
/// </summary>
public class FolderPaneTests
{
    private static readonly XNamespace T = FakeEwsServer.T;
    private static readonly XNamespace M = FakeEwsServer.M;

    private static string Ok(string operation) =>
        $"""<m:{operation}Response><m:ResponseMessages><m:{operation}ResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode></m:{operation}ResponseMessage></m:ResponseMessages></m:{operation}Response>""";

    private static async Task<(MainViewModel Vm, DemoMailbox Mailbox)> LoadAsync(UserPreferences? preferences = null)
    {
        var mailbox = new DemoMailbox("tr");
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)),
            new AccountSettings { Email = mailbox.Me.Address }, preferences ?? new UserPreferences());
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        return (vm, mailbox);
    }

    private static FolderViewModel Folder(MainViewModel vm, string id) => vm.Folders.Single(f => f.Id == id);

    [Fact]
    public async Task Marking_a_folder_read_asks_once_without_read_receipts()
    {
        var server = new FakeEwsServer().On("MarkAllItemsAsRead", Ok("MarkAllItemsAsRead")).On("EmptyFolder", Ok("EmptyFolder"));
        using var client = server.CreateClient();

        await client.MarkAllReadAsync("F1", TestContext.Current.CancellationToken);
        await client.EmptyFolderAsync("F2", TestContext.Current.CancellationToken);

        var mark = server.Request("MarkAllItemsAsRead");
        Assert.Equal("true", (string?)mark.Element(M + "ReadFlag"));
        Assert.Equal("true", (string?)mark.Element(M + "SuppressReadReceipts"));
        Assert.Equal("F1", (string?)mark.Element(M + "FolderIds")!.Element(T + "FolderId")!.Attribute("Id"));
        // Like Outlook's Empty Folder: subfolders too, into the recoverable items rather than gone at once.
        var empty = server.Request("EmptyFolder");
        Assert.Equal("SoftDelete", (string?)empty.Attribute("DeleteType"));
        Assert.Equal("true", (string?)empty.Attribute("DeleteSubFolders"));
        Assert.Equal("F2", (string?)empty.Element(M + "FolderIds")!.Element(T + "FolderId")!.Attribute("Id"));
    }

    [Fact]
    public async Task Mark_all_read_clears_the_count_and_the_rows()
    {
        var (vm, mailbox) = await LoadAsync();
        var inbox = vm.SelectedFolder!;
        Assert.True(inbox.UnreadCount > 0);

        await vm.MarkFolderReadAsync(inbox);

        Assert.Equal(0, inbox.UnreadCount);
        Assert.All(vm.Messages, m => Assert.True(m.IsRead));
        Assert.All(mailbox.Messages.Where(m => m.FolderId == "inbox"), m => Assert.True(m.IsRead));
    }

    [Fact]
    public async Task Only_deleted_items_and_junk_can_be_emptied()
    {
        var (vm, mailbox) = await LoadAsync();
        Assert.True(MainViewModel.CanEmpty(Folder(vm, "junkemail")));
        Assert.True(MainViewModel.CanEmpty(Folder(vm, "deleteditems")));
        Assert.False(MainViewModel.CanEmpty(Folder(vm, "inbox")));

        var inboxCount = mailbox.Messages.Count(m => m.FolderId == "inbox");
        await vm.EmptyFolderAsync(Folder(vm, "inbox"));
        Assert.Equal(inboxCount, mailbox.Messages.Count(m => m.FolderId == "inbox"));

        Assert.Contains(mailbox.Messages, m => m.FolderId == "junkemail");
        await vm.EmptyFolderAsync(Folder(vm, "junkemail"));
        Assert.DoesNotContain(mailbox.Messages, m => m.FolderId == "junkemail");
        Assert.Equal(0, Folder(vm, "junkemail").UnreadCount);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Subfolders_hide_and_show_and_the_choice_is_kept()
    {
        var preferences = new UserPreferences();
        var (vm, _) = await LoadAsync(preferences);
        var projects = Folder(vm, "projects");
        var routes = Folder(vm, "routes");
        Assert.True(projects.HasChildren);
        Assert.False(routes.HasChildren);
        Assert.Same(projects, routes.Parent);
        Assert.Contains(routes, vm.VisibleFolders);

        vm.SetFolderExpanded(projects, false);
        Assert.DoesNotContain(routes, vm.VisibleFolders);
        Assert.Contains(routes, vm.Folders); // still a place to move mail to
        Assert.Equal(["projects"], preferences.CollapsedFolders);

        var (again, _) = await LoadAsync(preferences);
        Assert.False(Folder(again, "projects").IsExpanded);
        Assert.DoesNotContain(Folder(again, "routes"), again.VisibleFolders);

        again.SetFolderExpanded(Folder(again, "projects"), true);
        var shown = again.VisibleFolders.ToList();
        Assert.Equal(shown.IndexOf(Folder(again, "projects")) + 1, shown.IndexOf(Folder(again, "routes")));
        Assert.Empty(preferences.CollapsedFolders);
    }

    [Fact]
    public async Task A_closed_folder_shows_its_subfolders_unread_mail()
    {
        var (vm, _) = await LoadAsync();
        var projects = Folder(vm, "projects");
        var routes = Folder(vm, "routes");
        projects.UnreadCount = 1;
        routes.UnreadCount = 2;
        Assert.Equal("1", projects.UnreadText);

        vm.SetFolderExpanded(projects, false);
        Assert.Equal("3", projects.UnreadText);
        Assert.Contains(Strings.A11y_Collapsed, projects.AccessibleName);

        var changed = new List<string?>();
        projects.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        routes.UnreadCount = 0;
        Assert.Contains(nameof(FolderViewModel.UnreadText), changed);
        Assert.Equal("1", projects.UnreadText);
    }

    [Fact]
    public async Task Closing_the_folder_around_the_open_one_opens_it_and_opening_a_hidden_one_shows_it()
    {
        var (vm, _) = await LoadAsync();
        var projects = Folder(vm, "projects");
        var routes = Folder(vm, "routes");

        vm.SelectedFolder = routes;
        vm.SetFolderExpanded(projects, false);
        Assert.Same(projects, vm.SelectedFolder);

        vm.SelectedFolder = routes;
        Assert.True(projects.IsExpanded);
        Assert.Contains(routes, vm.VisibleFolders);
    }

    [Fact]
    public async Task The_empty_reading_pane_says_what_waits_in_the_folder()
    {
        var (vm, _) = await LoadAsync();
        var inbox = vm.SelectedFolder!;
        Assert.Equal(Strings.Mail_SelectItem, vm.PlaceholderText);
        Assert.Equal(Loc.Count(inbox.UnreadCount, Strings.Mail_FolderUnread_One, Strings.Mail_FolderUnread), vm.PlaceholderDetail);
        Assert.True(vm.CanOpenFirstUnread);

        var firstUnread = vm.Messages.First(m => !m.IsRead);
        vm.OpenFirstUnreadCommand.Execute(null);
        Assert.Same(firstUnread, vm.SelectedMessage);
        vm.SelectedMessage = null;

        await vm.MarkFolderReadAsync(inbox);
        Assert.Equal(Strings.Mail_FolderAllRead, vm.PlaceholderDetail);
        Assert.False(vm.CanOpenFirstUnread);

        // Sent mail is neither read nor unread.
        vm.SelectedFolder = Folder(vm, "sentitems");
        Assert.Equal("", vm.PlaceholderDetail);
        Assert.False(vm.HasPlaceholderDetail);
    }

    [Fact]
    public void The_outbox_has_an_envelope_with_an_arrow()
    {
        var outbox = FolderViewModel.Flatten([new MailFolder { Id = "o", DisplayName = "Outbox", WellKnown = WellKnownFolder.Outbox }]).Single();
        Assert.Equal("", outbox.Glyph);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
