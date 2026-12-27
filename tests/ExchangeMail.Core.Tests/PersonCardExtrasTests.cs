using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The person card's day strip, latest messages, and what your contacts know about someone outside the company.</summary>
public class PersonCardExtrasTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 13, 0, 0, TimeSpan.FromHours(3));
    private static DateTimeOffset At(double hour) => new DateTimeOffset(2026, 12, 2, 0, 0, 0, Now.Offset).AddHours(hour);

    private static readonly MailboxAddress Elif = new("Elif Yıldız", "elif.yildiz@kuzeylojistik.example");
    private static readonly MailboxAddress Kemal = new("Kemal Aksoy", "kemal.aksoy@denizyolu.example");

    private static EwsClient Demo(out DemoMailbox mailbox)
    {
        mailbox = new DemoMailbox("tr", Now);
        return new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox));
    }

    [Fact]
    public void The_strip_places_todays_blocks_between_8_and_18()
    {
        var strip = DayStrip.Of(
        [
            new BusyInterval(At(9), At(10), FreeBusyStatus.Busy),
            new BusyInterval(At(17), At(20), FreeBusyStatus.Tentative), // cut at the strip's end
            new BusyInterval(At(6), At(7), FreeBusyStatus.Busy), // before it
            new BusyInterval(At(11), At(12), FreeBusyStatus.Free),
            new BusyInterval(At(12), At(13), FreeBusyStatus.NoData),
        ], Now)!;

        Assert.Equal([(0.1, 0.2, FreeBusyStatus.Busy), (0.9, 1.0, FreeBusyStatus.Tentative)],
            strip.Blocks.Select(b => (Math.Round(b.From, 3), Math.Round(b.To, 3), b.Status)));
        Assert.Equal(0.5, strip.Now!.Value, 3);
    }

    [Fact]
    public void The_strip_has_no_mark_before_8_and_is_gone_after_18()
    {
        Assert.Null(DayStrip.Of([], At(7))!.Now);
        Assert.Null(DayStrip.Of([], At(18)));
    }

    [Fact]
    public async Task The_card_shows_the_last_three_messages_but_not_the_open_one()
    {
        using var client = Demo(out var mailbox);
        var all = mailbox.Messages.Where(m => m.From.Address == Elif.Address && (m.FolderId is "inbox" or "routes"))
            .OrderByDescending(m => m.Received).ToList();
        var card = new PersonCardViewModel(client, "ben@kuzeylojistik.example") { Now = () => Now, MailFolders = ["inbox", "routes"], ExceptMessageId = all[0].Id };

        await card.LoadAsync(Elif);

        Assert.Equal(all.Skip(1).Take(3).Select(m => m.Id), card.RecentMail.Select(m => m.ItemId.Id));
        Assert.False(card.IsLoadingRecentMail);
        Assert.NotNull(card.TodayStrip);
    }

    [Fact]
    public async Task Without_folders_no_messages_are_looked_for()
    {
        using var client = Demo(out _);
        var card = new PersonCardViewModel(client);

        await card.LoadAsync(Elif);

        Assert.Empty(card.RecentMail);
    }

    [Fact]
    public async Task Someone_outside_the_company_is_filled_in_from_your_contacts()
    {
        using var client = Demo(out var mailbox);
        var saved = mailbox.Contacts.Single(c => c.Person.Address == Kemal.Address);
        var card = new PersonCardViewModel(client);

        await card.LoadAsync(Kemal);

        Assert.False(card.IsInDirectory);
        Assert.Equal("Satın Alma Müdürü", card.Title);
        Assert.Equal("Denizyolu Taşımacılık", card.Organization);
        Assert.Equal(saved.Person.Mobile, card.Contact?.MobilePhone);

        await card.LoadAsync(new MailboxAddress("Biri", "biri@baska.example"));
        Assert.Null(card.Contact);
        Assert.Equal("", card.Title);
    }

    [Fact]
    public async Task Someone_added_to_your_contacts_is_known_the_next_time()
    {
        using var client = Demo(out _);
        var person = new MailboxAddress("Ece Tan", "ece.tan@baska.example");
        await client.CreateContactAsync(new NewContact { GivenName = "Ece", Surname = "Tan", Email = person.Address, JobTitle = "Mimar" },
            TestContext.Current.CancellationToken);
        var card = new PersonCardViewModel(client);

        await card.LoadAsync(person);

        Assert.Equal("Mimar", card.Title);
        Assert.Equal("Ece Tan", card.Contact?.DisplayName);
    }

    [Fact]
    public async Task A_contact_is_found_by_its_second_address_and_never_by_a_mere_resemblance()
    {
        static string Contacts(string email1, string email2) => $"""
            <m:FindItemResponse><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
              <m:RootFolder TotalItemsInView="1" IncludesLastItemInRange="true"><t:Items><t:Contact><t:ItemId Id="C1" ChangeKey="k" /><t:DisplayName>Ali Veli</t:DisplayName>
                <t:EmailAddresses><t:Entry Key="EmailAddress1">{email1}</t:Entry><t:Entry Key="EmailAddress2">{email2}</t:Entry></t:EmailAddresses>
              </t:Contact></t:Items></m:RootFolder>
            </m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>
            """;
        var server = new FakeEwsServer().On("FindItem", Contacts("ali@is.example", "Ali@ev.example")).On("FindItem", Contacts("ali@ev.example.org", ""));
        using var client = server.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal("Ali Veli", (await client.FindContactByAddressAsync("ali@ev.example", ct))?.DisplayName);
        Assert.Null(await client.FindContactByAddressAsync("ali@ev.example", ct));
    }

    private static async Task<(MainViewModel Vm, MailSession Session)> OpenMailAsync(DemoMailbox mailbox)
    {
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = "deniz.kaya@kuzeylojistik.example" });
        session.Preferences.ConversationView = false;
        session.Preferences.SearchAllFolders = false;
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        return (vm, session);
    }

    [Fact]
    public async Task Show_all_searches_every_folder_without_changing_where_you_search()
    {
        var mailbox = new DemoMailbox("tr", Now);
        var (vm, session) = await OpenMailAsync(mailbox);

        await vm.ShowMessagesFromAsync(Elif);

        Assert.True(vm.IsSearchActive);
        Assert.All(vm.Messages, m => Assert.Equal(Elif.Address, m.Summary.From?.Address));
        Assert.Contains(vm.Messages, m => m.ResultFolder?.Id == "routes");
        Assert.True(vm.SearchAllFolders);
        Assert.False(session.Preferences.SearchAllFolders);

        await vm.ClearSearchCommand.ExecuteAsync(null);
        Assert.False(vm.SearchAllFolders); // back to your own choice
    }

    [Fact]
    public async Task A_message_on_the_card_opens_in_the_list_or_else_among_the_persons_messages()
    {
        var mailbox = new DemoMailbox("tr", Now);
        var (vm, _) = await OpenMailAsync(mailbox);
        var listed = mailbox.Messages.First(m => m.FolderId == "inbox" && m.From.Address == Elif.Address);
        var elsewhere = mailbox.Messages.First(m => m.FolderId == "routes" && m.From.Address == Elif.Address);

        await vm.ShowMessagesFromAsync(Elif, listed.Id);
        Assert.False(vm.IsSearchActive);
        Assert.Equal(listed.Id, vm.SelectedMessage?.Summary.ItemId.Id);

        await vm.ShowMessagesFromAsync(Elif, elsewhere.Id);
        Assert.True(vm.IsSearchActive);
        Assert.Equal(elsewhere.Id, vm.SelectedMessage?.Summary.ItemId.Id);
    }

    [Fact]
    public async Task The_card_looks_in_the_inbox_and_the_open_folder()
    {
        var (vm, _) = await OpenMailAsync(new DemoMailbox("tr", Now));
        Assert.Equal([EwsClient.InboxFolder], vm.PersonMailFolders);

        vm.SelectedFolder = vm.Folders.First(f => f.Id == "routes");
        Assert.Equal([EwsClient.InboxFolder, "routes"], vm.PersonMailFolders);

        vm.SelectedFolder = vm.Folders.First(f => f.WellKnown == WellKnownFolder.SentItems); // only your own there
        Assert.Equal([EwsClient.InboxFolder], vm.PersonMailFolders);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
