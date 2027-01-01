using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The card under an event's header: which parts it shows, and the line between them.</summary>
public class EventDetailCardTests
{
    private static CalendarDetailViewModel Detail(bool meeting, Attendee[]? attendees = null, AttachmentInfo[]? files = null) =>
        new(new CalendarEventDetail(
            new CalendarEvent(new EwsItemId("E", null), "Planlama", DateTimeOffset.Now, DateTimeOffset.Now.AddHours(1), false, "",
                new MailboxAddress("Selin", "selin@sirket.com"), meeting ? ResponseType.Accept : ResponseType.Organizer, meeting, false, false, FreeBusyStatus.Busy),
            "", true, attendees ?? [], [], Attachments: files),
            allowRemoteContent: false);

    private static readonly Attendee[] People = [new(new MailboxAddress("Can", "can@sirket.com"), ResponseType.Accept)];
    private static readonly AttachmentInfo[] Files = [new("1", "Sunum.pptx", null, null, 10, false, false)];

    [Fact]
    public void A_plain_appointment_has_no_card()
    {
        var detail = Detail(meeting: false);

        Assert.False(detail.HasPeople);
        Assert.False(detail.HasPrepCard);
    }

    [Fact]
    public void A_meeting_shows_its_people_without_lines()
    {
        var detail = Detail(meeting: true, People);

        Assert.True(detail.HasPrepCard);
        Assert.True(detail.HasPeople);
        Assert.True(detail.HasResponse);
        Assert.False(detail.ShowAttachmentsDivider);
    }

    [Fact]
    public void The_organizer_line_is_left_out_when_you_organize()
    {
        Assert.True(Detail(meeting: true, People).ShowOrganizer);
        Assert.False(Detail(meeting: false).ShowOrganizer); // MyResponse is Organizer
    }

    [Fact]
    public void The_organizer_comes_first_once_and_you_are_marked()
    {
        var attendees = new Attendee[]
        {
            new(new MailboxAddress("Can", "can@sirket.com"), ResponseType.Tentative),
            new(new MailboxAddress("Selin", "SELIN@sirket.com"), ResponseType.Organizer), // Exchange lists the organizer too
            new(new MailboxAddress("Ben", "ben@sirket.com"), ResponseType.Accept),
        };
        var detail = new CalendarDetailViewModel(new CalendarEventDetail(
            new CalendarEvent(new EwsItemId("E", null), "Planlama", DateTimeOffset.Now, DateTimeOffset.Now.AddHours(1), false, "Oda 1",
                new MailboxAddress("Selin", "selin@sirket.com"), ResponseType.Accept, true, false, false, FreeBusyStatus.Busy),
            "", true, attendees, []), allowRemoteContent: false, selfAddress: "ben@sirket.com");

        Assert.Equal(["Selin", "Can", "Ben"], detail.AttendeeMarks.Select(m => m.Name));
        Assert.Equal(["düzenleyen", "", "siz"], detail.AttendeeMarks.Select(m => m.Role));
        Assert.Equal("Oda 1 · Düzenleyen: Selin", detail.PlaceText);
        Assert.True(detail.IsAccepted);
        Assert.Equal(["1 belirsiz"], detail.AttendancePills.Select(p => p.Text).Where(t => t.Contains("belirsiz")));
    }

    [Fact]
    public void The_organizer_is_not_counted_as_silent()
    {
        // In an attendee's calendar Exchange lists the organizer among the attendees with an unknown answer.
        var detail = Detail(meeting: true,
        [
            new(new MailboxAddress("Selin", "selin@sirket.com"), ResponseType.Unknown),
            new(new MailboxAddress("Can", "can@sirket.com"), ResponseType.Unknown),
            new(new MailboxAddress("Ben", "ben@sirket.com"), ResponseType.Accept),
        ]);

        Assert.Equal(["1 kabul", "1 yanıt yok"], detail.AttendancePills.Select(p => p.Text));
        Assert.Equal("1 kabul, 1 yanıt yok", MeetingPrep.AttendanceText(detail.Source)); // the reminder's line
        Assert.Equal(3, detail.AttendeeMarks.Count);
    }

    [Fact]
    public async Task Pictures_in_the_description_are_loaded()
    {
        static string Ok(string operation, string inner) =>
            $"""<m:{operation}Response><m:ResponseMessages><m:{operation}ResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>{inner}</m:{operation}ResponseMessage></m:ResponseMessages></m:{operation}Response>""";
        static string Event(string more) => $"""
            <t:CalendarItem><t:ItemId Id="E1" ChangeKey="1" /><t:Subject>Planlama</t:Subject>{more}
              <t:Start>{DateTime.UtcNow:s}Z</t:Start><t:End>{DateTime.UtcNow.AddHours(1):s}Z</t:End></t:CalendarItem>
            """;
        static string File(string id, string name, string? cid, bool inline) =>
            $"""<t:FileAttachment><t:AttachmentId Id="{id}" /><t:Name>{name}</t:Name><t:ContentType>image/png</t:ContentType>{(cid is null ? "" : $"<t:ContentId>{cid}</t:ContentId>")}<t:Size>3</t:Size><t:IsInline>{(inline ? "true" : "false")}</t:IsInline></t:FileAttachment>""";
        var server = new FakeEwsServer()
            .On("FindItem", Ok("FindItem", $"""<m:RootFolder TotalItemsInView="1" IncludesLastItemInRange="true"><t:Items>{Event("")}</t:Items></m:RootFolder>"""))
            .On("GetItem", Ok("GetItem", $"""
                <m:Items>{Event("""<t:Body BodyType="HTML">&lt;p&gt;Gündem&lt;/p&gt;&lt;img src="cid:image003.png@01DD"&gt;&lt;img src="cid:plan@01DD"&gt;</t:Body>"""
                    + "<t:Attachments>" + File("P1", "image003.png", "image003.png@01DD", inline: true) + File("P2", "plan.png", "plan@01DD", inline: false)
                    + File("F1", "Sunum.png", null, inline: false) + "</t:Attachments>")}</m:Items>
                """))
            .On("GetAttachment", Ok("GetAttachment", """<m:Attachments><t:FileAttachment><t:AttachmentId Id="P1" /><t:Name>image003.png</t:Name><t:ContentType>image/png</t:ContentType><t:Content>AQID</t:Content></t:FileAttachment></m:Attachments>"""))
            .On("GetAttachment", Ok("GetAttachment", """<m:Attachments><t:FileAttachment><t:AttachmentId Id="P2" /><t:Name>plan.png</t:Name><t:ContentType>image/png</t:ContentType><t:Content>BAUG</t:Content></t:FileAttachment></m:Attachments>"""));
        var vm = new CalendarViewModel(new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        await vm.InitializeAsync();
        vm.SelectedEvent = null;
        var shown = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(vm.Detail) || vm.Detail is not { } opened) return;
            Assert.Contains("Gündem", opened.DisplayHtml); // the text does not wait for the pictures
            opened.PropertyChanged += (_, d) => shown += d.PropertyName == nameof(opened.DisplayHtml) ? 1 : 0;
        };

        vm.SelectedEvent = Assert.Single(vm.Events);
        for (var i = 0; i < 100 && shown == 0; i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        var html = vm.Detail!.DisplayHtml;
        Assert.Contains("data:image/png;base64,AQID", html);
        Assert.Contains("data:image/png;base64,BAUG", html);
        Assert.DoesNotContain("cid:", html);
        Assert.Equal(["Sunum.png"], vm.Detail.Attachments.Select(a => a.Name)); // pictures in the text are not files too
        Assert.Equal(1, shown);
    }

    [Fact]
    public void Your_own_meeting_says_you_organize_it_and_offers_no_answers()
    {
        var source = Detail(meeting: false).Source; // MyResponse is Organizer
        var meeting = source with { Event = source.Event with { IsMeeting = true, Location = "Oda 1" } };
        var appointment = source with { Event = source.Event with { Location = "Oda 1" } };

        var detail = new CalendarDetailViewModel(meeting, allowRemoteContent: false, selfAddress: "selin@sirket.com");

        Assert.Equal("Oda 1 · Düzenleyen sizsiniz", detail.PlaceText);
        Assert.False(detail.CanRespond);
        Assert.True(detail.CanEdit);
        Assert.Equal("düzenleyen · siz", detail.AttendeeMarks[0].Role);
        Assert.Equal("Oda 1", new CalendarDetailViewModel(appointment, allowRemoteContent: false).PlaceText); // no organizer for an appointment
    }

    [Fact]
    public void Whether_the_time_is_free_shows_only_while_your_answer_is_awaited()
    {
        var start = DateTimeOffset.Now.Date.AddDays(1).AddHours(10);
        CalendarEvent Meeting(ResponseType response) => new(new EwsItemId("M", null), "Müşteri", start, start.AddHours(1), false, "",
            new MailboxAddress("Can", "can@sirket.com"), response, true, false, false, FreeBusyStatus.Busy);
        var other = new CalendarEvent(new EwsItemId("O", null), "Bütçe", start.AddMinutes(30), start.AddHours(2), false, "",
            null, ResponseType.Organizer, false, false, false, FreeBusyStatus.Busy);
        CalendarDetailViewModel DetailFor(ResponseType response)
        {
            var meeting = Meeting(response);
            return new CalendarDetailViewModel(new CalendarEventDetail(meeting, "", true, [], []), false,
                status: TimeStatus.Of([meeting, other], meeting.Start, meeting.End, meeting));
        }

        var waiting = DetailFor(ResponseType.NoResponseReceived);
        Assert.True(waiting.HasStatus);
        Assert.Equal("Bütçe", waiting.Status!.ConflictSubject);
        Assert.Equal(MeetingText.RelativeDay(start), waiting.RelativeDayText); // tomorrow
        Assert.False(DetailFor(ResponseType.Accept).HasStatus);
        Assert.True(DetailFor(ResponseType.Accept).IsAccepted);
    }

    [Fact]
    public void Files_alone_make_a_card_without_a_line_above_them()
    {
        var detail = Detail(meeting: false, files: Files);

        Assert.True(detail.HasPrepCard);
        Assert.False(detail.ShowAttachmentsDivider);
    }

    [Fact]
    public void A_line_divides_the_people_from_the_files()
    {
        var detail = Detail(meeting: true, People, Files);

        Assert.True(detail.HasPrepCard);
        Assert.True(detail.ShowAttachmentsDivider);
    }
}
