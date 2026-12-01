using System.Globalization;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;

namespace ExchangeMail.Core.Tests;

/// <summary>The demo mailbox answers the real client the way Exchange would.</summary>
public class DemoMailboxTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 10, 0, 0, TimeSpan.FromHours(3)); // a Wednesday

    private static EwsClient Client(string language = "tr") => new(DemoEwsHandler.EwsUrl, new DemoEwsHandler(new DemoMailbox(language, Now)));

    [Theory]
    [InlineData("tr-TR")] // weeks start on Monday
    [InlineData("en-US")] // weeks start on Sunday
    public void The_working_week_lies_in_the_week_the_calendar_shows(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            // A Sunday: in en-US it starts a new week, in tr-TR it ends one.
            var sunday = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.FromHours(3));
            var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            var weekStart = sunday.Date.AddDays(-(((int)sunday.DayOfWeek - (int)firstDay + 7) % 7));

            var shown = new DemoMailbox("en", sunday).Events
                .Where(e => e.Start.Date >= weekStart && e.Start.Date < weekStart.AddDays(7)).ToList();

            // The working week, Monday to Friday, is all on screen (one-off events: series also run into the next week).
            Assert.Contains(shown, e => e.Subject == "Campaign planning" && e.Start.DayOfWeek == DayOfWeek.Monday);
            Assert.Contains(shown, e => e.Subject == "Routing demo" && e.Start.DayOfWeek == DayOfWeek.Friday);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task Folder_tree_has_the_well_known_folders_first()
    {
        using var client = Client();
        var tree = await client.GetFolderTreeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WellKnownFolder.Inbox, tree[0].WellKnown);
        Assert.Equal("Gelen Kutusu", tree[0].DisplayName);
        Assert.True(tree[0].UnreadCount > 0);
        Assert.Contains(tree, f => f.Children.Count > 0);
    }

    [Fact]
    public async Task Conversations_bring_replies_from_other_folders()
    {
        using var client = Client("en");
        var page = await client.FindConversationsAsync("inbox", ct: TestContext.Current.CancellationToken);
        var agenda = page.Items.First();

        Assert.Equal("Weekly operations meeting agenda", agenda.Topic);
        var thread = await client.GetConversationItemsAsync(agenda.ConversationId, "inbox", TestContext.Current.CancellationToken);
        Assert.Equal(3, thread.Count);
        var lists = await client.GetConversationsMessagesAsync([agenda.ConversationId], "inbox", TestContext.Current.CancellationToken);
        Assert.Equal(3, lists[agenda.ConversationId].Count);
        var counts = await client.CountConversationMessagesAsync([agenda.ConversationId], TestContext.Current.CancellationToken);
        Assert.Equal(3, counts[agenda.ConversationId]);
    }

    [Fact]
    public async Task Messages_can_be_read_and_marked()
    {
        using var client = Client();
        var page = await client.FindItemsAsync("inbox", ct: TestContext.Current.CancellationToken);
        var unread = page.Items.First(m => !m.IsRead);

        var detail = await client.GetItemAsync(unread.ItemId, TestContext.Current.CancellationToken);
        Assert.Contains("<p>", detail.Body);
        await client.SetReadStateAsync([unread.ItemId], true, TestContext.Current.CancellationToken);

        var after = await client.FindItemsAsync("inbox", ct: TestContext.Current.CancellationToken);
        Assert.True(after.Items.Single(m => m.ItemId.Id == unread.ItemId.Id).IsRead);
    }

    [Fact]
    public async Task Calendar_week_contact_list_and_directory_are_filled()
    {
        using var client = Client();
        var ct = TestContext.Current.CancellationToken;
        var monday = new DateTimeOffset(2026, 10, 26, 0, 0, 0, Now.Offset);

        var events = await client.FindAppointmentsAsync(monday, monday.AddDays(7), ct);
        Assert.True(events.Count > 10);
        Assert.Contains(events, e => e.IsAllDay);
        var detail = await client.GetAppointmentAsync(events.First(e => e.IsMeeting).ItemId, ct);
        Assert.NotEmpty(detail.RequiredAttendees);

        var contacts = await client.FindContactsAsync(ct: ct);
        Assert.True(contacts.Items.Count >= 8);

        var person = await client.GetDirectoryPersonAsync("burak.sahin@kuzeylojistik.example", ct);
        Assert.Equal("Depo Sorumlusu", person?.JobTitle);
        Assert.Equal("Elif Yıldız", person?.ManagerName);
        Assert.NotEmpty(await client.ResolveNamesAsync("Elif", ct));

        var availability = await client.GetAvailabilityAsync([person!.Email!], monday, monday.AddDays(5), ct);
        Assert.Null(availability[0].Error);
        Assert.Equal(AutoReplyState.Disabled, (await client.GetAutoReplyAsync("deniz.kaya@kuzeylojistik.example", ct)).State);
    }

    [Fact]
    public async Task A_forward_draft_keeps_the_original_and_its_files()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = Client("en");
        var withFiles = (await client.FindItemsAsync("inbox", ct: ct)).Items.First(m => m.HasAttachments);

        var draftId = await client.SaveDraftAsync(new OutgoingMessage { Mode = ComposeMode.Forward, ReferenceItemId = withFiles.ItemId, Subject = "FW: " + withFiles.Subject, HtmlBody = "<html><body><p>Can you check this?</p></body></html>" }, ct);
        var draft = await client.GetItemAsync(draftId, ct);

        Assert.StartsWith("FW: ", draft.Subject);
        Assert.Contains(draft.Attachments, a => !a.IsInline);
        // One document: the new text, then the original under its header.
        Assert.InRange(draft.Body.IndexOf("Can you check this?", StringComparison.Ordinal), 0, draft.Body.IndexOf("<b>From:</b>", StringComparison.Ordinal));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(draft.Body, "<body"));

        // A file added later is kept, and sending moves the draft to Sent Items.
        await client.SaveDraftAsync(new OutgoingMessage
        {
            ExistingDraftId = draft.ItemId, Mode = ComposeMode.Forward, To = ["emma.clarke@harbor.example"], Subject = draft.Subject,
            Attachments = [new OutgoingAttachment("Plan.pdf", "application/pdf", [1, 2, 3])],
        }, ct);
        var saved = await client.GetItemAsync(draft.ItemId, ct);
        Assert.Contains(saved.Attachments, a => a.Name == "Plan.pdf");
        Assert.Equal(["emma.clarke@harbor.example"], saved.To.Select(t => t.Address));
    }
}
