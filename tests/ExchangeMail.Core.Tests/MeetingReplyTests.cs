using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>An attendee's answer to a meeting you organize, in the reading pane: who said what, and when the meeting is.</summary>
public class MeetingReplyTests
{
    private static readonly TimeSpan Offset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 9, 12, 0, 0));
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, Offset);
    private static readonly MailboxAddress Me = new("Deniz Kaya", "deniz@sirket.com");

    private static DateTimeOffset At(double hour) => new DateTimeOffset(2026, 12, 9, 0, 0, 0, Offset).AddHours(hour);

    private static MeetingInvitation Meeting() => new(At(14), At(15), false, "Toplantı Odası 2", Me, new EwsItemId("CAL1", "k"));

    private static CalendarEvent Mine(string id) =>
        new(new EwsItemId(id, "k"), "Bütçe sunumu", At(14), At(15), false, "Toplantı Odası 2", Me,
            ResponseType.Organizer, true, false, false, FreeBusyStatus.Busy);

    [Theory]
    [InlineData("IPM.Schedule.Meeting.Resp.Pos", ResponseType.Accept)]
    [InlineData("IPM.Schedule.Meeting.Resp.Tent", ResponseType.Tentative)]
    [InlineData("IPM.Schedule.Meeting.Resp.Neg", ResponseType.Decline)]
    public void A_reply_is_known_by_its_class(string itemClass, ResponseType expected) =>
        Assert.Equal(expected, MeetingReply.ResponseOf(itemClass));

    [Theory]
    [InlineData("IPM.Schedule.Meeting.Request")]
    [InlineData("IPM.Schedule.Meeting.Canceled")]
    [InlineData("IPM.Note")]
    [InlineData(null)]
    public void Other_messages_are_no_replies(string? itemClass) => Assert.Null(MeetingReply.ResponseOf(itemClass));

    [Fact]
    public void The_band_says_who_answered_what_and_offers_nothing_to_do()
    {
        var band = new MeetingInvitationViewModel(Meeting(), [Mine("CAL1")], reply: new MeetingReply("Burak Şahin", ResponseType.Accept));

        Assert.True(band.IsReply);
        Assert.Equal(Loc.Format(Strings.Meeting_ReplyAccepted, "Burak Şahin"), band.ReplyText);
        Assert.Equal("AttendanceAcceptedDotStyle", band.ReplyDotStyle);
        Assert.False(band.ShowButtons);
        Assert.False(band.IsAnswered);
        Assert.False(band.ShowStatus);
        Assert.False(band.CanRemoveFromCalendar);
        Assert.False(band.IsRemovedFromCalendar);
        // The organizer is you: only the place is said.
        Assert.Equal("Toplantı Odası 2", band.PlaceText);
        Assert.Equal("CAL1", band.CalendarItemId);
        Assert.StartsWith(band.ReplyText, band.AccessibleName);
    }

    [Theory]
    [InlineData(ResponseType.Tentative, "AttendanceTentativeDotStyle", "")]
    [InlineData(ResponseType.Decline, "AttendanceDeclinedDotStyle", "")]
    public void Tentative_and_declined_answers_read_as_such(ResponseType response, string dotStyle, string glyph)
    {
        var band = new MeetingInvitationViewModel(Meeting(), [], reply: new MeetingReply("Burak Şahin", response));

        var format = response == ResponseType.Tentative ? Strings.Meeting_ReplyTentative : Strings.Meeting_ReplyDeclined;
        Assert.Equal(Loc.Format(format, "Burak Şahin"), band.ReplyText);
        Assert.Equal(dotStyle, band.ReplyDotStyle);
        Assert.Equal(glyph, band.ReplyGlyph);
    }

    [Fact]
    public async Task Opening_a_reply_shows_its_band()
    {
        var mailbox = new DemoMailbox("tr", Now);
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = mailbox.Me.Address });
        session.Preferences.ConversationView = false;
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        var row = vm.Messages.First(m => m.Summary.ItemClass == "IPM.Schedule.Meeting.Resp.Pos");
        Assert.Contains(Strings.A11y_MeetingResponse, row.AccessibleName);
        Assert.DoesNotContain(Strings.A11y_MeetingInvitation, row.AccessibleName);

        vm.SetSelection([row]);
        await WaitUntil(() => vm.Current is not null && vm.Invitation is not null);

        Assert.True(vm.IsMeetingReply);
        Assert.False(vm.IsMeetingRequest);
        Assert.True(vm.ShowsMeetingBand);
        Assert.Equal(Strings.Mail_MeetingResponse, vm.MeetingBandName);
        Assert.Equal(Loc.Format(Strings.Meeting_ReplyAccepted, row.Summary.From!.Display), vm.Invitation!.ReplyText);
        Assert.False(vm.RespondToMeetingCommand.CanExecute("Accept"));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
