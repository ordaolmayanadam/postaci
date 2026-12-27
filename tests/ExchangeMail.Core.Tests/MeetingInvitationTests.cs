using System.Globalization;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The band of a meeting invitation in the reading pane: its meeting, the calendar at that time, the answer given.</summary>
public class MeetingInvitationTests
{
    // Times in this machine's zone, which the band shows them in.
    private static readonly TimeSpan Offset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 10, 29, 12, 0, 0));
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 10, 0, 0, Offset); // a Wednesday
    private static readonly MailboxAddress Organizer = new("Can Öztürk", "can@sirket.com");

    private static DateTimeOffset At(int day, double hour) => new DateTimeOffset(2026, 10, day, 0, 0, 0, Offset).AddHours(hour);

    private static MeetingInvitation Meeting(double startHour = 14, double hours = 1, string location = "Toplantı Odası 2") =>
        new(At(29, startHour), At(29, startHour + hours), false, location, Organizer, new EwsItemId("CAL1", "k"));

    private static CalendarEvent Event(string id, string subject, DateTimeOffset start, DateTimeOffset end,
        ResponseType response = ResponseType.Accept, FreeBusyStatus freeBusy = FreeBusyStatus.Busy, bool cancelled = false, bool allDay = false) =>
        new(new EwsItemId(id, "k"), subject, start, end, allDay, "", Organizer, response, true, cancelled, false, freeBusy);

    private static T InTurkish<T>(Func<T> read)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            return read();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void The_band_says_when_and_where_the_meeting_is()
    {
        var band = new MeetingInvitationViewModel(Meeting(14, 1.5), []);

        var (when, month, day) = InTurkish(() => (band.WhenText, band.MonthText, band.DayText));
        Assert.Equal("Perşembe 29 Ekim · 14:00 – 15:30", when.Replace(' ', ' '));
        Assert.Equal(("EKİ", "29"), (month, day)); // the month as on a calendar page, in Turkish capitals
        Assert.Equal("(1 sa 30 dk)", band.DurationText); // wraps whole
        Assert.Equal("Toplantı Odası 2 · Düzenleyen: Can Öztürk", band.PlaceText);
        Assert.Equal("Düzenleyen: Can Öztürk", new MeetingInvitationViewModel(Meeting(location: " "), []).PlaceText);
    }

    [Fact]
    public void An_all_day_meeting_says_so_without_a_duration()
    {
        var band = new MeetingInvitationViewModel(Meeting() with { Start = At(29, 0), End = At(30, 0), IsAllDay = true }, []);

        Assert.EndsWith("· Tüm gün", InTurkish(() => band.WhenText));
        Assert.Equal("", band.DurationText);
    }

    [Fact]
    public void The_time_is_free_when_only_the_meeting_itself_and_free_time_are_there()
    {
        var calendar = new[]
        {
            Event("CAL1", "Müşteri hazırlığı", At(29, 14), At(29, 15), ResponseType.NoResponseReceived), // the meeting itself
            Event("E2", "Fuar", At(29, 0), At(30, 0), freeBusy: FreeBusyStatus.Free, allDay: true),
            Event("E3", "Eski toplantı", At(29, 14), At(29, 15), cancelled: true),
            Event("E4", "Öncesi", At(29, 13), At(29, 14)), // ends as it starts
        };

        var band = new MeetingInvitationViewModel(Meeting(), calendar, now: Now);

        Assert.False(band.IsOver);
        Assert.True(band.Status.IsFree);
        Assert.Equal("Bu saatte takviminiz boş", band.Status.StatusText);
        Assert.Equal("AttendanceAcceptedDotStyle", band.Status.StatusDotStyle);
    }

    [Fact]
    public void A_conflict_names_the_first_event_and_counts_the_rest()
    {
        var calendar = new[]
        {
            Event("E3", "Rota demosu", At(29, 14.75), At(29, 16), freeBusy: FreeBusyStatus.Tentative),
            Event("E2", "Bütçe toplantısı", At(29, 13.5), At(29, 14.5)),
        };

        var band = new MeetingInvitationViewModel(Meeting(), calendar, now: Now);

        Assert.False(band.Status.IsFree);
        Assert.Equal("Çakışıyor:", band.Status.StatusText);
        Assert.Equal("Bütçe toplantısı", band.Status.ConflictSubject);
        Assert.Equal(" 13:30 – 14:30 ve 1 etkinlik daha", InTurkish(() => band.Status.ConflictDetail).Replace(' ', ' '));
        Assert.Equal("AttendanceTentativeDotStyle", band.Status.StatusDotStyle);
    }

    [Fact]
    public void A_meeting_that_is_over_says_so_instead_of_whether_the_time_is_free()
    {
        var other = Event("E2", "Bütçe toplantısı", At(29, 13.5), At(29, 14.5));

        var band = new MeetingInvitationViewModel(Meeting(), [other], now: At(29, 15));

        Assert.True(band.IsOver);
        Assert.Equal("Bu toplantının zamanı geçti", band.Status.StatusText);
        Assert.Equal(("", ""), (band.Status.ConflictSubject, band.Status.ConflictDetail)); // what it clashed with no longer matters
        Assert.Equal("AttendanceNoResponseDotStyle", band.Status.StatusDotStyle);
        Assert.Contains("Bu toplantının zamanı geçti", band.AccessibleName);
        Assert.True(band.ShowButtons); // it can still be answered
        Assert.False(new MeetingInvitationViewModel(Meeting(), [other], now: At(29, 14.5)).IsOver); // under way
    }

    [Fact]
    public void A_series_is_not_over_when_its_first_meeting_is()
    {
        var band = new MeetingInvitationViewModel(Meeting() with { IsSeries = true }, [], now: At(30, 9));

        Assert.False(band.IsOver);
        Assert.Equal("Bu saatte takviminiz boş", band.Status.StatusText);
    }

    [Theory]
    [InlineData("RecurringMaster", true)]
    [InlineData("Occurrence", false)]
    [InlineData("Single", false)]
    public async Task An_invitation_to_a_series_is_told_from_one_to_a_single_meeting(string type, bool series)
    {
        var server = new FakeEwsServer().On("GetItem", $"""
            <m:GetItemResponse><m:ResponseMessages><m:GetItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
              <m:Items><t:MeetingRequest><t:ItemId Id="MR" ChangeKey="k" /><t:Start>2026-10-29T11:00:00Z</t:Start><t:End>2026-10-29T12:00:00Z</t:End>
                <t:CalendarItemType>{type}</t:CalendarItemType></t:MeetingRequest></m:Items>
            </m:GetItemResponseMessage></m:ResponseMessages></m:GetItemResponse>
            """);
        using var client = server.CreateClient();

        var meeting = await client.GetMeetingInvitationAsync(new EwsItemId("MR", "k"), TestContext.Current.CancellationToken);

        Assert.Equal(series, meeting!.IsSeries);
        Assert.Contains("calendar:CalendarItemType", server.Request("GetItem").ToString());
    }

    [Fact]
    public void An_answer_given_elsewhere_shows_instead_of_the_buttons_until_changed()
    {
        // A recurring meeting's calendar shows an occurrence (another id): it is found by its times and organizer.
        var calendar = new[] { Event("OCC7", "Müşteri hazırlığı", At(29, 14), At(29, 15), ResponseType.Tentative) };
        var band = new MeetingInvitationViewModel(Meeting(), calendar);

        Assert.True(band.IsAnswered);
        Assert.False(band.ShowButtons);
        Assert.Equal("Belki dediniz, takviminizde", band.AnsweredText);
        Assert.True(band.Status.IsFree); // its own calendar item is no conflict
        Assert.Equal("OCC7", band.CalendarItemId);

        band.ChangeResponseCommand.Execute(null);

        Assert.False(band.IsAnswered);
        Assert.True(band.ShowButtons);
    }

    [Fact]
    public void Not_answered_yet_shows_the_buttons()
    {
        var band = new MeetingInvitationViewModel(Meeting(), [Event("CAL1", "Müşteri hazırlığı", At(29, 14), At(29, 15), ResponseType.NoResponseReceived)]);

        Assert.False(band.IsAnswered);
        Assert.True(band.ShowButtons);
    }

    [Fact]
    public async Task The_demo_invitation_is_for_a_meeting_in_the_calendar_and_answering_it_files_it_away()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = new DemoMailbox("en", Now);
        using var client = new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox));
        var invitation = (await client.FindItemsAsync("inbox", ct: ct)).Items.Single(m => m.ItemClass == "IPM.Schedule.Meeting.Request");

        var meeting = await client.GetMeetingInvitationAsync(invitation.ItemId, ct);

        Assert.NotNull(meeting);
        var calendarItem = mailbox.Events.Single(e => e.Id == meeting.CalendarItemId?.Id);
        Assert.Equal((calendarItem.Start, calendarItem.End, calendarItem.Location), (meeting.Start, meeting.End, meeting.Location));
        Assert.Equal(calendarItem.Organizer.Address, meeting.Organizer?.Address);
        var band = new MeetingInvitationViewModel(meeting, await client.FindAppointmentsAsync(meeting.Start, meeting.End, ct));
        Assert.True(band.ShowButtons);

        await client.RespondToMeetingAsync(invitation.ItemId, MeetingResponse.Accept, ct: ct);

        Assert.DoesNotContain((await client.FindItemsAsync("inbox", ct: ct)).Items, m => m.ItemId.Id == invitation.ItemId.Id);
        var answered = new MeetingInvitationViewModel(meeting, await client.FindAppointmentsAsync(meeting.Start, meeting.End, ct));
        Assert.True(answered.IsAnswered);
        Assert.Equal("Kabul ettiniz, takviminizde", answered.AnsweredText);
    }

    [Fact]
    public async Task Opening_an_invitation_shows_its_meeting_with_the_message()
    {
        var mailbox = new DemoMailbox("en", Now);
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = "alex.morgan@harbor.example" });
        session.Preferences.ConversationView = false;
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        MeetingInvitationViewModel? atFirstSight = null;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Current) && vm.Current is not null) atFirstSight = vm.Invitation; };

        vm.SetSelection([vm.Messages.First(m => m.IsMeeting)]);
        await WaitUntil(() => vm.Current is not null);

        Assert.True(vm.IsMeetingRequest);
        Assert.NotNull(atFirstSight); // there as the message shows, not filled in after
        Assert.Same(atFirstSight, vm.Invitation);

        vm.SetSelection([vm.Messages.First(m => !m.IsMeeting)]);
        await WaitUntil(() => vm.Current is { } c && !vm.IsMeetingRequest);
        Assert.Null(vm.Invitation);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
