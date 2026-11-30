using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>A name in a contact's organization chain opens that person in the Contacts page.</summary>
public class ContactsPersonTests
{
    private const string Found = """
        <m:ResolveNamesResponse><m:ResponseMessages><m:ResolveNamesResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:ResolutionSet TotalItemsInView="1" IncludesLastItemInRange="true"><t:Resolution>
            <t:Mailbox><t:Name>Can Demir</t:Name><t:EmailAddress>can@sirket.com</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType><t:MailboxType>Mailbox</t:MailboxType></t:Mailbox>
          </t:Resolution></m:ResolutionSet>
        </m:ResolveNamesResponseMessage></m:ResponseMessages></m:ResolveNamesResponse>
        """;

    [Fact]
    public async Task Someone_in_the_list_is_selected_there()
    {
        var server = new FakeEwsServer();
        var vm = new ContactsViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        vm.Contacts.Add(new ContactItemViewModel(new ContactInfo(null, "Elif Kaya", "elif@sirket.com", null, null, null, null, null)));
        vm.Contacts.Add(new ContactItemViewModel(new ContactInfo(null, "Can Demir", "can@sirket.com", null, null, null, null, null)));

        await vm.ShowPersonAsync(new MailboxAddress("Can Demir", "CAN@sirket.com"));

        Assert.Equal("Can Demir", vm.Selected?.DisplayName);
        Assert.Empty(server.Operations);
    }

    [Fact]
    public async Task Someone_else_is_looked_up_in_the_directory()
    {
        var server = new FakeEwsServer().On("ResolveNames", Found);
        var vm = new ContactsViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));

        await vm.ShowPersonAsync(new MailboxAddress("Can Demir", "can@sirket.com"));

        Assert.True(vm.IsDirectory);
        Assert.Equal("can@sirket.com", vm.SearchText);
        Assert.Equal("can@sirket.com", vm.Selected?.Email);
        Assert.Single(server.Operations, "ResolveNames");
    }
}
