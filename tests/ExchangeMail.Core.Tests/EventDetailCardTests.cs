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
