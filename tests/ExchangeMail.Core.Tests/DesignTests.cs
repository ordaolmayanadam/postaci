using System.Globalization;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The small decisions behind colors and short texts: initials colors, file tags, headers, pills.</summary>
public class DesignTests
{
    [Fact]
    public void A_person_keeps_one_initials_color_whatever_the_case()
    {
        var index = AvatarColor.Index("Elif.Kaya@Sirket.com");

        Assert.Equal(index, AvatarColor.Index(" elif.kaya@sirket.com "));
        Assert.InRange(index, 0, AvatarColor.Count - 1);
        Assert.Equal(0, AvatarColor.Index(null));
        // People of one company spread over the colors: no color for more than a third of them.
        var people = new[] { "ali.veli", "ayse.kaya", "mert.demir", "deniz.yilmaz", "can.oz", "selin.ak", "burak.tas", "zeynep.acar", "emre.sahin", "ece.koc", "omer.cetin", "ipek.aydin" }
            .Select(n => AvatarColor.Index(n + "@sirket.com.tr")).ToList();
        Assert.True(people.Distinct().Count() >= 5, $"colors: {string.Join(",", people)}");
        Assert.True(people.GroupBy(c => c).Max(g => g.Count()) <= 4, $"colors: {string.Join(",", people)}");
    }

    [Theory]
    [InlineData("Rapor.XLSX", FileKind.Excel, "X")]
    [InlineData("teklif.docx", FileKind.Word, "W")]
    [InlineData("sunum.pptx", FileKind.PowerPoint, "P")]
    [InlineData("sozlesme.pdf", FileKind.Pdf, "PDF")]
    [InlineData("foto.jpg", FileKind.Image, null)]
    [InlineData("arsiv.zip", FileKind.Archive, null)]
    [InlineData("notlar", FileKind.Other, null)]
    public void Files_get_a_colored_tag_only_for_office_and_pdf(string name, FileKind kind, string? tag)
    {
        Assert.Equal(kind, FileKinds.Of(name));
        Assert.Equal(tag, FileKinds.Tag(kind));
    }

    [Fact]
    public void An_attached_message_is_an_item_whatever_its_name()
    {
        Assert.Equal(FileKind.Item, FileKinds.Of("Toplanti.pdf", isItem: true));
    }

    [Fact]
    public void Department_and_company_share_one_line()
    {
        Assert.Equal("Operasyon · Liman Lojistik", ContactText.Organization("Operasyon", " Liman Lojistik "));
        Assert.Equal("Liman Lojistik", ContactText.Organization(null, "Liman Lojistik"));
        Assert.Equal("", ContactText.Organization(" ", null));
    }

    [Fact]
    public void The_reading_pane_date_is_short_and_names_the_year_only_when_another()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var now = new DateTimeOffset(2026, 11, 30, 21, 0, 0, TimeSpan.Zero);
            DateTimeOffset Local(int year, int month, int day, int hour)
            {
                var local = new DateTime(year, month, day, hour, 0, 0);
                return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
            }

            Assert.Equal("Pzt 30 Kasım, 20:00", MailFormat.HeaderDate(Local(2026, 11, 30, 20), now));
            Assert.Equal("3 Mart 2025, 09:00", MailFormat.HeaderDate(Local(2025, 3, 3, 9), now));
            Assert.Equal("", MailFormat.HeaderDate(null, now));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Attendees_are_marked_by_their_answer()
    {
        var marks = AttendeeMark.From([
            new Attendee(new MailboxAddress("Can", "can@x.com"), ResponseType.Accept),
            new Attendee(new MailboxAddress("Ece", "ece@x.com"), ResponseType.Tentative),
            new Attendee(new MailboxAddress("Ali", "ali@x.com"), ResponseType.NoResponseReceived),
            new Attendee(new MailboxAddress("Su", "su@x.com"), ResponseType.Decline),
        ]);

        Assert.Equal([AttendanceKind.Accepted, AttendanceKind.Tentative, AttendanceKind.NoResponse, AttendanceKind.Declined], marks.Select(m => m.Kind));
        Assert.Equal("AttendanceTentativeDotStyle", marks[1].DotStyle);
        Assert.StartsWith("Can, ", marks[0].AccessibleName);
    }

    [Fact]
    public void Your_answer_is_a_pill_except_as_organizer()
    {
        CalendarEvent Event(bool meeting, ResponseType mine) => new(new EwsItemId("E", null), "Planlama", DateTimeOffset.Now, DateTimeOffset.Now.AddHours(1),
            false, "", new MailboxAddress("Selin", "selin@x.com"), mine, meeting, false, false, FreeBusyStatus.Busy);

        Assert.Equal(AttendanceKind.Accepted, CalendarFormat.ResponseKind(Event(true, ResponseType.Accept)));
        Assert.Equal(AttendanceKind.NoResponse, CalendarFormat.ResponseKind(Event(true, ResponseType.NoResponseReceived)));
        Assert.Null(CalendarFormat.ResponseKind(Event(true, ResponseType.Organizer)));
        Assert.Null(CalendarFormat.ResponseKind(Event(false, ResponseType.Organizer)));

        var entry = new CalendarEntryViewModel(Event(true, ResponseType.Tentative), DateTime.Today);
        Assert.True(entry.HasResponsePill);
        Assert.False(entry.HasResponseLine);
        Assert.Equal("AttendanceTentativePillStyle", entry.ResponsePillStyle);
    }

    [Fact]
    public void The_account_card_names_the_user_name_only_when_it_is_not_the_address()
    {
        var same = AccountText.Description(new AccountSettings { Email = "alex@harbor.example" });
        Assert.DoesNotContain("alex@harbor.example", same);
        Assert.StartsWith(Strings.Settings_SignedInPassword, same);
        // What signing out deletes is on the password row now.
        Assert.EndsWith(Strings.Settings_CloseKeepsSignedIn, same);

        var other = AccountText.Description(new AccountSettings { Email = "alex@harbor.example", UserName = @"HARBOR\alex" });
        Assert.Contains(@"HARBOR\alex", other);

        var windows = AccountText.Description(new AccountSettings { Email = "alex@harbor.example", UseWindowsAuth = true });
        Assert.StartsWith(Strings.Settings_SignedInWindows, windows);
    }

    [Fact]
    public void The_contact_list_says_who_someone_is_and_falls_back_to_the_address()
    {
        var id = new EwsItemId("c1", null);
        ContactItemViewModel Item(EwsItemId? itemId, string? company, string? title, string? department, bool list = false) =>
            new(new ContactInfo(itemId, "Emma Clarke", "emma@harbor.example", company, title, department, null, null, list));

        Assert.Equal("Operations Manager · Harbor Logistics", Item(id, "Harbor Logistics", "Operations Manager", "Operations").ListSecondLine);
        // In the company directory everyone shares the company: the department says more.
        Assert.Equal("Operations Manager · Operations", Item(null, "Harbor Logistics", "Operations Manager", "Operations").ListSecondLine);
        Assert.Equal("emma@harbor.example", Item(id, null, " ", null).ListSecondLine);
        Assert.Equal(Strings.Contacts_DistributionList, Item(null, null, null, null, list: true).ListSecondLine);
        Assert.True(Item(null, null, null, null, list: true).IsGroup);
    }

    [Theory]
    [InlineData("+44 20 7946 0101", "tel:+442079460101")]
    [InlineData("(0212) 555 01 42", "tel:02125550142")]
    [InlineData("dahili", null)]
    [InlineData(null, null)]
    public void A_phone_number_links_to_its_digits(string? number, string? uri) =>
        Assert.Equal(uri, ContactText.PhoneUri(number)?.ToString());

    private static CalendarEvent At(DateTime start, DateTime end, bool allDay = false, bool cancelled = false, bool recurring = false) =>
        new(new EwsItemId("E", null), "Planlama", new DateTimeOffset(start, TimeZoneInfo.Local.GetUtcOffset(start)),
            new DateTimeOffset(end, TimeZoneInfo.Local.GetUtcOffset(end)), allDay, "", null, ResponseType.Organizer, false, cancelled, recurring, FreeBusyStatus.Busy);

    [Fact]
    public void Ended_events_are_faded_less_than_cancelled_ones()
    {
        var day = new DateTime(2026, 12, 4);
        var now = new DateTimeOffset(day.AddHours(11.5), TimeZoneInfo.Local.GetUtcOffset(day));
        CalendarEntryViewModel Entry(double from, double to, bool cancelled = false) =>
            new(At(day.AddHours(from), day.AddHours(to), cancelled: cancelled), day);

        Assert.Equal(0.65, Entry(9, 10).ChipOpacity(now));     // over
        Assert.Equal(1, Entry(11, 12).ChipOpacity(now));       // under way
        Assert.Equal(1, Entry(14, 15).ChipOpacity(now));       // to come
        Assert.Equal(0.55, Entry(14, 15, cancelled: true).ChipOpacity(now));
        Assert.Equal(0.55, Entry(9, 10, cancelled: true).ChipOpacity(now)); // cancelled reads as cancelled, over or not
    }

    [Fact]
    public void The_small_month_marks_every_day_an_event_covers()
    {
        var from = new DateTime(2026, 11, 23);
        var to = new DateTime(2026, 12, 7);
        var days = CalendarFormat.BusyDays(
        [
            At(new DateTime(2026, 12, 1, 9, 0, 0), new DateTime(2026, 12, 1, 10, 0, 0)),
            // All day on the 3rd and 4th: it ends at midnight of the 5th, which stays free.
            At(new DateTime(2026, 12, 3), new DateTime(2026, 12, 5), allDay: true),
            At(new DateTime(2026, 12, 2, 9, 0, 0), new DateTime(2026, 12, 2, 10, 0, 0), cancelled: true),
            // A weekly meeting marks nothing: it would be on every week alike.
            At(new DateTime(2026, 12, 6, 9, 0, 0), new DateTime(2026, 12, 6, 10, 0, 0), recurring: true),
            // Started before the range: only its days inside count.
            At(new DateTime(2026, 11, 20), new DateTime(2026, 11, 25), allDay: true),
        ], from, to);

        Assert.Equal(
            [new DateTime(2026, 11, 23), new DateTime(2026, 11, 24), new DateTime(2026, 12, 1), new DateTime(2026, 12, 3), new DateTime(2026, 12, 4)],
            days.Order());
    }

    [Fact]
    public void A_week_block_shows_only_the_start()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var day = new DateTime(2026, 12, 2);
            Assert.Equal("10:00", new CalendarEntryViewModel(At(day.AddHours(10), day.AddHours(12)), day).StartText);
            Assert.Equal(Strings.Calendar_AllDay, new CalendarEntryViewModel(At(day, day.AddDays(1), allDay: true), day).StartText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void A_conversation_row_takes_its_newest_senders_initials()
    {
        var conversation = new ConversationSummary("c1", "Weekly agenda", ["Emma Clarke", "Alex Morgan"], [], DateTimeOffset.Now,
            3, 3, 0, false, Importance.Normal, [new EwsItemId("m1", null)]);
        var newest = new MailSummary(new EwsItemId("m1", null), "RE: Weekly agenda", new MailboxAddress("Emma Clarke", "emma@harbor.example"),
            "", DateTimeOffset.Now, true, false, Importance.Normal, "", "IPM.Note");

        var row = MessageItemViewModel.ForConversation(conversation, showRecipients: false, newest);
        Assert.Equal("Emma Clarke, Alex Morgan", row.Sender);
        Assert.Equal("Emma Clarke", row.AvatarName);
        Assert.Equal("emma@harbor.example", row.AvatarKey);

        var unknown = MessageItemViewModel.ForConversation(conversation, showRecipients: false);
        Assert.Equal(unknown.Sender, unknown.AvatarName);
    }

    [Theory]
    [InlineData("RE: Weekly agenda", "Weekly agenda")]
    [InlineData("Re: FW: RE: Weekly agenda", "Weekly agenda")]
    [InlineData("YNT: İLT: Haftalık gündem", "Haftalık gündem")]
    [InlineData("AW[2]: Termin", "Termin")]
    [InlineData("Regarding the shipment", "Regarding the shipment")]
    [InlineData("RE:", "RE:")]
    public void A_conversation_title_leaves_out_reply_prefixes(string subject, string topic) =>
        Assert.Equal(topic, MailFormat.ConversationTopic(subject));

    [Theory]
    [InlineData("Emma Clarke", "EC")]
    [InlineData("Emma Clarke (Operations)", "EC")]
    [InlineData("emma", "E")]
    [InlineData("Ali Veli Uzun", "AU")]
    [InlineData("", "")]
    public void Initials_are_the_first_and_last_words_first_letters(string name, string initials) =>
        Assert.Equal(initials, AvatarColor.Initials(name));

    [Fact]
    public void Conversation_initials_use_the_apps_light_colors()
    {
        var xaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ExchangeMail.App", "App.xaml"));
        var light = xaml[xaml.IndexOf("x:Key=\"Light\"", StringComparison.Ordinal)..];
        for (var i = 0; i < AvatarColor.Count; i++)
        {
            Assert.Contains($"x:Key=\"AvatarFill{i}\" Color=\"{AvatarColor.LightColors[i].Fill}\"", light);
            Assert.Contains($"x:Key=\"AvatarText{i}\" Color=\"{AvatarColor.LightColors[i].Text}\"", light);
        }
    }

    [Fact]
    public void Segmented_choices_tell_screen_readers_which_is_chosen()
    {
        // The toolkit's segments read as plain list items; AccessibleSegmentedItem reads as selectable, chosen or not.
        var app = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ExchangeMail.App"));
        var pages = Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .ToList();
        Assert.Empty(pages.Where(p => System.Text.RegularExpressions.Regex.IsMatch(p.Text, @"<\w+:SegmentedItem\b")).Select(p => p.Name));
        Assert.Equal(6, pages.Sum(p => System.Text.RegularExpressions.Regex.Matches(p.Text, "<controls:AccessibleSegmentedItem ").Count));
    }

    [Fact]
    public void An_opened_conversations_messages_show_without_the_lists_add_animation()
    {
        // The default add animation showed them about 0.8 s after they were listed.
        var xaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ExchangeMail.App", "Views", "MailPage.xaml"));
        var list = xaml[xaml.IndexOf("x:Name=\"MessageList\"", StringComparison.Ordinal)..];
        list = list[..list.IndexOf("</ListView>", StringComparison.Ordinal)];
        Assert.Matches(@"<ListView\.ItemContainerTransitions>\s*<TransitionCollection\s*/>\s*</ListView\.ItemContainerTransitions>", list);
    }

    [Theory]
    [InlineData("Default")]
    [InlineData("Light")]
    public void An_unread_conversations_count_reads_on_its_fill_as_a_color_set_would_make_it(string theme)
    {
        var xaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ExchangeMail.App", "App.xaml"));
        var dictionary = xaml[xaml.IndexOf($"x:Key=\"{theme}\"", StringComparison.Ordinal)..];
        string ColorOf(string key) =>
            System.Text.RegularExpressions.Regex.Match(dictionary, $"x:Key=\"{key}\" Color=\"(#[0-9A-F]{{6}})\"").Groups[1].Value;

        var fill = ColorOf("UnreadCountSolidBrush");
        // The same color as the count's text on the page, and the text on it as ColorSetApplier picks it.
        Assert.Equal(ColorOf("UnreadCountTextBrush"), fill);
        Assert.Equal(ExchangeMail.ViewModels.Theming.ColorMath.TextOn(fill), ColorOf("UnreadCountOnSolidBrush"));
    }

    [Theory]
    [InlineData("2026-12-01 22:00", "2026-12-01 22:30", false, "30 dk")]
    [InlineData("2026-12-01 09:00", "2026-12-01 10:00", false, "1 sa")]
    [InlineData("2026-12-01 09:00", "2026-12-01 10:30", false, "1 sa 30 dk")]
    [InlineData("2026-12-01 09:00", "2026-12-02 11:15", false, "1 gün 2 sa 15 dk")]
    [InlineData("2026-12-01 10:00", "2026-12-01 10:00", false, "")] // no length: nothing beside the end
    [InlineData("2026-12-01 11:00", "2026-12-01 10:00", false, "")]
    [InlineData("2026-12-01 00:00", "2026-12-01 00:00", true, "1 gün")] // all day: the end date counts
    [InlineData("2026-12-01 00:00", "2026-12-03 00:00", true, "3 gün")]
    [InlineData("2026-12-03 00:00", "2026-12-01 00:00", true, "")]
    public void An_events_length_reads_in_days_hours_and_minutes(string start, string end, bool allDay, string text) =>
        Assert.Equal(text, CalendarFormat.Duration(DateTime.Parse(start, CultureInfo.InvariantCulture), DateTime.Parse(end, CultureInfo.InvariantCulture), allDay));

    [Fact]
    public void A_long_recipient_list_shows_three_names_and_the_count_of_the_rest()
    {
        Assert.Equal(4, MailFormat.ShownRecipients(4));
        Assert.Equal(3, MailFormat.ShownRecipients(5));
        Assert.Equal(3, MailFormat.ShownRecipients(40));
        Assert.Equal(1, MailFormat.ShownRecipients(1));
    }

    [Fact]
    public void The_contact_editor_previews_the_initials_the_list_will_show()
    {
        Assert.Equal(("Grace Collins", "grace@atlas.example"), ContactText.Preview(" Grace ", "Collins", "grace@atlas.example"));
        // Until the address is one, the name picks the color (as the list does for a contact without an address).
        Assert.Equal(("Grace Collins", "Grace Collins"), ContactText.Preview("Grace", "Collins", "grace@"));
        Assert.Equal(("Collins", "Collins"), ContactText.Preview("", "Collins", null));
        Assert.Equal(("", ""), ContactText.Preview(null, "  ", ""));
    }

    [Fact]
    public void An_availability_row_is_you_a_name_or_the_address()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["emma@harbor.example"] = "Emma Clarke" };
        Assert.Equal(Strings.Availability_You, CalendarFormat.AvailabilityLabel("Alex@Harbor.example", "alex@harbor.example", names));
        Assert.Equal("Emma Clarke", CalendarFormat.AvailabilityLabel("EMMA@harbor.example", "alex@harbor.example", names));
        Assert.Equal("liam@harbor.example", CalendarFormat.AvailabilityLabel("liam@harbor.example", "alex@harbor.example", names));
    }

    [Fact]
    public void A_pill_typed_as_an_address_takes_the_directorys_name()
    {
        var typed = RecipientPillViewModel.FromText("emma.clarke@harbor.example");
        Assert.True(typed.NeedsName);
        typed.SetName("Emma Clarke");
        Assert.Equal("Emma Clarke", typed.Display);
        Assert.Equal("emma.clarke@harbor.example", typed.Address.Address);
        Assert.False(typed.NeedsName);

        // Picked with a name, or not an address at all: nothing to look up.
        Assert.False(new RecipientPillViewModel(new MailboxAddress("Liam Foster", "liam@harbor.example")).NeedsName);
        Assert.False(RecipientPillViewModel.FromText("not an address").NeedsName);
    }

    [Fact]
    public void The_automatic_reply_card_says_what_the_server_has()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        AutoReplySettings Settings(AutoReplyState state, int? startDays = null, int? endDays = null) =>
            new(state, startDays is { } s ? now.AddDays(s) : null, endDays is { } e ? now.AddDays(e) : null, "", "", ExternalAudience.None);

        Assert.Equal("", AutoReplyViewModel.Status(null, now));
        Assert.Equal(Strings.AutoReply_StatusOff, AutoReplyViewModel.Status(Settings(AutoReplyState.Disabled), now));
        Assert.Equal(Strings.AutoReply_StatusOn, AutoReplyViewModel.Status(Settings(AutoReplyState.Enabled), now));
        Assert.StartsWith(Strings.AutoReply_StatusUntil[..^4], AutoReplyViewModel.Status(Settings(AutoReplyState.Scheduled, -1, 3), now));
        Assert.StartsWith(Strings.AutoReply_StatusStarts[..^4], AutoReplyViewModel.Status(Settings(AutoReplyState.Scheduled, 1, 3), now));
        Assert.StartsWith(Strings.AutoReply_StatusEnded[..^4], AutoReplyViewModel.Status(Settings(AutoReplyState.Scheduled, -3, -1), now));
    }
}