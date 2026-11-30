using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The card under an event's header: which parts it shows, and the lines between them.</summary>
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
        Assert.False(detail.ShowRelatedDivider);
        Assert.False(detail.ShowAttachmentsDivider);
    }

    [Fact]
    public void The_organizer_line_is_left_out_when_you_organize()
    {
        Assert.True(Detail(meeting: true, People).ShowOrganizer);
        Assert.False(Detail(meeting: false).ShowOrganizer); // MyResponse is Organizer
    }

    [Fact]
    public void Files_alone_make_a_card_without_a_line_above_them()
    {
        var detail = Detail(meeting: false, files: Files);

        Assert.True(detail.HasPrepCard);
        Assert.False(detail.ShowAttachmentsDivider);
    }

    [Fact]
    public void Lines_appear_between_the_parts_that_are_there()
    {
        var detail = Detail(meeting: true, People, Files);
        var changed = new List<string?>();
        detail.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        detail.IsLoadingRelated = true;

        Assert.True(detail.ShowRelated);
        Assert.True(detail.ShowRelatedDivider);
        Assert.True(detail.ShowAttachmentsDivider);
        Assert.Contains(nameof(CalendarDetailViewModel.ShowRelatedDivider), changed);
        Assert.Contains(nameof(CalendarDetailViewModel.HasPrepCard), changed);
    }
}
