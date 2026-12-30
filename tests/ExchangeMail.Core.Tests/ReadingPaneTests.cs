using System.Text.RegularExpressions;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// The reading pane: a conversation folds its older read messages to a line each and opens them on request, its
/// headers read like the single message's, the attachments are summed up, and a printout starts with the message's
/// header.
/// </summary>
public class ReadingPaneTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(3));

    private static ThreadMessage Message(string id, string from, string body, bool isRead = true, int daysAgo = 0, params string[] to) =>
        new(new EwsItemId(id, null), "Gündem", new MailboxAddress(from, from.ToLowerInvariant() + "@sirket.example"),
            to.Select(t => new MailboxAddress(t, t.ToLowerInvariant() + "@sirket.example")).ToList(),
            Now.AddDays(-daysAgo), "<p>" + body + "</p>", true, body, "IPM.Note", isRead);

    private static List<bool> OpenStates(string html) =>
        Regex.Matches(html, "<details class=\"pc-msg\"( open)?>").Select(m => m.Groups[1].Success).ToList();

    [Fact]
    public void The_newest_and_unread_messages_are_open_the_older_folded()
    {
        var html = MailFormat.BuildThreadHtml([
            Message("3", "Elif", "En yeni", daysAgo: 0),
            Message("2", "Deniz", "Okunmamış", isRead: false, daysAgo: 1),
            Message("1", "Elif", "En eski", daysAgo: 2),
        ], now: Now);

        Assert.Equal([true, true, false], OpenStates(html));
        // A folded message shows its first line beside the sender; nothing runs to open it (details, no script).
        Assert.Contains("<span class=\"pc-preview\">En eski</span>", html);
        Assert.DoesNotContain("<script", html);

        Assert.Equal([true, true, true], OpenStates(MailFormat.BuildThreadHtml([
            Message("3", "Elif", "a"), Message("2", "Deniz", "b"), Message("1", "Elif", "c"),
        ], expandAll: true)));
    }

    [Fact]
    public void A_header_has_the_short_date_with_the_full_one_on_hover_and_the_recipients_joined()
    {
        var message = Message("1", "Elif", "Merhaba", daysAgo: 1, to: ["Deniz", "Burak", "Mert", "Can", "Ayşe", "Emre"]);

        var html = MailFormat.BuildThreadHtml([message], now: Now);

        Assert.Contains($"title=\"{System.Net.WebUtility.HtmlEncode(MailFormat.LongDate(message.Received))}\">{MailFormat.HeaderDate(message.Received, Now)}</span>", html);
        Assert.Contains("Kime: Deniz, Burak, Mert ve 3 kişi daha", html);
        Assert.Equal("Deniz, Burak", MailFormat.RecipientLine([new("Deniz", "d@x.example"), new("Burak", "b@x.example")]));
    }

    [Fact]
    public void Expanding_a_conversation_keeps_its_loaded_pictures()
    {
        var detail = new MailDetail(new EwsItemId("3", null), "Gündem", new MailboxAddress("Elif", "elif@sirket.example"), [], [], [],
            Now, Now, "<p>x</p>", true, true, Importance.Normal, []);
        var vm = new MessageDetailViewModel(detail, thread: [
            Message("3", "Elif", "En yeni"),
            Message("2", "Deniz", "Orta"),
            Message("1", "Elif", "En eski"),
        ]);
        Assert.True(vm.CanExpandThread);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.ExpandThreadCommand.Execute(null);

        Assert.False(vm.CanExpandThread);
        Assert.Equal([true, true, true], OpenStates(vm.DisplayHtml));
        Assert.Contains(nameof(MessageDetailViewModel.DisplayHtml), changed);

        // Nothing to open when every message is open already.
        var open = new MessageDetailViewModel(detail, thread: [Message("3", "Elif", "a"), Message("2", "Deniz", "b", isRead: false)]);
        Assert.False(open.CanExpandThread);
    }

    [Fact]
    public void Each_message_of_a_conversation_is_a_card_on_a_toned_page()
    {
        var html = MailFormat.PrepareForDisplay(MailFormat.BuildThreadHtml([Message("2", "Elif", "Yeni"), Message("1", "Deniz", "Eski")]), true, false);

        // White cards on a light gray page. The dark scheme gives both from the color set's message background, so a set
        // of the user's own colors the cards too.
        Assert.Contains("html{background:var(--pc-page,#f1f2f5)}", html);
        Assert.Contains(".pc-msg{background:var(--pc-card,#fff);", html);
        var dark = MailFormat.ApplyReadingPreferences(html, null, false, 100, MailFormat.PageColorScheme.Dark);
        Assert.Contains($"--pc-card:light-dark(#fff,{MailFormat.DarkPageBackground});", dark);
        Assert.Contains($"--pc-page:light-dark(#f1f2f5,color-mix(in srgb,{MailFormat.DarkPageBackground} 75%,#000))", dark);
        // "Light background" in the dark theme: the light cards again.
        Assert.DoesNotContain("--pc-card:", MailFormat.ApplyReadingPreferences(html, null, false, 100, MailFormat.PageColorScheme.Light));

        // A table wider than its card scrolls inside it; on paper there are no cards, and nothing is cut off.
        Assert.Contains(".pc-body{padding:0 14px 8px;overflow-x:auto}", html);
        var print = html[html.IndexOf("@media print{", StringComparison.Ordinal)..];
        Assert.Contains("html{background:none}", print);
        Assert.Contains("overflow:visible", print);
    }

    [Fact]
    public void Several_attachments_are_counted_and_summed()
    {
        var detail = new MailDetail(new EwsItemId("1", null), "Ekler", null, [], [], [], Now, Now, "", false, true, Importance.Normal,
        [
            new AttachmentInfo("a", "Program.pdf", "application/pdf", null, 312_422, false, false),
            new AttachmentInfo("b", "Liste.xlsx", null, null, 49_357, false, false),
        ]);

        var vm = new MessageDetailViewModel(detail);

        Assert.True(vm.HasSeveralAttachments);
        Assert.Equal($"2 ek · {MailFormat.FileSize(361_779)}", vm.AttachmentSummary);
    }

    [Fact]
    public void A_printout_starts_with_the_header_that_the_screen_hides()
    {
        var detail = new MailDetail(new EwsItemId("1", null), "Teklif", new MailboxAddress("Zeynep Arslan", "zeynep@sirket.example"),
            [new MailboxAddress("Deniz", "deniz@sirket.example")], [], [], Now, Now, "<html><body class=\"x\"><p>Metin</p></body></html>", true, true,
            Importance.Normal, []);

        var html = new MessageDetailViewModel(detail).DisplayHtml;

        var body = html.IndexOf("<body class=\"x\">", StringComparison.Ordinal);
        var header = html.IndexOf("<div class=\"pc-print\"", StringComparison.Ordinal);
        Assert.True(body >= 0 && header > body && header < html.IndexOf("Metin", StringComparison.Ordinal));
        Assert.Contains("@media screen{.pc-print{display:none}}", html);
        Assert.Contains("<b>Kimden:</b> Zeynep Arslan &lt;zeynep@sirket.example&gt;", html);
        Assert.Contains("<b>Kime:</b> Deniz", html);
        Assert.Contains("<b>Tarih:</b> " + System.Net.WebUtility.HtmlEncode(MailFormat.LongDate(Now)), html);
        Assert.DoesNotContain("Bilgi:", html); // no Cc, no line for it

        // A text message has no body tag of its own: the header goes at the start of the one added.
        var text = new MessageDetailViewModel(detail with { Body = "Sade metin", IsHtml = false }).DisplayHtml;
        Assert.True(text.IndexOf("pc-print", StringComparison.Ordinal) < text.IndexOf("Sade metin", StringComparison.Ordinal));
    }
}
