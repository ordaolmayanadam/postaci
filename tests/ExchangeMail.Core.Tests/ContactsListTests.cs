using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The contacts list: your contacts under their first letters, and the directory searched as you type.</summary>
public class ContactsListTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 10, 0, 0, TimeSpan.FromHours(3));

    private static ContactsViewModel Demo() =>
        new(new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(new DemoMailbox("en", Now))),
            new AccountSettings { Email = "alex.morgan@harbor.example" }))
        { TypingPause = TimeSpan.FromMilliseconds(10) };

    private static ContactItemViewModel Contact(string name) => new(new ContactInfo(null, name, null, null, null, null, null, null));

    [Fact]
    public void Your_contacts_go_under_their_first_letters()
    {
        var vm = new ContactsViewModel(new MailSession(new FakeEwsServer().CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        var can = Contact("Can Demir");

        foreach (var c in new[] { Contact("Ayşe Kaya"), can, Contact("cem Ak"), Contact("Elif Şahin"), Contact("3M Destek") }) vm.Contacts.Add(c);

        Assert.Equal(["#", "A", "C", "E"], vm.Groups.Select(g => g.Key));
        Assert.Equal(["Can Demir", "cem Ak"], vm.Groups.Single(g => g.Key == "C").Select(c => c.DisplayName)); // in the list's order
        Assert.All(vm.Groups, g => Assert.True(g.HasKey));

        vm.Contacts.Remove(vm.Contacts.Single(c => c.DisplayName == "Ayşe Kaya"));
        Assert.DoesNotContain(vm.Groups, g => g.Key == "A"); // an emptied letter goes
        vm.Contacts.Clear();
        Assert.Empty(vm.Groups);
    }

    [Fact]
    public async Task The_directory_is_searched_as_you_type_from_three_letters()
    {
        var vm = Demo();
        vm.SourceIndex = 1;
        await WaitUntil(() => !vm.IsLoading);

        vm.SearchText = "Em";
        await Task.Delay(80, TestContext.Current.CancellationToken);
        Assert.Empty(vm.Contacts); // too short to search as typed

        vm.SearchText = "Emma";
        await WaitUntil(() => vm.Contacts.Count > 0 && !vm.IsLoading);
        Assert.Contains(vm.Contacts, c => c.DisplayName == "Emma Clarke");
        Assert.Single(vm.Groups);
        Assert.False(vm.Groups[0].HasKey); // results have no letters

        vm.SearchText = "";
        await WaitUntil(() => vm.Contacts.Count == 0);
        Assert.Equal("", vm.StatusText);
    }

    [Fact]
    public async Task Your_own_contacts_are_not_searched_as_you_type()
    {
        var vm = Demo();
        await vm.InitializeAsync();
        var count = vm.Contacts.Count;

        vm.SearchText = "Emma";
        await Task.Delay(80, TestContext.Current.CancellationToken);

        Assert.Equal(count, vm.Contacts.Count); // Enter searches them
        Assert.All(vm.Groups, g => Assert.True(g.HasKey));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
