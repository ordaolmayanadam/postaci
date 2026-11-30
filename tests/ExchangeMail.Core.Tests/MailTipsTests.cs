using System.Xml.Linq;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Recipient warnings in a new message: reading Exchange's MailTips and choosing what to say.</summary>
public class MailTipsTests
{
    private const string Response = """
        <m:GetMailTipsResponse ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:ResponseMessages>
          <m:MailTipsResponseMessageType ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
            <m:MailTips>
              <t:RecipientAddress><t:Name /><t:EmailAddress>elif@sirket.com</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType></t:RecipientAddress>
              <t:PendingMailTips />
              <t:OutOfOffice><t:ReplyBody><t:Message>&lt;p&gt;Yıllık izindeyim.&lt;/p&gt;</t:Message></t:ReplyBody>
                <t:Duration><t:StartTime>2026-11-30T08:00:00Z</t:StartTime><t:EndTime>2026-12-05T17:00:00Z</t:EndTime></t:Duration></t:OutOfOffice>
              <t:MailboxFull>true</t:MailboxFull>
              <t:TotalMemberCount>1</t:TotalMemberCount>
              <t:ExternalMemberCount>0</t:ExternalMemberCount>
              <t:MaxMessageSize>10485760</t:MaxMessageSize>
            </m:MailTips>
          </m:MailTipsResponseMessageType>
          <m:MailTipsResponseMessageType ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
            <m:MailTips>
              <t:RecipientAddress><t:EmailAddress>satis-tum@sirket.com</t:EmailAddress></t:RecipientAddress>
              <t:OutOfOffice><t:ReplyBody><t:Message /></t:ReplyBody></t:OutOfOffice>
              <t:CustomMailTip>Bu liste yalnızca duyurular içindir.</t:CustomMailTip>
              <t:TotalMemberCount>340</t:TotalMemberCount>
              <t:ExternalMemberCount>3</t:ExternalMemberCount>
              <t:DeliveryRestricted>true</t:DeliveryRestricted>
              <t:IsModerated>true</t:IsModerated>
            </m:MailTips>
          </m:MailTipsResponseMessageType>
          <m:MailTipsResponseMessageType ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
            <m:MailTips>
              <t:RecipientAddress><t:EmailAddress>yok@sirket.com</t:EmailAddress></t:RecipientAddress>
              <t:InvalidRecipient>true</t:InvalidRecipient>
            </m:MailTips>
          </m:MailTipsResponseMessageType>
        </m:ResponseMessages></m:GetMailTipsResponse>
        """;

    [Fact]
    public async Task Reads_every_tip_for_every_recipient()
    {
        var server = new FakeEwsServer().On("GetMailTips", Response);
        var tips = await server.CreateClient().GetMailTipsAsync("ben@sirket.com", ["elif@sirket.com", "satis-tum@sirket.com", "yok@sirket.com"], TestContext.Current.CancellationToken);

        var request = server.Request("GetMailTips");
        Assert.Equal(3, request.Descendants(XName.Get("Mailbox", FakeEwsServer.T)).Count());
        Assert.Contains("ExternalMemberCount", (string)request.Descendants(XName.Get("MailTipsRequested", FakeEwsServer.M)).Single());

        Assert.Equal(3, tips.Count);
        var elif = tips[0];
        Assert.Equal("elif@sirket.com", elif.Address);
        Assert.Equal("<p>Yıllık izindeyim.</p>", elif.OutOfOffice!.Message);
        Assert.True(elif.MailboxFull);
        Assert.Equal(10485760, elif.MaxMessageSize);
        var list = tips[1];
        Assert.Null(list.OutOfOffice);
        Assert.Equal((340, 3), (list.TotalMemberCount, list.ExternalMemberCount));
        Assert.Equal("Bu liste yalnızca duyurular içindir.", list.CustomTip);
        Assert.True(list.DeliveryRestricted && list.IsModerated);
        Assert.True(tips[2].InvalidRecipient);
    }

    private static RecipientMailTips Tip(string address, AutomaticReply? oof = null, bool full = false, string? custom = null, int? total = null,
        int? external = null, long? max = null, bool restricted = false, bool moderated = false, bool invalid = false) =>
        new(address, oof, full, custom, total, external, max, restricted, moderated, invalid);

    private static readonly IReadOnlyList<MailboxAddress> Names =
    [
        new MailboxAddress("Elif Kaya", "elif@sirket.com"),
        new MailboxAddress("Satış-Tüm", "satis-tum@sirket.com"),
    ];

    [Fact]
    public void Says_what_matters_with_names()
    {
        var lines = MailTipsText.Lines(
        [
            Tip("elif@sirket.com", new AutomaticReply("<p>Yıllık izindeyim.</p>", null, new DateTimeOffset(2026, 12, 5, 17, 0, 0, TimeSpan.Zero))),
            Tip("satis-tum@sirket.com", total: 340, external: 3),
            Tip("ali@ornekfirma.example", total: 1, external: 1),
        ], Names, messageBytes: 0);

        Assert.Equal(4, lines.Count);
        Assert.StartsWith("Elif Kaya otomatik yanıt veriyor", lines[0]);
        Assert.Contains("Yıllık izindeyim.", lines[0]);
        Assert.DoesNotContain("<p>", lines[0]);
        Assert.Contains(lines, l => l == "Satış-Tüm 340 kişiye gidiyor.");
        Assert.Contains(lines, l => l == "Satış-Tüm listesinde 3 kurum dışı kişi var.");
        Assert.Contains(lines, l => l == "ali@ornekfirma.example kurum dışında.");
    }

    [Fact]
    public void Small_lists_and_quiet_recipients_say_nothing() =>
        Assert.Empty(MailTipsText.Lines([Tip("ekip@sirket.com", total: 24, external: 0), Tip("can@sirket.com")], Names, 0));

    [Fact]
    public void Size_limit_only_when_exceeded()
    {
        Assert.Empty(MailTipsText.Lines([Tip("elif@sirket.com", max: 10_000_000)], Names, 9_000_000));
        Assert.Contains("çok büyük", Assert.Single(MailTipsText.Lines([Tip("elif@sirket.com", max: 10_000_000)], Names, 11_000_000)));
    }

    [Fact]
    public void Problems_come_first_and_the_list_is_capped()
    {
        var lines = MailTipsText.Lines(
        [
            Tip("a@sirket.com", invalid: true),
            Tip("b@sirket.com", full: true),
            Tip("c@sirket.com", restricted: true),
            Tip("d@sirket.com", moderated: true),
            Tip("e@sirket.com", custom: "Not"),
            Tip("f@sirket.com", total: 1, external: 1),
            Tip("g@sirket.com", total: 1, external: 1),
        ], [], 0);

        Assert.Equal(6, lines.Count);
        Assert.Equal("a@sirket.com adresi bulunamadı.", lines[0]);
        Assert.Equal("+2 uyarı daha", lines[^1]);
    }

    [Fact]
    public void Long_automatic_replies_are_shortened()
    {
        var line = Assert.Single(MailTipsText.Lines([Tip("elif@sirket.com", new AutomaticReply(new string('x', 500), null, null))], Names, 0));
        Assert.True(line.Length < 260, line);
        Assert.Contains("…", line);
    }
}

/// <summary>The new message asks Exchange about its recipients and shows the warnings.</summary>
public class MailTipsComposeTests
{
    private const string OneAway = """
        <m:GetMailTipsResponse ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:ResponseMessages>
          <m:MailTipsResponseMessageType ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
            <m:MailTips><t:RecipientAddress><t:EmailAddress>elif@sirket.com</t:EmailAddress></t:RecipientAddress>
              <t:OutOfOffice><t:ReplyBody><t:Message>İzindeyim.</t:Message></t:ReplyBody></t:OutOfOffice></m:MailTips>
          </m:MailTipsResponseMessageType>
        </m:ResponseMessages></m:GetMailTipsResponse>
        """;

    private static ComposeViewModel Compose(FakeEwsServer server) =>
        // Refreshed by hand: the typing delay would race with the test on a slow machine.
        new(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }), ComposeMode.New, null);

    [Fact]
    public async Task Shows_the_warnings_for_the_recipients()
    {
        var server = new FakeEwsServer().On("GetMailTips", OneAway);
        var vm = Compose(server);
        vm.To = "Elif Kaya <elif@sirket.com>; ali@";

        await vm.RefreshMailTipsAsync(TestContext.Current.CancellationToken);

        Assert.True(vm.HasMailTips);
        Assert.StartsWith("Elif Kaya otomatik yanıt veriyor", vm.MailTipsText);
        // Only complete addresses are asked about.
        Assert.Single(server.Request("GetMailTips").Descendants(XName.Get("Mailbox", FakeEwsServer.T)));
    }

    [Fact]
    public async Task The_same_recipients_are_not_asked_again()
    {
        var server = new FakeEwsServer().On("GetMailTips", OneAway);
        var vm = Compose(server);
        vm.To = "elif@sirket.com";
        await vm.RefreshMailTipsAsync(TestContext.Current.CancellationToken);
        vm.To = "ELIF@sirket.com; ";
        await vm.RefreshMailTipsAsync(TestContext.Current.CancellationToken);
        Assert.Single(server.Operations, "GetMailTips");
    }

    [Fact]
    public async Task No_recipients_no_warnings_and_errors_stay_quiet()
    {
        var server = new FakeEwsServer().On("GetMailTips", OneAway);
        var vm = Compose(server);
        vm.To = "elif@sirket.com";
        await vm.RefreshMailTipsAsync(TestContext.Current.CancellationToken);
        vm.To = "";
        await vm.RefreshMailTipsAsync(TestContext.Current.CancellationToken);
        Assert.False(vm.HasMailTips);

        var failing = Compose(new FakeEwsServer()); // no answer for GetMailTips
        failing.To = "elif@sirket.com";
        await failing.RefreshMailTipsAsync(TestContext.Current.CancellationToken);
        Assert.False(failing.HasMailTips);
        Assert.Null(failing.ErrorMessage);
    }
}
