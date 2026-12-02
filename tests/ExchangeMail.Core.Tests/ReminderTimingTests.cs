using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Reminder and invitation notifications: time left, snoozing until before the start, answering an invitation.</summary>
public class ReminderTimingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 48, 0, TimeSpan.FromHours(3));
    private static readonly DateTimeOffset Start = Now.AddMinutes(12); // 10:00

    [Fact]
    public void The_reminder_says_how_long_until_the_start()
    {
        Assert.Equal("12 dk sonra", ReminderTiming.StartsIn(Start, Now));
        Assert.Equal("1 sa 12 dk sonra", ReminderTiming.StartsIn(Start.AddHours(1), Now));
        Assert.Equal("Şimdi", ReminderTiming.StartsIn(Start, Start.AddSeconds(-20)));
        Assert.Equal("5 dk önce başladı", ReminderTiming.StartsIn(Start, Start.AddMinutes(5)));
    }

    [Fact]
    public void A_meeting_ahead_snoozes_until_minutes_before_it_starts()
    {
        var (choices, selected) = ReminderTiming.SnoozeChoices(Start, Now, isMeeting: true);

        // 15 minutes before has passed already; the rest are still ahead.
        Assert.Equal(["Başlamasına 10 dk kala", "Başlamasına 5 dk kala", "Başladığında"], choices.Select(c => c.Label));
        Assert.Equal(choices[1].Value, selected); // 5 minutes before

        Assert.Equal(TimeSpan.FromMinutes(7), ReminderTiming.SnoozeDelay(choices[1].Value, Start, Now)); // until 9:55
        Assert.Equal(TimeSpan.FromMinutes(12), ReminderTiming.SnoozeDelay(choices[2].Value, Start, Now));
        // Clicked late: never less than a minute.
        Assert.Equal(TimeSpan.FromMinutes(1), ReminderTiming.SnoozeDelay(choices[0].Value, Start, Now.AddMinutes(4)));
    }

    [Fact]
    public void A_meeting_under_way_or_a_task_snoozes_for_a_while()
    {
        var (started, selected) = ReminderTiming.SnoozeChoices(Start, Start.AddMinutes(2), isMeeting: true);
        Assert.Equal(["5 dakika", "10 dakika", "15 dakika", "30 dakika", "1 saat"], started.Select(c => c.Label));
        Assert.Equal(TimeSpan.FromMinutes(5), ReminderTiming.SnoozeDelay(selected, Start, Now));

        var (task, _) = ReminderTiming.SnoozeChoices(Start, Now, isMeeting: false);
        Assert.Equal(TimeSpan.FromMinutes(30), ReminderTiming.SnoozeDelay(task[3].Value, Start, Now));
        // A notification shown by an earlier version sends plain minutes.
        Assert.Equal(TimeSpan.FromMinutes(15), ReminderTiming.SnoozeDelay("15", Start, Now));
        Assert.Equal(TimeSpan.FromMinutes(5), ReminderTiming.SnoozeDelay(null, Start, Now));
    }

    [Fact]
    public async Task An_invitation_is_answered_from_its_notification()
    {
        var mailbox = new DemoMailbox("en", Now);
        var session = new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, new DemoEwsHandler(mailbox)), new AccountSettings { Email = "alex.morgan@harbor.example" });
        session.Preferences.ConversationView = false;
        var vm = new MainViewModel(session);
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        var invitation = vm.Messages.First(m => m.IsMeeting);
        var plain = vm.Messages.First(m => !m.IsMeeting);

        var meeting = await vm.InvitationForNotificationAsync(invitation.Summary);
        Assert.NotNull(meeting);
        Assert.Null(await vm.InvitationForNotificationAsync(plain.Summary)); // other mail: a plain notification

        await vm.RespondFromNotificationAsync(invitation.Id.Id, MeetingResponse.Accept);

        Assert.DoesNotContain(vm.Messages, m => m.Id.Id == invitation.Id.Id); // filed away, as Exchange does
        Assert.Equal("Accept", mailbox.Events.Single(e => e.Id == meeting.CalendarItemId?.Id).MyResponse);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
