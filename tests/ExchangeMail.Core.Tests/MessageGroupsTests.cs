using System.Collections.ObjectModel;
using System.Globalization;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The message list under day headings: "Bugün", "Dün", "Bu hafta"…, kept in step with the list itself.</summary>
public class MessageGroupsTests
{
    // Thursday, 3 December 2026, in the afternoon.
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 14, 0, 0, TimeSpan.FromHours(3));

    private static DateTimeOffset Day(int year, int month, int day, int hour = 10) => new(year, month, day, hour, 0, 0, TimeSpan.FromHours(3));

    private static T InTurkey<T>(Func<T> test)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            return test();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(2026, 12, 3, "Bugün")]
    [InlineData(2026, 12, 2, "Dün")]
    [InlineData(2026, 12, 1, "Bu hafta")]
    [InlineData(2026, 11, 30, "Bu hafta")] // Monday: the week starts on the culture's first day
    [InlineData(2026, 11, 29, "Geçen hafta")]
    [InlineData(2026, 11, 23, "Geçen hafta")]
    [InlineData(2026, 11, 22, "Kasım 2026")] // the month began within last week, so no "earlier this month"
    [InlineData(2026, 10, 5, "Ekim 2026")]
    [InlineData(2025, 12, 24, "Aralık 2025")]
    [InlineData(2026, 12, 4, "Bugün")] // a date ahead of the clock counts as today
    public void A_message_goes_under_its_day(int year, int month, int day, string expected) =>
        Assert.Equal(expected, InTurkey(() => MailFormat.DayGroup(Day(year, month, day), Now)));

    [Fact]
    public void Earlier_in_the_month_than_last_week_has_its_own_heading()
    {
        var sunday = Day(2026, 12, 20, 9); // this week began on 14 December, last week on the 7th
        Assert.Equal("Bu ay", InTurkey(() => MailFormat.DayGroup(Day(2026, 12, 3), sunday)));
        Assert.Equal("Geçen hafta", InTurkey(() => MailFormat.DayGroup(Day(2026, 12, 7), sunday)));
        Assert.Equal("Kasım 2026", InTurkey(() => MailFormat.DayGroup(Day(2026, 11, 30), sunday)));
    }

    private static MessageItemViewModel Row(string id, DateTimeOffset received) =>
        new(new MailSummary(new EwsItemId(id, null), id, null, "", received, true, false, Importance.Normal, "", "IPM.Note"), showRecipients: false);

    private static ConversationSummary Conversation(string id, DateTimeOffset last) =>
        new(id, id, [], [], last, 2, 2, 0, false, Importance.Normal, [new EwsItemId(id, null)]);

    [Theory]
    [InlineData(2026, 12, 3, 9, "{time}")]
    [InlineData(2026, 12, 2, 16, "{time}")] // under "Dün" the heading names the day
    [InlineData(2026, 12, 1, 16, "Sal {time}")]
    [InlineData(2026, 11, 20, 16, "20.11.2026")]
    public void A_row_names_its_day_only_where_the_heading_does_not(int year, int month, int day, int hour, string expected) =>
        Assert.Equal(expected.Replace("{time}", Clock(Day(year, month, day, hour))), InTurkey(() => MailFormat.ListDate(Day(year, month, day, hour), Now)));

    /// <summary>The time as the list shows it: in this computer's zone (UTC on the build server), not Turkey's.</summary>
    private static string Clock(DateTimeOffset value) => value.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    [Fact]
    public void A_message_opened_under_a_newer_conversation_keeps_its_day()
    {
        var conversation = MessageItemViewModel.ForConversation(Conversation("k", Day(2026, 12, 3, 11)), false);
        var yesterday = Day(2026, 12, 2, 16);
        var child = MessageItemViewModel.ForThreadMessage(new ThreadMessage(new EwsItemId("k1", null), "k", null, [], yesterday, "", false, "", "IPM.Note"), conversation);

        // It sits under "Bugün" with its conversation, so "16:00" alone would read as today.
        Assert.Equal($"Çar {Clock(yesterday)}", InTurkey(() => MailFormat.ListDate(yesterday, Now, underOwnDay: false)));
        Assert.Equal(InTurkey(() => MailFormat.ListDate(yesterday, underOwnDay: false)), InTurkey(() => child.DateText));
        Assert.Equal(InTurkey(() => MailFormat.ListDate(yesterday)), InTurkey(() => Row("y", yesterday).DateText));
    }

    private static string[] Shape(MessageGroups groups) =>
        groups.Groups.Select(g => g.Key + ": " + string.Join(",", g.Select(r => r.Id.Id))).ToArray();

    [Fact]
    public void Rows_fall_under_their_day_in_list_order()
    {
        var list = new ObservableCollection<MessageItemViewModel>();
        var groups = InTurkey(() => new MessageGroups(list, () => Now));

        InTurkey(() =>
        {
            list.Add(Row("a", Day(2026, 12, 3, 12)));
            list.Add(Row("b", Day(2026, 12, 3, 9)));
            list.Add(Row("c", Day(2026, 12, 1)));
            list.Add(Row("d", Day(2026, 11, 25)));
            return 0;
        });

        Assert.Equal(["Bugün: a,b", "Bu hafta: c", "Geçen hafta: d"], Shape(groups));
    }

    [Fact]
    public void A_row_moved_to_the_top_changes_heading_and_an_emptied_heading_goes()
    {
        var list = new ObservableCollection<MessageItemViewModel>();
        var groups = InTurkey(() => new MessageGroups(list, () => Now));
        var old = Row("c", Day(2026, 12, 1));
        InTurkey(() =>
        {
            list.Add(Row("a", Day(2026, 12, 3, 12)));
            list.Add(old);
            // A new message in that conversation brings it up (the background check moves the row and updates it).
            list.Move(1, 0);
            old.UpdateConversation(MessageItemViewModel.ForConversation(Conversation("c", Day(2026, 12, 3, 13)), false));
            return groups.Sync();
        });

        Assert.Equal(["Bugün: c,a"], Shape(groups));
    }

    [Fact]
    public void Messages_opened_under_a_conversation_stay_under_its_heading()
    {
        var list = new ObservableCollection<MessageItemViewModel>();
        var groups = InTurkey(() => new MessageGroups(list, () => Now));
        var conversation = MessageItemViewModel.ForConversation(Conversation("k", Day(2026, 12, 3, 11)), false);
        InTurkey(() =>
        {
            list.Add(conversation);
            // Its earlier message came last week.
            list.Add(MessageItemViewModel.ForThreadMessage(new ThreadMessage(new EwsItemId("k1", null), "k", null, [], Day(2026, 11, 24), "", false, "", "IPM.Note"), conversation));
            list.Add(MessageItemViewModel.ForPlaceholder(conversation));
            list.Add(Row("z", Day(2026, 11, 24)));
            return 0;
        });

        Assert.Equal(["Bugün: k,k1,", "Geçen hafta: z"], Shape(groups));
    }

    [Fact]
    public void After_midnight_the_headings_are_renamed_in_place()
    {
        var list = new ObservableCollection<MessageItemViewModel>();
        var now = Now;
        var groups = InTurkey(() => new MessageGroups(list, () => now));
        InTurkey(() =>
        {
            list.Add(Row("a", Day(2026, 12, 3, 12)));
            list.Add(Row("b", Day(2026, 12, 2)));
            return 0;
        });
        var today = groups.Groups[0];

        now = Now.AddDays(1); // Friday
        var moved = InTurkey(groups.Sync);

        Assert.Equal(["Dün: a", "Bu hafta: b"], Shape(groups));
        Assert.Same(today, groups.Groups[0]); // the row stays in its container, so the list keeps it selected
        Assert.False(moved);
    }

    [Fact]
    public void A_change_of_headings_is_noted_in_the_log_before_it_is_applied_without_any_subject()
    {
        // An edit the list control fails on ends the app without an error of its own: the line before it tells which.
        var list = new ObservableCollection<MessageItemViewModel>();
        var lines = new List<string>();
        var groups = InTurkey(() => new MessageGroups(list, () => Now, lines.Add));
        InTurkey(() =>
        {
            list.Add(Row("gizli-konu-a", Day(2026, 12, 3, 12)));
            list.Add(Row("gizli-konu-b", Day(2026, 12, 2)));
            lines.Clear();
            groups.Pause();
            list.Insert(0, Row("gizli-konu-c", Day(2026, 12, 1)));
            list.Move(0, 2);
            list.Add(Row("gizli-konu-d", Day(2026, 10, 5)));
            return groups.Resume();
        });

        Assert.Equal(["Message list headings: 2 -> 4 (2 new, 0 gone, order kept), rows 2 -> 4 (+2, -0, 0 to another heading), batched"], lines);
        Assert.DoesNotContain(lines, l => l.Contains("gizli", StringComparison.Ordinal) || l.Contains("Bugün", StringComparison.Ordinal));
    }

    [Fact]
    public void Filling_the_list_page_by_page_is_not_logged()
    {
        var list = new ObservableCollection<MessageItemViewModel>();
        var lines = new List<string>();
        InTurkey(() =>
        {
            var groups = new MessageGroups(list, () => Now, lines.Add);
            list.Add(Row("a", Day(2026, 12, 3, 12)));
            list.Insert(0, Row("b", Day(2026, 12, 3, 13)));
            list.Add(Row("c", Day(2026, 12, 3, 9)));
            list.Add(Row("d", Day(2026, 10, 5))); // an older page, under a heading of its own
            list.Clear(); // another folder
            return groups;
        });

        Assert.Empty(lines);
    }

    [Fact]
    public void Clearing_the_list_clears_the_headings()
    {
        var list = new ObservableCollection<MessageItemViewModel>();
        var groups = InTurkey(() => new MessageGroups(list, () => Now));
        InTurkey(() =>
        {
            list.Add(Row("a", Day(2026, 12, 3, 12)));
            list.Clear();
            return 0;
        });

        Assert.Empty(groups.Groups);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_inbox_is_listed_under_headings_in_the_same_order(bool conversations)
    {
        var mailbox = new ExchangeMail.Demo.DemoMailbox("tr");
        var client = new ExchangeMail.Core.Ews.EwsClient(ExchangeMail.Demo.DemoEwsHandler.EwsUrl, new ExchangeMail.Demo.DemoEwsHandler(mailbox));
        var vm = new MainViewModel(new MailSession(client, new AccountSettings { Email = mailbox.Me.Address },
            new UserPreferences { ConversationView = conversations }));
        await vm.InitializeAsync();
        for (var i = 0; i < 100 && (vm.Messages.Count < 3 || vm.IsLoadingList); i++) await Task.Delay(20, TestContext.Current.CancellationToken);

        Assert.True(vm.Messages.Count > 2);
        Assert.Equal(vm.Messages, vm.MessageGroups.Groups.SelectMany(g => g));
        Assert.True(vm.MessageGroups.Groups.Count > 1);
    }
}
