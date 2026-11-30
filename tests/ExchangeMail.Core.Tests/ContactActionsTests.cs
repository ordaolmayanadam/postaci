using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Send a file to and schedule a meeting with the selected contact.</summary>
public class ContactActionsTests
{
    private static ContactsViewModel Contacts(out FakeEwsServer server)
    {
        server = new FakeEwsServer();
        return new ContactsViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
    }

    [Fact]
    public void The_actions_ask_for_the_selected_person()
    {
        var vm = Contacts(out _);
        var files = new List<MailboxAddress>();
        var meetings = new List<MailboxAddress>();
        vm.SendFileRequested += (_, person) => files.Add(person);
        vm.ScheduleRequested += (_, person) => meetings.Add(person);

        Assert.False(vm.SendFileCommand.CanExecute(null));
        vm.Selected = new ContactItemViewModel(new ContactInfo(null, "Elif Kaya", "elif@sirket.com", null, null, null, null, null));
        Assert.True(vm.SendFileCommand.CanExecute(null) && vm.ScheduleCommand.CanExecute(null));
        vm.SendFileCommand.Execute(null);
        vm.ScheduleCommand.Execute(null);

        Assert.Equal(new MailboxAddress("Elif Kaya", "elif@sirket.com"), Assert.Single(files));
        Assert.Equal("elif@sirket.com", Assert.Single(meetings).Address);
    }

    [Fact]
    public void A_contact_without_an_address_has_no_actions()
    {
        var vm = Contacts(out _);
        vm.Selected = new ContactItemViewModel(new ContactInfo(null, "Adressiz", null, null, null, null, null, null));
        Assert.False(vm.SendFileCommand.CanExecute(null));
        Assert.False(vm.ScheduleCommand.CanExecute(null));
    }

    [Fact]
    public void A_new_message_to_a_person_with_files()
    {
        var server = new FakeEwsServer();
        var main = new MainViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        ComposeViewModel? compose = null;
        main.ComposeRequested += (_, c) => compose = c;

        main.NewMailTo(new MailboxAddress("Elif Kaya", "elif@sirket.com"), [("teklif.pdf", new byte[] { 1, 2, 3 })]);

        Assert.NotNull(compose);
        Assert.Contains("elif@sirket.com", compose.To);
        Assert.Equal("teklif.pdf", Assert.Single(compose.Attachments).Name);
    }
}
