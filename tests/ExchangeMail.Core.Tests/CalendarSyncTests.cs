using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The calendar keeping up with changes made elsewhere, without the Refresh button.</summary>
public class CalendarSyncTests
{
    private static (CalendarViewModel Calendar, DemoMailbox Mailbox, EwsClient Elsewhere) Calendar()
    {
        var mailbox = new DemoMailbox("tr");
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = mailbox.Me.Address });
        // Another client on the same mailbox (Outlook, a phone).
        return (new CalendarViewModel(session), mailbox, new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)));
    }

    [Fact]
    public async Task An_event_added_elsewhere_shows_up_at_the_next_check()
    {
        var (vm, _, elsewhere) = Calendar();
        await vm.InitializeAsync();
        var reloads = 0;
        vm.EventsReloaded += (_, _) => reloads++;
        var start = new DateTimeOffset(vm.GetRange().Start.AddDays(2).AddHours(7));

        await elsewhere.CreateAppointmentAsync(new NewAppointment { Subject = "Sabah kahvesi", Start = start, End = start.AddMinutes(30) },
            TestContext.Current.CancellationToken);
        await vm.BackgroundRefreshAsync();

        Assert.Contains(vm.Events, e => e.Event.Subject == "Sabah kahvesi");
        Assert.Contains(vm.Days.SelectMany(d => d), e => e.Event.Subject == "Sabah kahvesi");
        Assert.Equal(1, reloads); // the grid redraws once
    }

    [Fact]
    public async Task Nothing_is_redrawn_when_nothing_changed()
    {
        var (vm, _, _) = Calendar();
        await vm.InitializeAsync();
        var shown = vm.Events.ToList();
        var reloads = 0;
        vm.EventsReloaded += (_, _) => reloads++;

        await vm.BackgroundRefreshAsync();

        Assert.Equal(0, reloads);
        Assert.Equal(shown, vm.Events); // the same rows
    }

    [Fact]
    public async Task The_selected_event_stays_selected_with_its_details_when_another_changes()
    {
        var (vm, mailbox, _) = Calendar();
        await vm.InitializeAsync();
        var selected = vm.Events.First(e => !e.Event.IsRecurring);
        vm.SelectedEvent = selected;
        for (var i = 0; i < 50 && vm.Detail is null; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        var detail = vm.Detail;
        Assert.NotNull(detail);

        // Another event is renamed elsewhere.
        var other = mailbox.Events.First(e => e.Id != selected.Event.ItemId.Id && vm.Events.Any(v => v.Event.ItemId.Id == e.Id));
        mailbox.Events[mailbox.Events.IndexOf(other)] = other with { Subject = "Yeni ad" };
        await vm.BackgroundRefreshAsync();

        Assert.Contains(vm.Events, e => e.Event.Subject == "Yeni ad");
        Assert.Equal(selected.Event.ItemId, vm.SelectedEvent?.Event.ItemId);
        Assert.Same(detail, vm.Detail); // not read again, so the pane doesn't flicker
    }

    [Fact]
    public async Task The_details_come_back_when_the_list_dropped_the_selection_while_reloading()
    {
        var (vm, mailbox, _) = Calendar();
        await vm.InitializeAsync();
        var selected = vm.Events.First(e => !e.Event.IsRecurring);
        vm.SelectedEvent = selected;
        for (var i = 0; i < 50 && vm.Detail is null; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.NotNull(vm.Detail);
        // As the list view does: its items are cleared, so it clears the selection it is bound to.
        vm.Days.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) vm.SelectedEvent = null;
        };

        var other = mailbox.Events.First(e => e.Id != selected.Event.ItemId.Id && vm.Events.Any(v => v.Event.ItemId.Id == e.Id));
        mailbox.Events[mailbox.Events.IndexOf(other)] = other with { Subject = "Yeni ad" };
        await vm.BackgroundRefreshAsync();
        for (var i = 0; i < 50 && vm.Detail is null; i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        Assert.Equal(selected.Event.ItemId, vm.SelectedEvent?.Event.ItemId);
        Assert.Equal(selected.Event.ItemId.Id, vm.Detail?.Event.ItemId.Id);
    }

    [Fact]
    public async Task Changes_wait_while_an_event_is_being_dragged()
    {
        var (vm, mailbox, _) = Calendar();
        await vm.InitializeAsync();
        var dragging = true;
        vm.IsBusy = () => dragging;
        var removed = mailbox.Events.First(e => vm.Events.Any(v => v.Event.ItemId.Id == e.Id));
        mailbox.Events.Remove(removed);

        await vm.BackgroundRefreshAsync();
        Assert.Contains(vm.Events, e => e.Event.ItemId.Id == removed.Id);

        dragging = false;
        await vm.BackgroundRefreshAsync();
        Assert.DoesNotContain(vm.Events, e => e.Event.ItemId.Id == removed.Id);
    }

    [Fact]
    public async Task Nothing_is_read_before_the_calendar_was_opened()
    {
        var (vm, _, _) = Calendar();

        await vm.BackgroundRefreshAsync();

        Assert.Empty(vm.Events);
        Assert.False(await vm.ConcernsCalendarAsync([]));
    }

    [Fact]
    public async Task Only_changes_in_the_calendar_folder_concern_it()
    {
        const string calendarFolder = """
            <m:GetFolderResponse><m:ResponseMessages>
              <m:GetFolderResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Folders><t:CalendarFolder><t:FolderId Id="CAL" /></t:CalendarFolder></m:Folders></m:GetFolderResponseMessage>
            </m:ResponseMessages></m:GetFolderResponse>
            """;
        const string noEvents = """
            <m:FindItemResponse><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
              <m:RootFolder TotalItemsInView="0" IncludesLastItemInRange="true"><t:Items /></m:RootFolder>
            </m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>
            """;
        var server = new FakeEwsServer().On("FindItem", noEvents).On("GetFolder", calendarFolder);
        var vm = new CalendarViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        await vm.InitializeAsync();

        Assert.True(await vm.ConcernsCalendarAsync([new MailboxEvent(MailboxEventKind.Created, null, "CAL", null)]));
        Assert.True(await vm.ConcernsCalendarAsync([new MailboxEvent(MailboxEventKind.Moved, null, "INBOX", "CAL")])); // moved out of it
        Assert.False(await vm.ConcernsCalendarAsync([new MailboxEvent(MailboxEventKind.NewMail, null, "INBOX", null)]));
        Assert.True(await vm.ConcernsCalendarAsync([])); // after a reconnect anything may have changed
        Assert.Single(server.Requests, r => r.Name.LocalName == "GetFolder"); // the folder's id is read once
    }
}
