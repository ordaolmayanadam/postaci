using System.Xml.Linq;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>A meeting's cancellation in the reading pane: said as such, and its meeting taken off the calendar.</summary>
public class MeetingCancellationTests
{
    private static readonly XNamespace T = FakeEwsServer.T;
    private static readonly XNamespace M = FakeEwsServer.M;

    private static readonly TimeSpan Offset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 10, 29, 12, 0, 0));
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 10, 0, 0, Offset);
    private static readonly MailboxAddress Organizer = new("Burak Şahin", "burak@sirket.com");

    private static DateTimeOffset At(double hour) => new DateTimeOffset(2026, 10, 29, 0, 0, 0, Offset).AddHours(hour);

    private static MeetingInvitation Meeting() => new(At(14), At(15), false, "Toplantı Odası 2", Organizer, new EwsItemId("CAL1", "k"));

    private static CalendarEvent Cancelled(string id) =>
        new(new EwsItemId(id, "k"), "İptal edildi: Tedarikçi değerlendirmesi", At(14), At(15), false, "", Organizer,
            ResponseType.Accept, true, true, false, FreeBusyStatus.Free);

    private static string Ok(string operation, string inner) =>
        $"""<m:{operation}Response><m:ResponseMessages><m:{operation}ResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>{inner}</m:{operation}ResponseMessage></m:ResponseMessages></m:{operation}Response>""";

    [Fact]
    public void While_the_meeting_is_in_the_calendar_the_band_offers_to_remove_it()
    {
        var band = new MeetingInvitationViewModel(Meeting(), [Cancelled("CAL1")], isCancellation: true);

        Assert.True(band.IsCancellation);
        Assert.True(band.CanRemoveFromCalendar);
        Assert.False(band.IsRemovedFromCalendar);
        // Nothing to answer, and no clash to report for a meeting that is not taking place.
        Assert.False(band.ShowButtons);
        Assert.False(band.IsAnswered);
        Assert.False(band.ShowStatus);
        Assert.StartsWith(Strings.Mail_MeetingCancelled, band.AccessibleName);

        band.MarkRemovedFromCalendar();

        Assert.False(band.CanRemoveFromCalendar);
        Assert.True(band.IsRemovedFromCalendar);
    }

    [Fact]
    public void A_meeting_already_off_the_calendar_shows_as_removed()
    {
        var band = new MeetingInvitationViewModel(Meeting(), [], isCancellation: true);

        Assert.False(band.CanRemoveFromCalendar);
        Assert.True(band.IsRemovedFromCalendar);
    }

    [Fact]
    public void An_invitation_still_asks_for_an_answer()
    {
        var band = new MeetingInvitationViewModel(Meeting(), []);

        Assert.False(band.IsCancellation);
        Assert.False(band.CanRemoveFromCalendar);
        Assert.False(band.IsRemovedFromCalendar);
        Assert.True(band.ShowButtons);
        Assert.True(band.ShowStatus);
    }

    [Fact]
    public async Task Removing_from_the_calendar_answers_the_cancellation_with_RemoveItem()
    {
        var server = new FakeEwsServer()
            .On("GetItem", Ok("GetItem", """<m:Items><t:MeetingCancellation><t:ItemId Id="MC" ChangeKey="FRESH" /></t:MeetingCancellation></m:Items>"""))
            .On("CreateItem", Ok("CreateItem", "<m:Items />"));
        using var client = server.CreateClient();

        await client.RemoveMeetingFromCalendarAsync(new EwsItemId("MC", "OLD"), TestContext.Current.CancellationToken);

        var create = server.Request("CreateItem");
        Assert.Equal("SaveOnly", (string?)create.Attribute("MessageDisposition")); // nothing is sent to the organizer
        var reference = create.Element(M + "Items")!.Element(T + "RemoveItem")!.Element(T + "ReferenceItemId")!;
        Assert.Equal(("MC", "FRESH"), ((string?)reference.Attribute("Id"), (string?)reference.Attribute("ChangeKey")));
    }

    [Fact]
    public async Task A_cancellation_without_the_meetings_times_takes_them_from_its_calendar_item()
    {
        // Servers before Exchange 2013 give a cancellation no Start or End, only its calendar item.
        var server = new FakeEwsServer()
            .On("GetItem", Ok("GetItem", """
                <m:Items><t:MeetingCancellation><t:ItemId Id="MC" ChangeKey="k" />
                  <t:AssociatedCalendarItemId Id="CAL1" ChangeKey="k" /></t:MeetingCancellation></m:Items>
                """))
            .On("GetItem", Ok("GetItem", """
                <m:Items><t:CalendarItem><t:ItemId Id="CAL1" ChangeKey="k" />
                  <t:Start>2026-10-29T11:00:00Z</t:Start><t:End>2026-10-29T12:00:00Z</t:End><t:IsAllDayEvent>false</t:IsAllDayEvent>
                  <t:Location>Toplantı Odası 2</t:Location>
                  <t:Organizer><t:Mailbox><t:Name>Burak Şahin</t:Name><t:EmailAddress>burak@sirket.com</t:EmailAddress></t:Mailbox></t:Organizer>
                </t:CalendarItem></m:Items>
                """));
        using var client = server.CreateClient();

        var meeting = await client.GetMeetingInvitationAsync(new EwsItemId("MC", "k"), TestContext.Current.CancellationToken);

        Assert.NotNull(meeting);
        Assert.Equal(new DateTimeOffset(2026, 10, 29, 11, 0, 0, TimeSpan.Zero), meeting.Start);
        Assert.Equal("Toplantı Odası 2", meeting.Location);
        Assert.Equal("burak@sirket.com", meeting.Organizer?.Address);
        Assert.Equal("CAL1", meeting.CalendarItemId?.Id);
    }

    [Fact]
    public async Task The_demo_cancellation_is_for_a_cancelled_meeting_that_removing_takes_off_the_calendar()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = new DemoMailbox("tr", Now);
        using var client = new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox));
        var cancellation = (await client.FindItemsAsync("inbox", ct: ct)).Items.Single(m => m.ItemClass == "IPM.Schedule.Meeting.Canceled");

        var meeting = await client.GetMeetingInvitationAsync(cancellation.ItemId, ct);

        Assert.NotNull(meeting);
        var calendar = await client.FindAppointmentsAsync(meeting.Start, meeting.End, ct);
        Assert.Contains(calendar, e => e.ItemId.Id == meeting.CalendarItemId?.Id && e.IsCancelled);

        await client.RemoveMeetingFromCalendarAsync(cancellation.ItemId, ct);

        Assert.DoesNotContain(await client.FindAppointmentsAsync(meeting.Start, meeting.End, ct), e => e.ItemId.Id == meeting.CalendarItemId?.Id);
    }

    [Fact]
    public async Task Opening_a_cancellation_shows_its_band_and_removing_the_meeting_says_so()
    {
        var mailbox = new DemoMailbox("tr", Now);
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = mailbox.Me.Address });
        session.Preferences.ConversationView = false;
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        var row = vm.Messages.First(m => m.Summary.ItemClass == "IPM.Schedule.Meeting.Canceled");
        Assert.Contains("toplantı iptali", row.AccessibleName);
        Assert.DoesNotContain("toplantı daveti", row.AccessibleName);

        vm.SetSelection([row]);
        await WaitUntil(() => vm.Current is not null && vm.Invitation is not null);

        Assert.True(vm.IsMeetingCancellation);
        Assert.False(vm.IsMeetingRequest); // no answers to give
        Assert.True(vm.ShowsMeetingBand);
        Assert.True(vm.Invitation!.CanRemoveFromCalendar);
        Assert.True(vm.RemoveFromCalendarCommand.CanExecute(null));

        await vm.RemoveFromCalendarCommand.ExecuteAsync(null);

        Assert.True(vm.Invitation!.IsRemovedFromCalendar);
        Assert.Equal(Strings.Meeting_RemovedFromCalendar, vm.StatusText);
        Assert.DoesNotContain(mailbox.Events, e => e.IsCancelled);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
