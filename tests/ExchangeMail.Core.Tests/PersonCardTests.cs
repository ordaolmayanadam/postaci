using System.Globalization;
using System.Xml.Linq;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The person card's extras: automatic reply (MailTips), today's free/busy and distribution list members.</summary>
public class PersonCardTests
{
    private static readonly XNamespace T = FakeEwsServer.T;
    private static readonly XNamespace M = FakeEwsServer.M;

    private static string MailTips(string outOfOffice) => $"""
        <m:GetMailTipsResponse ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:ResponseMessages>
          <m:MailTipsResponseMessageType ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
            <m:MailTips>
              <t:RecipientAddress><t:Name /><t:EmailAddress>ayse@sirket.com</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType></t:RecipientAddress>
              <t:PendingMailTips />
              {outOfOffice}
            </m:MailTips>
          </m:MailTipsResponseMessageType>
        </m:ResponseMessages></m:GetMailTipsResponse>
        """;

    private const string Away = """
        <t:OutOfOffice><t:ReplyBody><t:Message>&lt;p&gt;5 Aralık'a kadar izindeyim.&lt;/p&gt;</t:Message></t:ReplyBody>
          <t:Duration><t:StartTime>2026-11-30T08:00:00Z</t:StartTime><t:EndTime>2026-12-05T17:00:00Z</t:EndTime></t:Duration></t:OutOfOffice>
        """;

    private static string Person(string name, string address, string mailboxType = "Mailbox") => $"""
        <m:ResolveNamesResponse><m:ResponseMessages><m:ResolveNamesResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:ResolutionSet TotalItemsInView="1" IncludesLastItemInRange="true"><t:Resolution>
            <t:Mailbox><t:Name>{name}</t:Name><t:EmailAddress>{address}</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType><t:MailboxType>{mailboxType}</t:MailboxType></t:Mailbox>
            <t:Contact><t:DisplayName>{name}</t:DisplayName></t:Contact>
          </t:Resolution></m:ResolutionSet>
        </m:ResolveNamesResponseMessage></m:ResponseMessages></m:ResolveNamesResponse>
        """;

    private const string Members = """
        <m:ExpandDLResponse><m:ResponseMessages><m:ExpandDLResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:DLExpansion TotalItemsInView="3" IncludesLastItemInRange="true">
            <t:Mailbox><t:Name>Ayşe Kaya</t:Name><t:EmailAddress>ayse@sirket.com</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType><t:MailboxType>Mailbox</t:MailboxType></t:Mailbox>
            <t:Mailbox><t:Name>Mert Can</t:Name><t:EmailAddress>mert@sirket.com</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType><t:MailboxType>Mailbox</t:MailboxType></t:Mailbox>
            <t:Mailbox><t:Name>Saha Ekibi</t:Name><t:EmailAddress>saha@sirket.com</t:EmailAddress><t:RoutingType>SMTP</t:RoutingType><t:MailboxType>PublicDL</t:MailboxType></t:Mailbox>
          </m:DLExpansion>
        </m:ExpandDLResponseMessage></m:ResponseMessages></m:ExpandDLResponse>
        """;

    [Fact]
    public async Task The_automatic_reply_comes_from_mail_tips()
    {
        var server = new FakeEwsServer().On("GetMailTips", MailTips(Away)).On("GetMailTips", MailTips(
            "<t:OutOfOffice><t:ReplyBody><t:Message /></t:ReplyBody></t:OutOfOffice>"));
        using var client = server.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var reply = await client.GetAutomaticReplyAsync("ben@sirket.com", "ayse@sirket.com", ct);

        Assert.Equal("<p>5 Aralık'a kadar izindeyim.</p>", reply?.Message);
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 17, 0, 0, TimeSpan.Zero), reply?.End);
        var request = server.Request("GetMailTips");
        Assert.Equal("ben@sirket.com", request.Element(M + "SendingAs")?.Element(T + "EmailAddress")?.Value);
        Assert.Equal("ayse@sirket.com", request.Element(M + "Recipients")?.Descendants(T + "EmailAddress").Single().Value);
        Assert.Equal("OutOfOfficeMessage", request.Element(M + "MailTipsRequested")?.Value);
        Assert.Null(await client.GetAutomaticReplyAsync("ben@sirket.com", "ayse@sirket.com", ct)); // no reply set
    }

    [Fact]
    public async Task A_distribution_list_expands_to_its_members()
    {
        var server = new FakeEwsServer().On("ExpandDL", Members);
        using var client = server.CreateClient();

        var list = await client.ExpandDistributionListAsync("ekip@sirket.com", TestContext.Current.CancellationToken);

        Assert.Equal(3, list.TotalCount);
        Assert.Equal(["Ayşe Kaya", "Mert Can", "Saha Ekibi"], list.Members.Select(m => m.Address.Display));
        Assert.Equal([false, false, true], list.Members.Select(m => m.IsGroup));
        Assert.Equal("ekip@sirket.com", server.Request("ExpandDL").Descendants(T + "EmailAddress").Single().Value);
    }

    [Fact]
    public async Task A_group_card_shows_its_members_instead_of_a_day_or_an_organization()
    {
        var server = new FakeEwsServer().On("ResolveNames", Person("Ekip", "ekip@sirket.com", "PublicDL")).On("ExpandDL", Members);
        var vm = new PersonCardViewModel(server.CreateClient(), "ben@sirket.com");

        await vm.LoadAsync(new MailboxAddress("Ekip", "ekip@sirket.com"));

        Assert.True(vm.Person?.IsDistributionList);
        Assert.Equal(3, vm.Members?.Members.Count);
        Assert.Equal(["ResolveNames", "ExpandDL"], server.Operations);
    }

    [Fact]
    public async Task A_person_card_shows_the_automatic_reply()
    {
        var server = new FakeEwsServer()
            .On("ResolveNames", Person("Ayşe Kaya", "ayse@sirket.com"))
            .On("GetUserAvailabilityRequest", "<m:GetUserAvailabilityResponse />") // no free/busy: no status line
            .On("GetMailTips", MailTips(Away));
        var vm = new PersonCardViewModel(server.CreateClient(), "ben@sirket.com");

        await vm.LoadAsync(new MailboxAddress("Ayşe Kaya", "ayse@sirket.com"));

        Assert.Equal("5 Aralık'a kadar izindeyim.", vm.AutomaticReplyText);
        Assert.Null(vm.Members);
    }

    [Fact]
    public void Today_reads_as_busy_away_or_free_with_the_time_that_matters()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var day = new DateTime(2026, 11, 30);
            DateTimeOffset At(int hour, int minute = 0)
            {
                var local = day.AddHours(hour).AddMinutes(minute);
                return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
            }
            BusyInterval Block(int from, int to, FreeBusyStatus status = FreeBusyStatus.Busy, int toMinute = 0) => new(At(from), At(to, toMinute), status);
            var end = At(24);

            // Back-to-back meetings are one stretch.
            Assert.Equal("Şu an meşgul · 15:30 sonrası müsait",
                PersonCardViewModel.TodayStatusText([Block(13, 15), Block(15, 15, toMinute: 30)], At(14), end));
            Assert.Equal("Bugün ofis dışında", PersonCardViewModel.TodayStatusText([Block(0, 24, FreeBusyStatus.OOF)], At(9), end));
            Assert.Equal("Şu an müsait · sıradaki toplantı 16:00",
                PersonCardViewModel.TodayStatusText([Block(9, 10), Block(16, 17, FreeBusyStatus.Tentative)], At(11), end));
            // Working elsewhere is not busy; a meeting already over doesn't count.
            Assert.Equal("Gün sonuna kadar müsait",
                PersonCardViewModel.TodayStatusText([Block(9, 10), Block(11, 18, FreeBusyStatus.WorkingElsewhere)], At(12), end));
            Assert.Equal("Gün sonuna kadar meşgul", PersonCardViewModel.TodayStatusText([Block(12, 24)], At(13), end));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Today_is_colored_by_what_the_person_is_doing_now()
    {
        var day = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset At(int hour) => day.AddHours(hour);
        BusyInterval Block(int from, int to, FreeBusyStatus status = FreeBusyStatus.Busy) => new(At(from), At(to), status);

        Assert.Equal(AttendanceKind.Accepted, PersonCardViewModel.TodayStatusKind([Block(16, 17)], At(11))); // free now, meeting later
        Assert.Equal(AttendanceKind.Declined, PersonCardViewModel.TodayStatusKind([Block(10, 12)], At(11)));
        Assert.Equal(AttendanceKind.Tentative, PersonCardViewModel.TodayStatusKind([Block(10, 12, FreeBusyStatus.Tentative)], At(11)));
        Assert.Equal(AttendanceKind.NoResponse, PersonCardViewModel.TodayStatusKind([Block(0, 24, FreeBusyStatus.OOF), Block(10, 12)], At(11)));
        Assert.Equal(AttendanceKind.Accepted, PersonCardViewModel.TodayStatusKind([Block(9, 18, FreeBusyStatus.WorkingElsewhere)], At(11)));
    }
}
