using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

public class MainViewModelTests
{
    private static readonly System.Xml.Linq.XNamespace Tns = FakeEwsServer.T;

    private const string WellKnown = """
        <m:GetFolderResponse><m:ResponseMessages>
          <m:GetFolderResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Folders><t:Folder><t:FolderId Id="ROOT" /></t:Folder></m:Folders></m:GetFolderResponseMessage>
          <m:GetFolderResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Folders><t:Folder><t:FolderId Id="INBOX" /></t:Folder></m:Folders></m:GetFolderResponseMessage>
        </m:ResponseMessages></m:GetFolderResponse>
        """;

    private const string Folders = """
        <m:FindFolderResponse><m:ResponseMessages><m:FindFolderResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:RootFolder><t:Folders>
            <t:Folder><t:FolderId Id="INBOX" /><t:ParentFolderId Id="ROOT" /><t:FolderClass>IPF.Note</t:FolderClass><t:DisplayName>Gelen Kutusu</t:DisplayName><t:TotalCount>2</t:TotalCount><t:UnreadCount>1</t:UnreadCount></t:Folder>
          </t:Folders></m:RootFolder>
        </m:FindFolderResponseMessage></m:ResponseMessages></m:FindFolderResponse>
        """;

    private static string Items(params (string Id, bool Read)[] items) =>
        $"""
        <m:FindItemResponse><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:RootFolder IndexedPagingOffset="{items.Length}" TotalItemsInView="{items.Length}" IncludesLastItemInRange="true"><t:Items>
            {string.Concat(items.Select(i => $"<t:Message><t:ItemId Id=\"{i.Id}\" ChangeKey=\"ck\" /><t:Subject>{i.Id}</t:Subject><t:DateTimeReceived>2026-10-20T08:00:00Z</t:DateTimeReceived><t:IsRead>{(i.Read ? "true" : "false")}</t:IsRead></t:Message>"))}
          </t:Items></m:RootFolder>
        </m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>
        """;

    private const string Counts = """
        <m:GetFolderResponse><m:ResponseMessages>
          <m:GetFolderResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Folders><t:Folder><t:FolderId Id="INBOX" /><t:TotalCount>3</t:TotalCount><t:UnreadCount>2</t:UnreadCount></t:Folder></m:Folders></m:GetFolderResponseMessage>
        </m:ResponseMessages></m:GetFolderResponse>
        """;

    [Fact]
    public async Task Background_refresh_prepends_new_mail_and_syncs_read_state()
    {
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindFolder", Folders)
            .On("FindItem", Items(("B", false), ("A", true)))
            .On("GetFolder", Counts)
            .On("FindItem", Items(("C", false), ("B", true), ("A", true)));
        var vm = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));

        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count == 2 && !vm.IsLoadingList);

        Assert.Equal(WellKnownFolder.Inbox, vm.SelectedFolder!.WellKnown);
        Assert.False(vm.IsListEmpty);
        IReadOnlyList<MailSummary>? notified = null;
        vm.NewMailArrived += (_, items) => notified = items;
        IReadOnlyCollection<string>? read = null;
        vm.MessagesRead += (_, ids) => read = ids;

        var added = await vm.BackgroundRefreshAsync();
        Assert.Equal(["B", "A"], read!); // B's notification can go: it was read in another client

        Assert.Equal(1, added);
        Assert.Equal(["C", "B", "A"], vm.Messages.Select(m => m.Id.Id));
        Assert.True(vm.Messages[1].IsRead); // B was read in another client
        Assert.Equal(2, vm.SelectedFolder.UnreadCount);
        Assert.Equal(2, vm.InboxUnreadCount);
        Assert.Equal("C", Assert.Single(notified!).ItemId.Id); // B and A were already in the inbox
    }

    private static string Detail(string id) => $"""
        <m:GetItemResponse><m:ResponseMessages><m:GetItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:Items><t:Message><t:ItemId Id="{id}" ChangeKey="ck2" /><t:Subject>{id}</t:Subject><t:Body BodyType="HTML">&lt;p&gt;x&lt;/p&gt;</t:Body><t:IsRead>true</t:IsRead></t:Message></m:Items>
        </m:GetItemResponseMessage></m:ResponseMessages></m:GetItemResponse>
        """;

    private const string MarkedRead = """
        <m:UpdateItemResponse><m:ResponseMessages><m:UpdateItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:Items><t:Message><t:ItemId Id="B" ChangeKey="ck3" /></t:Message></m:Items>
        </m:UpdateItemResponseMessage></m:ResponseMessages></m:UpdateItemResponse>
        """;

    private static async Task<(MainViewModel Vm, FakeEwsServer Server)> OpenInboxAsync(MarkAsReadMode mode)
    {
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindFolder", Folders)
            .On("FindItem", Items(("B", false), ("A", true)));
        var preferences = new UserPreferences { MarkAsRead = mode, MarkAsReadDelaySeconds = 1 };
        var vm = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }, preferences));
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count == 2 && !vm.IsLoadingList);
        return (vm, server);
    }

    [Fact]
    public async Task Started_from_a_notification_the_message_opens_once_the_inbox_is_loaded()
    {
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindFolder", Folders)
            .On("FindItem", Items(("B", true), ("A", true)))
            .On("GetItem", Detail("A"));
        var vm = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }))
        {
            OpenWhenLoaded = "A",
        };

        await vm.InitializeAsync();

        Assert.Equal("A", vm.SelectedMessage?.Id.Id);
        Assert.Null(vm.OpenWhenLoaded); // only once
        await WaitUntil(() => vm.Current is not null);
    }

    [Fact]
    public async Task A_poll_that_finds_the_list_loading_runs_again_once_it_has_loaded()
    {
        var loaded = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindFolder", Folders)
            .OnAsync("FindItem", () => loaded.Task) // the list is still loading while the poll runs
            .On("GetFolder", Counts)
            .On("FindItem", Items(("A", true))) // the poll's inbox check
            .On("GetFolder", Counts)
            .On("FindItem", Items(("C", false), ("A", true)));
        var vm = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        await vm.InitializeAsync();
        Assert.True(vm.IsLoadingList);

        Assert.Equal(0, await vm.BackgroundRefreshAsync());
        loaded.SetResult(FakeEwsServer.Xml(System.Net.HttpStatusCode.OK, FakeEwsServer.Envelope(Items(("A", true)))));

        await WaitUntil(() => vm.Messages.Count == 2);
        Assert.Equal("C", vm.Messages[0].Id.Id);
    }

    [Fact]
    public async Task Selecting_unread_mail_marks_it_read_when_mode_is_WhenSelected()
    {
        var (vm, server) = await OpenInboxAsync(MarkAsReadMode.WhenSelected);
        server.On("UpdateItem", MarkedRead).On("GetItem", Detail("B")).On("GetItem", Detail("A"));
        IReadOnlyCollection<string>? read = null;
        vm.MessagesRead += (_, ids) => read = ids;
        var before = server.Operations.Count();

        vm.SelectedMessage = vm.Messages[0];
        await WaitUntil(() => vm.Current is not null);
        await WaitUntil(() => server.Operations.Count(o => o == "GetItem") == 2);

        Assert.True(vm.Messages[0].IsRead);
        Assert.Equal(["B"], read!);
        Assert.Equal(0, vm.SelectedFolder!.UnreadCount);
        // The account's name is looked up alongside the first load; it is not part of opening the message. The second
        // GetItem reads the message under it ahead (A), without marking it read.
        Assert.Equal(["UpdateItem", "GetItem", "GetItem"], server.Operations.Skip(before).Where(o => o != "ResolveNames"));
        Assert.Equal("A", (string?)server.Requests.Last(r => r.Name.LocalName == "GetItem").Descendants((System.Xml.Linq.XNamespace)FakeEwsServer.T + "ItemId").Single().Attribute("Id"));
        Assert.Single(server.Operations, o => o == "UpdateItem");
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task The_read_button_says_what_it_will_do()
    {
        var (vm, server) = await OpenInboxAsync(MarkAsReadMode.Never);
        server.On("GetItem", Detail("B")).On("UpdateItem", MarkedRead);

        vm.SetSelection([vm.Messages[0]]); // B, unread
        Assert.True(vm.ToggleMarksRead);
        Assert.Equal((Strings.Mail_MarkRead, "Okundu yap (Ctrl+Q)"), (vm.ToggleReadLabel, vm.ToggleReadToolTip));

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await vm.ToggleReadCommand.ExecuteAsync(null);

        Assert.False(vm.ToggleMarksRead);
        Assert.Equal((Strings.Mail_MarkUnread, "Ctrl+U"), (vm.ToggleReadLabel, vm.ToggleReadShortcut));
        Assert.Contains(nameof(MainViewModel.ToggleReadLabel), changed);
        Assert.False(vm.MarkReadCommand.CanExecute(null));
        Assert.True(vm.MarkUnreadCommand.CanExecute(null));
    }

    [Fact]
    public async Task Selecting_unread_mail_leaves_it_unread_when_mode_is_Never()
    {
        var (vm, server) = await OpenInboxAsync(MarkAsReadMode.Never);
        server.On("GetItem", Detail("B"));

        vm.SelectedMessage = vm.Messages[0];
        await WaitUntil(() => vm.Current is not null);

        Assert.False(vm.Messages[0].IsRead);
        Assert.DoesNotContain("UpdateItem", server.Operations);
    }

    [Fact]
    public async Task Delayed_mode_marks_read_only_after_the_delay()
    {
        var (vm, server) = await OpenInboxAsync(MarkAsReadMode.AfterDelay);
        server.On("GetItem", Detail("B")).On("UpdateItem", MarkedRead);

        vm.SelectedMessage = vm.Messages[0];
        await WaitUntil(() => vm.Current is not null);
        Assert.False(vm.Messages[0].IsRead);

        await WaitUntil(() => vm.Messages[0].IsRead);
        Assert.Equal("UpdateItem", server.Operations.Last());
    }

    [Fact]
    public async Task Toggle_read_button_marks_unread_and_reports_no_error()
    {
        var (vm, server) = await OpenInboxAsync(MarkAsReadMode.Never);
        server.On("GetItem", Detail("A")).On("UpdateItem", MarkedRead);
        vm.SelectedMessage = vm.Messages[1];
        await WaitUntil(() => vm.Current is not null);

        await vm.ToggleReadCommand.ExecuteAsync(null);

        Assert.False(vm.Messages[1].IsRead);
        Assert.Equal(2, vm.SelectedFolder!.UnreadCount);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Send_receive_checks_for_new_mail_and_reports_failures()
    {
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindFolder", Folders)
            .On("FindItem", Items(("A", true)))
            .On("GetFolder", Counts)
            .On("FindItem", Items(("B", false), ("A", true)))
            .OnRaw("GetFolder", () => new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError) { Content = new StringContent("<html>Server Error</html>") });
        var vm = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count == 1 && !vm.IsLoadingList);

        await vm.SendReceiveCommand.ExecuteAsync(null);

        Assert.Equal(["B", "A"], vm.Messages.Select(m => m.Id.Id));
        Assert.Equal(2, vm.SelectedFolder!.UnreadCount);
        Assert.Null(vm.ErrorMessage);

        // Unlike the silent background poll, a manual check says why it failed.
        await vm.SendReceiveCommand.ExecuteAsync(null);
        Assert.StartsWith(Loc.Format(Strings.Mail_SendReceiveFailed, ""), vm.ErrorMessage);
    }

    private static string Ok(string operation, string inner = "") =>
        $"""<m:{operation}Response><m:ResponseMessages><m:{operation}ResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>{inner}</m:{operation}ResponseMessage></m:ResponseMessages></m:{operation}Response>""";

    private static async Task<(FakeEwsServer Server, MainViewModel Vm)> LoadThreeAsync(params (string Operation, string Body)[] then)
    {
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindFolder", Folders)
            .On("FindItem", Items(("C", false), ("B", false), ("A", true)));
        foreach (var (operation, body) in then) server.On(operation, body);
        var vm = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count == 3 && !vm.IsLoadingList);
        return (server, vm);
    }

    [Fact]
    public async Task Mark_as_read_on_a_notification_updates_the_row()
    {
        var (_, vm) = await LoadThreeAsync(("UpdateItem", Ok("UpdateItem", """<m:Items><t:Message><t:ItemId Id="B" ChangeKey="b2" /></t:Message></m:Items>""")));
        IReadOnlyCollection<string>? read = null;
        vm.MessagesRead += (_, ids) => read = ids;
        var unread = vm.SelectedFolder!.UnreadCount;

        await vm.MarkReadFromNotificationAsync("B");

        Assert.True(vm.Messages[1].IsRead);
        Assert.Equal("b2", vm.Messages[1].Id.ChangeKey);
        Assert.Equal(unread - 1, vm.SelectedFolder.UnreadCount);
        Assert.Equal(["B"], read!);
    }

    [Fact]
    public async Task Delete_on_a_notification_leaves_the_selection_alone()
    {
        var (server, vm) = await LoadThreeAsync(
            ("DeleteItem", Ok("DeleteItem")), ("GetFolder", Counts), ("FindItem", Items(("C", false), ("A", true))));
        vm.SetSelection([vm.Messages[0], vm.Messages[2]]);

        await vm.DeleteFromNotificationAsync("B");

        Assert.Equal("B", (string?)server.Request("DeleteItem").Descendants(Tns + "ItemId").Single().Attribute("Id"));
        Assert.Equal(["C", "A"], vm.Messages.Select(m => m.Id.Id));
        Assert.Equal(["C", "A"], vm.SelectedItems.Select(m => m.Id.Id));
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Several_selected_messages_are_deleted_with_one_request()
    {
        var (server, vm) = await LoadThreeAsync(("DeleteItem", Ok("DeleteItem")));

        vm.SetSelection([vm.Messages[0], vm.Messages[1]]);
        Assert.Null(vm.SelectedMessage);
        Assert.Null(vm.Current);
        Assert.Equal("2 öğe seçildi", vm.PlaceholderText);
        Assert.True(vm.DeleteCommand.CanExecute(null));

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["C", "B"], server.Request("DeleteItem").Descendants(Tns + "ItemId").Select(i => (string?)i.Attribute("Id")));
        Assert.Equal(["A"], vm.Messages.Select(m => m.Id.Id));
        Assert.Equal(0, vm.SelectedFolder!.UnreadCount); // both deleted messages were unread
        Assert.Same(vm.Messages[0], vm.SelectedMessage); // the next row takes the first removed row's place
        Assert.Equal([vm.Messages[0]], vm.SelectedItems);
    }

    [Fact]
    public async Task Dropped_messages_move_to_the_folder()
    {
        var (server, vm) = await LoadThreeAsync(("MoveItem", Ok("MoveItem")));
        var archive = new FolderViewModel(new MailFolder { Id = "ARCHIVE", DisplayName = "Arşiv" }, 0);

        await vm.MoveAsync([vm.Messages[1], vm.Messages[2]], archive);

        var request = server.Request("MoveItem");
        Assert.Equal("ARCHIVE", (string?)request.Descendants(Tns + "FolderId").Single().Attribute("Id"));
        Assert.Equal(["B", "A"], request.Descendants(Tns + "ItemId").Select(i => (string?)i.Attribute("Id")));
        Assert.Equal(["C"], vm.Messages.Select(m => m.Id.Id));
        Assert.Equal(1, archive.UnreadCount);
        Assert.Equal(2, archive.TotalCount);
    }

    [Fact]
    public async Task Mark_unread_and_mark_read_change_only_the_rows_that_differ()
    {
        var (server, vm) = await LoadThreeAsync(("UpdateItem", Ok("UpdateItem",
            """<m:Items><t:Message><t:ItemId Id="A" ChangeKey="a2" /></t:Message></m:Items>""")));
        vm.SetSelection([vm.Messages[1], vm.Messages[2]]);
        Assert.True(vm.MarkReadCommand.CanExecute(null));
        Assert.True(vm.MarkUnreadCommand.CanExecute(null));
        var unreadBefore = vm.SelectedFolder!.UnreadCount;

        await vm.MarkUnreadCommand.ExecuteAsync(null);

        // Only the read one is sent; now both are unread, so Mark unread has nothing left to do.
        var change = Assert.Single(server.Request("UpdateItem").Descendants(Tns + "ItemChange"));
        Assert.Equal("A", (string?)change.Descendants(Tns + "ItemId").Single().Attribute("Id"));
        Assert.False(vm.Messages[1].IsRead);
        Assert.False(vm.Messages[2].IsRead);
        Assert.Equal(unreadBefore + 1, vm.SelectedFolder.UnreadCount);
        Assert.False(vm.MarkUnreadCommand.CanExecute(null));
        Assert.True(vm.MarkReadCommand.CanExecute(null));
    }

    [Fact]
    public async Task Toggling_a_mixed_selection_marks_everything_read()
    {
        var (server, vm) = await LoadThreeAsync(("UpdateItem", Ok("UpdateItem",
            """<m:Items><t:Message><t:ItemId Id="B" ChangeKey="b2" /></t:Message></m:Items></m:UpdateItemResponseMessage><m:UpdateItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Items><t:Message><t:ItemId Id="A" ChangeKey="a2" /></t:Message></m:Items>""")));

        vm.SetSelection([vm.Messages[1], vm.Messages[2]]);
        await vm.ToggleReadCommand.ExecuteAsync(null);

        Assert.Equal(2, server.Request("UpdateItem").Descendants(Tns + "ItemChange").Count());
        Assert.True(vm.Messages[1].IsRead);
        Assert.True(vm.Messages[2].IsRead);
        Assert.Equal("b2", vm.Messages[1].Id.ChangeKey);
        Assert.Equal(0, vm.SelectedFolder!.UnreadCount);
    }

    // Messages received at the given hour of one day, newest first; isLast says whether the page ends the folder.
    private static string Dated(bool isLast, params (string Id, int Hour)[] items) =>
        $"""
        <m:FindItemResponse><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:RootFolder IndexedPagingOffset="{items.Length}" TotalItemsInView="{items.Length + (isLast ? 0 : 10)}" IncludesLastItemInRange="{(isLast ? "true" : "false")}"><t:Items>
            {string.Concat(items.Select(i => $"<t:Message><t:ItemId Id=\"{i.Id}\" ChangeKey=\"ck\" /><t:Subject>{i.Id}</t:Subject><t:DateTimeReceived>2026-10-20T{i.Hour:00}:00:00Z</t:DateTimeReceived><t:IsRead>true</t:IsRead></t:Message>"))}
          </t:Items></m:RootFolder>
        </m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>
        """;

    private const string NotFound =
        """<m:ResponseCode>ErrorItemNotFound</m:ResponseCode><m:MessageText>The specified object was not found in the store.</m:MessageText>""";

    [Fact]
    public async Task A_poll_takes_out_messages_that_left_the_folder_elsewhere()
    {
        // B was deleted on another device while the app stayed open.
        var (_, vm) = await LoadThreeAsync(("GetFolder", Counts), ("FindItem", Items(("C", false), ("A", true))));

        await vm.BackgroundRefreshAsync();

        Assert.Equal(["C", "A"], vm.Messages.Select(m => m.Id.Id));
    }

    [Fact]
    public async Task A_poll_keeps_older_rows_that_its_first_page_does_not_reach()
    {
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindFolder", Folders)
            .On("FindItem", Dated(true, ("X", 10), ("Y", 9), ("Z", 8)))
            .On("GetFolder", Counts)
            // The first page now ends at Y: X is gone; Z is older than the page and may simply be on the next one.
            .On("FindItem", Dated(false, ("W", 11), ("Y", 9)));
        var vm = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count == 3 && !vm.IsLoadingList);

        await vm.BackgroundRefreshAsync();

        Assert.Equal(["W", "Y", "Z"], vm.Messages.Select(m => m.Id.Id));
    }

    [Fact]
    public async Task The_open_message_stays_on_screen_when_it_left_the_folder_elsewhere()
    {
        var (_, vm) = await LoadThreeAsync(("UpdateItem", MarkedRead), ("GetItem", Detail("B")),
            ("GetFolder", Counts), ("FindItem", Items(("C", false), ("A", true))));
        vm.SelectedMessage = vm.Messages[1]; // B is unread: selecting it marks it read first
        await WaitUntil(() => vm.Current is not null);

        await vm.BackgroundRefreshAsync();

        Assert.Equal(["C", "B", "A"], vm.Messages.Select(m => m.Id.Id));
        Assert.Equal("B", vm.SelectedMessage?.Id.Id);
    }

    [Fact]
    public async Task Deleting_a_message_already_gone_elsewhere_just_takes_its_row_out()
    {
        var (server, vm) = await LoadThreeAsync(("DeleteItem", $"""
            <m:DeleteItemResponse><m:ResponseMessages>
              <m:DeleteItemResponseMessage ResponseClass="Error">{NotFound}</m:DeleteItemResponseMessage>
              <m:DeleteItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode></m:DeleteItemResponseMessage>
            </m:ResponseMessages></m:DeleteItemResponse>
            """));
        vm.SetSelection([vm.Messages[0], vm.Messages[1]]);

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["A"], vm.Messages.Select(m => m.Id.Id));
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Marking_a_message_already_gone_elsewhere_read_is_not_an_error()
    {
        var (_, vm) = await LoadThreeAsync(("UpdateItem", $"""
            <m:UpdateItemResponse><m:ResponseMessages>
              <m:UpdateItemResponseMessage ResponseClass="Error">{NotFound}</m:UpdateItemResponseMessage>
              <m:UpdateItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Items><t:Message><t:ItemId Id="B" ChangeKey="b2" /></t:Message></m:Items></m:UpdateItemResponseMessage>
            </m:ResponseMessages></m:UpdateItemResponse>
            """));
        vm.SetSelection([vm.Messages[0], vm.Messages[1]]);

        await vm.MarkReadCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal("b2", vm.Messages[1].Id.ChangeKey); // the change keys still match their rows
        Assert.True(vm.Messages[1].IsRead);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
