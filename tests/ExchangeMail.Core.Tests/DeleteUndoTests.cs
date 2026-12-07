using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// Deleting a contact or an own event asks nothing and offers Undo, as deleting mail does; cancelling a meeting (the
/// attendees are told) still asks, with the action on its button.
/// </summary>
public class DeleteUndoTests
{
    private static MailSession Session(DemoMailbox mailbox) =>
        new(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = mailbox.Me.Address });

    /// <summary>The confirmations asked: (title, the action's button); each answered with <paramref name="answer"/>.</summary>
    private static Func<string, string, string, Task<bool>> Record(List<(string Title, string Confirm)> asked, bool answer) =>
        (title, _, confirm) =>
        {
            asked.Add((title, confirm));
            return Task.FromResult(answer);
        };

    private static async Task OpenAsync(CalendarViewModel vm, DemoMailbox mailbox, string subject)
    {
        using var client = new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox));
        var entry = vm.Events.First(e => e.Event.Subject == subject);
        vm.Detail = new CalendarDetailViewModel(await client.GetAppointmentAsync(entry.Event.ItemId, TestContext.Current.CancellationToken), allowRemoteContent: false);
    }

    [Fact]
    public async Task Deleting_a_contact_asks_nothing_and_undo_brings_it_back_selected()
    {
        var mailbox = new DemoMailbox("tr");
        var vm = new ContactsViewModel(Session(mailbox));
        await vm.SearchCommand.ExecuteAsync(null);
        var count = vm.Contacts.Count;
        vm.Selected = vm.Contacts.Single(c => c.DisplayName == "Kemal Aksoy");

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.DoesNotContain(vm.Contacts, c => c.DisplayName == "Kemal Aksoy");
        Assert.DoesNotContain(mailbox.Contacts, c => c.Person.Name == "Kemal Aksoy"); // in Deleted Items
        Assert.True(vm.Undo.IsOpen);
        Assert.Equal(Loc.Format(Strings.Mail_UndoDeleted, "Kemal Aksoy"), vm.Undo.Text);

        await vm.Undo.UndoCommand.ExecuteAsync(null);

        Assert.False(vm.Undo.IsOpen);
        Assert.Contains(mailbox.Contacts, c => c.Person.Name == "Kemal Aksoy");
        Assert.Equal(count, vm.Contacts.Count);
        Assert.Equal("Kemal Aksoy", vm.Selected?.DisplayName);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Deleting_an_own_event_asks_nothing_and_undo_puts_it_back()
    {
        var mailbox = new DemoMailbox("tr");
        var asked = new List<(string Title, string Confirm)>();
        var vm = new CalendarViewModel(Session(mailbox)) { ConfirmAsync = Record(asked, answer: true) };
        await vm.LoadAsync();
        await OpenAsync(vm, mailbox, "Lojistik Fuarı");

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Empty(asked);
        Assert.DoesNotContain(mailbox.Events, e => e.Subject == "Lojistik Fuarı");
        Assert.DoesNotContain(vm.Events, e => e.Event.Subject == "Lojistik Fuarı");
        Assert.Equal(Loc.Format(Strings.Mail_UndoDeleted, "Lojistik Fuarı"), vm.Undo.Text);

        await vm.Undo.UndoCommand.ExecuteAsync(null);

        Assert.False(vm.Undo.IsOpen);
        Assert.Contains(mailbox.Events, e => e.Subject == "Lojistik Fuarı");
        Assert.Contains(vm.Events, e => e.Event.Subject == "Lojistik Fuarı");
    }

    [Fact]
    public async Task Cancelling_a_meeting_still_asks_with_the_action_on_the_button_and_offers_no_undo()
    {
        var mailbox = new DemoMailbox("tr");
        var asked = new List<(string Title, string Confirm)>();
        var vm = new CalendarViewModel(Session(mailbox)) { ConfirmAsync = Record(asked, answer: false) };
        await vm.LoadAsync();
        await OpenAsync(vm, mailbox, "Kampanya planlaması");

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal([(Strings.Calendar_CancelMeetingTitle, Strings.Calendar_CancelMeetingTitle)], asked);
        Assert.Contains(mailbox.Events, e => e.Subject == "Kampanya planlaması"); // "Cancel" kept it

        vm.ConfirmAsync = Record(asked, answer: true);
        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.DoesNotContain(mailbox.Events, e => e.Subject == "Kampanya planlaması");
        Assert.False(vm.Undo.IsOpen); // the attendees were told: nothing to undo
    }

    [Fact]
    public async Task Moving_a_meeting_asks_with_send_update_on_the_button()
    {
        var mailbox = new DemoMailbox("tr");
        var asked = new List<(string Title, string Confirm)>();
        var vm = new CalendarViewModel(Session(mailbox)) { ConfirmAsync = Record(asked, answer: false) };
        await vm.LoadAsync();
        var entry = vm.Events.First(e => e.Event.Subject == "Kampanya planlaması");

        await vm.MoveAsync(entry, entry.Event.Start.LocalDateTime.AddHours(1));
        await vm.ResizeAsync(entry, entry.Event.End.LocalDateTime.AddMinutes(30));

        Assert.Equal([(Strings.Calendar_MoveMeetingTitle, Strings.Appointment_SendUpdate), (Strings.Calendar_ResizeMeetingTitle, Strings.Appointment_SendUpdate)], asked);
    }

    [Fact]
    public async Task Moving_to_a_distinguished_folder_names_it_and_returns_the_new_id()
    {
        var server = new FakeEwsServer().On("MoveItem",
            """<m:MoveItemResponse><m:ResponseMessages><m:MoveItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Items><t:Contact><t:ItemId Id="NEW" ChangeKey="CK" /></t:Contact></m:Items></m:MoveItemResponseMessage></m:ResponseMessages></m:MoveItemResponse>""");
        using var client = server.CreateClient();

        var moved = await client.MoveItemsToAsync([new EwsItemId("OLD", "x")], "deleteditems", TestContext.Current.CancellationToken);

        Assert.Equal([new EwsItemId("NEW", "CK")], moved);
        var target = server.Request("MoveItem").Descendants().Single(e => e.Name.LocalName == "ToFolderId").Elements().Single();
        Assert.Equal("DistinguishedFolderId", target.Name.LocalName);
        Assert.Equal("deleteditems", (string?)target.Attribute("Id"));
    }
}
