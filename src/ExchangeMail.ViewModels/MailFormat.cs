using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ExchangeMail.ViewModels;

public static partial class MailFormat
{
    /// <summary>
    /// The date at the end of a row: the time alone today, and yesterday under its own "Dün" heading
    /// (<paramref name="underOwnDay"/>); a weekday and time within the week; the date before that. A message opened
    /// under a newer conversation sits under the conversation's heading, so it names its day.
    /// </summary>
    public static string ListDate(DateTimeOffset value, DateTimeOffset? now = null, bool underOwnDay = true)
    {
        var local = value.ToLocalTime();
        var today = (now ?? DateTimeOffset.Now).ToLocalTime().Date;
        if (local.Date == today || (underOwnDay && local.Date == today.AddDays(-1)))
            return local.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (local.Date > today.AddDays(-7)) return local.ToString("ddd HH:mm", CultureInfo.CurrentCulture);
        return local.ToString("d", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// The heading a message goes under in the list: today, yesterday, this week, last week, earlier this month
    /// (when the month began before last week), then its month: "Ekim 2026". Weeks start on the culture's first day.
    /// </summary>
    public static string DayGroup(DateTimeOffset value, DateTimeOffset now)
    {
        var day = value.ToLocalTime().Date;
        var today = now.ToLocalTime().Date;
        var culture = CultureInfo.CurrentCulture;
        var thisWeek = today.AddDays(-(((int)today.DayOfWeek - (int)culture.DateTimeFormat.FirstDayOfWeek + 7) % 7));
        var lastWeek = thisWeek.AddDays(-7);
        var thisMonth = new DateTime(today.Year, today.Month, 1);
        if (day >= today) return Strings.Mail_GroupToday;
        if (day == today.AddDays(-1)) return Strings.Mail_GroupYesterday;
        if (day >= thisWeek) return Strings.Mail_GroupThisWeek;
        if (day >= lastWeek) return Strings.Mail_GroupLastWeek;
        if (day >= thisMonth) return Strings.Mail_GroupThisMonth;
        return day.ToString("Y", culture);
    }

    public static string LongDate(DateTimeOffset? value) =>
        value?.ToLocalTime().ToString("f", CultureInfo.CurrentCulture) ?? "";

    /// <summary>
    /// The date beside the sender in the reading pane, short enough for one line: "Pzt 30 Kasım, 20:00"; another
    /// year's with the year: "30 Kasım 2025, 20:00". The full date is <see cref="LongDate"/>.
    /// </summary>
    public static string HeaderDate(DateTimeOffset? value, DateTimeOffset? now = null)
    {
        if (value is not { } v) return "";
        var local = v.ToLocalTime();
        var culture = CultureInfo.CurrentCulture;
        var day = local.Year == (now ?? DateTimeOffset.Now).ToLocalTime().Year
            ? local.ToString("ddd", culture) + " " + DayMonth(local.DateTime)
            : DayMonthYear(local.DateTime);
        return day + ", " + local.ToString("t", culture);
    }

    /// <summary>Day and month in the culture's order: "3 Mart", "3 March" or "March 3".</summary>
    public static string DayMonth(DateTime value) => value.ToString("M", CultureInfo.CurrentCulture);

    /// <summary><see cref="DayMonth"/> with the year: "3 Mart 2026" or "March 3, 2026".</summary>
    public static string DayMonthYear(DateTime value) =>
        value.ToString(CultureInfo.CurrentCulture.DateTimeFormat.MonthDayPattern.StartsWith('d') ? "d MMMM yyyy" : "MMMM d, yyyy",
            CultureInfo.CurrentCulture);

    /// <summary>
    /// A span of days, naming the month and year once where they are shared: "23–29 Kasım 2026" or
    /// "November 23–29, 2026"; "30 Kasım – 6 Aralık 2026"; across years both dates in full.
    /// </summary>
    public static string DayRange(DateTime first, DateTime last)
    {
        var culture = CultureInfo.CurrentCulture;
        var dayFirst = culture.DateTimeFormat.MonthDayPattern.StartsWith('d');
        if (first.Year != last.Year) return $"{DayMonthYear(first)} – {DayMonthYear(last)}";
        if (first.Month != last.Month) return $"{DayMonth(first)} – {DayMonthYear(last)}";
        var month = last.ToString("MMMM", culture);
        return dayFirst ? $"{first.Day}–{last.Day} {month} {last.Year}" : $"{month} {first.Day}–{last.Day}, {last.Year}";
    }

    public static string FileSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };

    /// <summary>Turns what the user typed in the compose body into HTML.</summary>
    public static string PlainTextToHtml(string text)
    {
        var sb = new StringBuilder("<div style=\"font-family:'Segoe UI',Calibri,Arial,sans-serif;font-size:11pt\">");
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append("<br>");
            sb.Append(WebUtility.HtmlEncode(lines[i]).Replace("  ", " &nbsp;"));
        }
        return sb.Append("</div>").ToString();
    }

    /// <summary>
    /// Prepares a message body for the reading pane: adds a Content-Security-Policy that blocks scripts
    /// and, unless <paramref name="allowRemote"/> is set, remote images/styles (tracking pixels).
    /// </summary>
    public static string PrepareForDisplay(string body, bool isHtml, bool allowRemote)
    {
        var html = isHtml
            ? body
            : $"<pre style=\"white-space:pre-wrap;font-family:inherit;font-size:inherit\">{WebUtility.HtmlEncode(body)}</pre>";

        var remote = allowRemote ? " https: http:" : "";
        var head =
            $"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:{remote}; style-src 'unsafe-inline'{remote}; font-src data:{remote}\">" +
            "<meta charset=\"utf-8\"><style>body{font-family:'Segoe UI',Calibri,sans-serif;font-size:10.5pt;margin:12px;word-wrap:break-word}img{max-width:100%;height:auto}</style>";

        var match = HeadTag().Match(html);
        if (match.Success) return html.Insert(match.Index + match.Length, head);
        match = HtmlTag().Match(html);
        if (match.Success) return html.Insert(match.Index + match.Length, "<head>" + head + "</head>");
        return "<!DOCTYPE html><html><head>" + head + "</head><body>" + html + "</body></html>";
    }

    public static bool HasRemoteContent(string html) => RemoteReference().IsMatch(html);

    /// <summary>
    /// Background of dark message bodies and editors, from the color set in use: the tone of the reading pane's cards, so the
    /// body reads as another card. An opaque color, because WebView2 cannot show the window's Mica through itself
    /// (transparent areas show the theme's solid base color). The built-in sets use #3A3A42, a card on the dark slate
    /// Mica (AppBackdrop) as it shows on screen; the tint is strong enough that the wallpaper barely changes it.
    /// </summary>
    public static string DarkPageBackground => Theming.ColorSetLibrary.Shared.Current.Dark.MessageBackground;

    /// <summary>The color scheme a message body is shown in.</summary>
    public enum PageColorScheme
    {
        /// <summary>The browser's default (light).</summary>
        Default,
        /// <summary>
        /// Offers a dark scheme on <see cref="DarkPageBackground"/>: text and background the message leaves unset
        /// turn dark, and colors it sets itself are adapted by <see cref="DarkMessageColors"/>.
        /// </summary>
        Dark,
        /// <summary>Light, also while the viewer reports prefers-color-scheme: dark (one message shown light in dark mode).</summary>
        Light,
    }

    /// <summary>
    /// Styles of the conversation document: each message a card on a page a shade darker (--pc-card and --pc-page, which
    /// <see cref="ApplyReadingPreferences"/> sets for the dark scheme). Its header text takes the text color, dimmed, not
    /// a fixed gray, so it reads in the dark scheme too. The class names are prefixed so a message's own styles don't
    /// reach them. Printing leaves out the folded messages, and the cards: a rule between the messages, as wide as the
    /// paper allows.
    /// </summary>
    private const string ThreadStyle =
        "<style>" +
        "html{background:var(--pc-page,#f1f2f5)}" +
        "body{margin:10px}" +
        ".pc-msg{background:var(--pc-card,#fff);border:1px solid rgba(128,128,128,.2);border-radius:8px;overflow:hidden}" +
        ".pc-msg+.pc-msg{margin-top:8px}" +
        ".pc-msg>summary{list-style:none;display:flex;align-items:flex-start;gap:10px;padding:10px 14px;border-radius:7px;font-family:'Segoe UI',sans-serif;font-size:12px;cursor:default}" +
        ".pc-msg>summary::-webkit-details-marker{display:none}" +
        ".pc-msg>summary:hover{background:rgba(128,128,128,.12)}" +
        ".pc-msg>summary:focus-visible{outline:2px solid;outline-offset:-2px}" +
        ".pc-main{flex:1;min-width:0}" +
        ".pc-line{display:flex;align-items:baseline;gap:8px;line-height:24px}" +
        ".pc-name{flex:none;max-width:60%;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:14px;font-weight:600}" +
        ".pc-preview{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:13px;opacity:.7}" +
        ".pc-date{flex:none;margin-left:auto;opacity:.7}" +
        ".pc-to{display:block;opacity:.7}" +
        ".pc-msg[open] .pc-preview,.pc-msg:not([open]) .pc-to{display:none}" +
        ".pc-body{padding:0 14px 8px;overflow-x:auto}" +
        "@media screen{.pc-print{display:none}}" +
        "@media print{html{background:none}.pc-msg:not([open]){display:none}" +
        ".pc-msg,.pc-msg+.pc-msg{margin:0;background:none;border:none;border-radius:0;overflow:visible}" +
        ".pc-msg[open]~.pc-msg[open]{border-top:1px solid rgba(128,128,128,.35)}" +
        ".pc-msg>summary{padding-left:0;padding-right:0}.pc-body{padding-left:0;padding-right:0;overflow:visible}}" +
        "</style>";

    /// <summary>Whether a conversation's message is shown open: the newest, the unread ones, or all when asked.</summary>
    public static bool IsOpenInThread(Core.Models.ThreadMessage message, int index, bool expandAll) =>
        expandAll || index == 0 || !message.IsRead;

    /// <summary>
    /// One HTML document for a conversation, a card for each message, newest first: the newest and unread messages
    /// open, each under a header like the single message's (sender, short date at the right, recipients); the older
    /// ones folded to a line with sender, first line and date, which opens in place (HTML details, no script). Header
    /// values are encoded; the bodies go through the same display policy (CSP, no scripts) as a single message.
    /// </summary>
    public static string BuildThreadHtml(IReadOnlyList<Core.Models.ThreadMessage> messages, bool expandAll = false, DateTimeOffset? now = null)
    {
        var sb = new StringBuilder(ThreadStyle).Append("<div>");
        for (var i = 0; i < messages.Count; i++)
        {
            var m = messages[i];
            var name = m.From?.Display ?? "";
            var (fill, text) = AvatarColor.LightColors[AvatarColor.Index(string.IsNullOrEmpty(m.From?.Address) ? name : m.From.Address)];
            sb.Append(IsOpenInThread(m, i, expandAll) ? "<details class=\"pc-msg\" open><summary>" : "<details class=\"pc-msg\"><summary>")
              // The sender's initials in their color, as in the list and on person cards.
              .Append("<span aria-hidden=\"true\" style=\"flex:none;width:24px;height:24px;border-radius:50%;display:inline-flex;align-items:center;justify-content:center;font-size:10px;font-weight:600;")
              .Append("background-color:").Append(fill).Append(";color:").Append(text).Append("\">")
              .Append(WebUtility.HtmlEncode(AvatarColor.Initials(name))).Append("</span>")
              .Append("<span class=\"pc-main\"><span class=\"pc-line\"><span class=\"pc-name\">").Append(WebUtility.HtmlEncode(name)).Append("</span>")
              .Append("<span class=\"pc-preview\">").Append(WebUtility.HtmlEncode(FirstLine(m))).Append("</span>")
              .Append("<span class=\"pc-date\" title=\"").Append(WebUtility.HtmlEncode(LongDate(m.Received))).Append("\">")
              .Append(WebUtility.HtmlEncode(HeaderDate(m.Received, now))).Append("</span></span>");
            if (m.To.Count > 0)
                sb.Append("<span class=\"pc-to\" title=\"").Append(WebUtility.HtmlEncode(string.Join("; ", m.To.Select(a => a.Display)))).Append("\">")
                  .Append(WebUtility.HtmlEncode(Strings.Mail_ToLabel)).Append(' ').Append(WebUtility.HtmlEncode(RecipientLine(m.To))).Append("</span>");
            sb.Append("</span></summary><div class=\"pc-body\">");
            if (m.Body.Length > 0)
                sb.Append(m.IsHtml ? ExtractBodyHtml(m.Body) : WebUtility.HtmlEncode(m.Body).ReplaceLineEndings("<br>"));
            else
                sb.Append("<p>").Append(WebUtility.HtmlEncode(m.Preview)).Append("</p>");
            sb.Append("</div></details>");
        }
        return sb.Append("</div>").ToString();
    }

    /// <summary>Recipients as the list joins them: "A, B, C ve 3 kişi daha" (see <see cref="ShownRecipients"/>).</summary>
    public static string RecipientLine(IReadOnlyList<Core.Models.MailboxAddress> people)
    {
        var shown = ShownRecipients(people.Count);
        var line = string.Join(", ", people.Take(shown).Select(p => p.Display));
        return shown == people.Count ? line : line + " " + Loc.Format(Strings.Mail_MoreRecipients, people.Count - shown);
    }

    /// <summary>What a folded message shows after the sender: the start of its text on one line.</summary>
    private static string FirstLine(Core.Models.ThreadMessage m)
    {
        var text = m.Preview.Length > 0 ? m.Preview : m.IsHtml ? HtmlToPlainText(m.Body) : m.Body;
        text = Whitespace().Replace(text, " ").Trim();
        return text.Length > 200 ? text[..200] : text;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// A header for printing only (hidden on screen): the subject, then label and value rows (from, to, date). Put
    /// at the start of the body by <see cref="AddPrintHeader"/>.
    /// </summary>
    public static string PrintHeader(string subject, IEnumerable<(string Label, string Value)> rows)
    {
        var sb = new StringBuilder("<div class=\"pc-print\" style=\"font-family:'Segoe UI',sans-serif;font-size:12px;margin:0 0 14px;padding-bottom:10px;border-bottom:1px solid rgba(128,128,128,.5)\">")
            .Append("<div style=\"font-size:18px;font-weight:600;margin-bottom:6px\">").Append(WebUtility.HtmlEncode(subject)).Append("</div>");
        foreach (var (label, value) in rows.Where(r => r.Value.Length > 0))
            sb.Append("<div><b>").Append(WebUtility.HtmlEncode(label)).Append("</b> ").Append(WebUtility.HtmlEncode(value)).Append("</div>");
        return sb.Append("</div>").ToString();
    }

    /// <summary>Puts <paramref name="header"/> (with its screen-hiding style) at the start of the body of prepared HTML.</summary>
    public static string AddPrintHeader(string preparedHtml, string header)
    {
        header = "<style>@media screen{.pc-print{display:none}}</style>" + header;
        var body = BodyTag().Match(preparedHtml);
        if (body.Success) return preparedHtml.Insert(body.Index + body.Length, header);
        var index = preparedHtml.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return index >= 0 ? preparedHtml.Insert(index + "</head>".Length, header) : header + preparedHtml;
    }

    [GeneratedRegex(@"<body\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BodyTag();

    /// <summary>
    /// A subject without the reply and forward prefixes clients add ("RE:", "FW:", Outlook's Turkish ones, German
    /// "AW:"/"WG:", …), however many: a conversation's topic. The subject itself when nothing is left.
    /// </summary>
    public static string ConversationTopic(string subject)
    {
        var topic = ReplyPrefixes().Replace(subject, "").Trim();
        return topic.Length > 0 ? topic : subject;
    }

    [GeneratedRegex(@"^\s*(?:(?:re|fw|fwd|ynt|ilt|\u0130lt|aw|wg|sv|vs)\s*(?:\[\d+\])?\s*:\s*)+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReplyPrefixes();

    /// <summary>
    /// How many names a recipient line shows before "and N more": all of up to four, else the first three (so the rest
    /// is always at least two people).
    /// </summary>
    public static int ShownRecipients(int count) => count > 4 ? 3 : count;

    public const string DefaultComposeFont = "Segoe UI";
    public const int DefaultComposeFontSize = 11;

    /// <summary>A CSS font-family list: the chosen font first, then common fallbacks.</summary>
    public static string FontStack(string? family, string fallback = "Segoe UI")
    {
        var first = string.IsNullOrWhiteSpace(family) ? fallback : family.Trim();
        // Font names are user/system supplied; keep them from breaking out of the CSS string.
        first = new string(first.Where(c => c is not ('\'' or '"' or '\\' or ';' or '{' or '}' or '<' or '>')).ToArray());
        return $"'{first}','Segoe UI',Calibri,Arial,sans-serif";
    }

    /// <summary>Wraps HTML written in the app's editor so recipients see the sender's font and size.</summary>
    public static string WrapComposedHtml(string innerHtml, string? fontFamily = null, int fontSizePt = DefaultComposeFontSize) =>
        $"<div style=\"font-family:{FontStack(fontFamily, DefaultComposeFont)};font-size:{fontSizePt}pt\">" + innerHtml + "</div>";

    /// <summary>
    /// Applies the reader's preferences to HTML prepared by <see cref="PrepareForDisplay"/>: a default font (messages
    /// that set their own fonts keep them unless <paramref name="overrideFonts"/>), a zoom level in percent and the
    /// color scheme (see <see cref="PageColorScheme"/>).
    /// </summary>
    public static string ApplyReadingPreferences(string preparedHtml, string? fontFamily, bool overrideFonts, int zoomPercent,
        PageColorScheme scheme = PageColorScheme.Default)
    {
        if (scheme == PageColorScheme.Dark) preparedHtml = DarkMessageColors.Apply(preparedHtml);
        var css = new StringBuilder();
        css.Append(scheme switch
        {
            // :where() keeps the background below any the message gives html itself; a body background of its own
            // still shows over it. A conversation's cards take that background, on a darker page (see ThreadStyle).
            // Every color is a pair, so a printout, which is always light, has the light one. The scheme holds for every
            // element, or one that asks for light only would mix the two.
            PageColorScheme.Dark => ":root,:root *{color-scheme:light dark!important}" +
                $":root{{--pc-card:light-dark(#fff,{DarkPageBackground});--pc-page:light-dark(#f1f2f5,color-mix(in srgb,{DarkPageBackground} 75%,#000))}}" +
                $":where(html){{background:light-dark(#fff,{DarkPageBackground})}}",
            // :where() keeps this below any background the message gives html itself.
            PageColorScheme.Light => ":root{color-scheme:light}:where(html){background:#fff}",
            _ => "",
        });
        if (!string.IsNullOrWhiteSpace(fontFamily))
        {
            var stack = FontStack(fontFamily);
            css.Append(overrideFonts
                ? $"body,body *{{font-family:{stack} !important}}"
                : $"body{{font-family:{stack}}}");
        }
        if (zoomPercent is > 0 and not 100) css.Append(FormattableString.Invariant($"html{{zoom:{zoomPercent / 100.0:0.##}}}"));
        if (css.Length == 0) return preparedHtml;

        var style = "<style>" + css + "</style>";
        var index = preparedHtml.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return index >= 0 ? preparedHtml.Insert(index, style) : style + preparedHtml;
    }

    /// <summary>What is inside &lt;head&gt; (styles of the original message), or null when there is none.</summary>
    public static string? ExtractHead(string html)
    {
        var match = HeadContent().Match(html);
        return match.Success ? ScriptBlock().Replace(match.Groups[1].Value, "") : null;
    }

    /// <summary>Returns what is inside &lt;body&gt; (or the whole fragment), without scripts, for loading into the editor.</summary>
    public static string ExtractBodyHtml(string html)
    {
        var match = BodyContent().Match(html);
        var inner = match.Success ? match.Groups[1].Value : html;
        return ScriptBlock().Replace(inner, "");
    }

    /// <summary>Rough HTML → text conversion for editing short HTML snippets (automatic replies, event descriptions).</summary>
    public static string HtmlToPlainText(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var text = ExtractBodyHtml(html);
        text = StyleBlock().Replace(text, "");
        text = LineBreakTag().Replace(text, "\n");
        text = BlockEndTag().Replace(text, "\n");
        text = AnyTag().Replace(text, "");
        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');
        text = ExtraBlankLines().Replace(text.Replace("\r\n", "\n"), "\n\n");
        return text.Trim();
    }

    public static string ReplaceContentId(string html, string contentId, string replacement)
    {
        var id = contentId.Trim('<', '>');
        return Regex.Replace(html, "cid:" + Regex.Escape(id), replacement.Replace("$", "$$"), RegexOptions.IgnoreCase);
    }

    public static bool ReferencesContentId(string html, string? contentId) =>
        !string.IsNullOrEmpty(contentId) && html.Contains("cid:" + contentId.Trim('<', '>'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The data: URI that shows an inline image in the editor. The content id is added as a parameter, which browsers
    /// ignore, so that no two images share a URI.
    /// </summary>
    public static string InlineImageUri(string contentType, string contentId, byte[] content) =>
        $"data:{contentType};cid={Uri.EscapeDataString(contentId.Trim('<', '>'))};base64,{Convert.ToBase64String(content)}";

    /// <summary>
    /// Pictures pasted or inserted in the editor are data: URIs, which Outlook and many other mail programs do not
    /// show. Each one becomes an inline attachment and its src a cid: reference to it; the attachments are returned
    /// with the data: URI they replace. A picture that is there more than once is attached once.
    /// </summary>
    public static string ExtractInlineImages(string html, List<(string DataUri, Core.Models.OutgoingAttachment Attachment)> pictures)
    {
        return DataImageSource().Replace(html, m =>
        {
            var uri = m.Groups["uri"].Value;
            if (pictures.Find(p => p.DataUri == uri).Attachment is { } same)
                return m.Groups["prefix"].Value + "cid:" + same.ContentId + m.Groups["quote"].Value;
            byte[] content;
            try
            {
                content = Convert.FromBase64String(m.Groups["data"].Value);
            }
            catch (FormatException)
            {
                return m.Value; // not valid base64: left as it is
            }
            var type = m.Groups["type"].Value.ToLowerInvariant();
            var contentId = $"{Guid.NewGuid():N}@postaci";
            var extension = type switch { "image/jpeg" => ".jpg", "image/svg+xml" => ".svg", _ => "." + type["image/".Length..] };
            pictures.Add((uri, new Core.Models.OutgoingAttachment($"image{pictures.Count + 1:000}{extension}", type, content, contentId)));
            return m.Groups["prefix"].Value + "cid:" + contentId + m.Groups["quote"].Value;
        });
    }

    [GeneratedRegex(@"(?<prefix>\bsrc\s*=\s*(?<quote>[""']))(?<uri>data:(?<type>image/[a-z0-9.+-]+)(?:;cid=[^;,""']*)?;base64,(?<data>[a-z0-9+/=\s]+))\k<quote>", RegexOptions.IgnoreCase)]
    private static partial Regex DataImageSource();

    public static string GuessContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".txt" or ".log" => "text/plain",
        ".csv" => "text/csv",
        ".htm" or ".html" => "text/html",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".zip" => "application/zip",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".doc" => "application/msword",
        ".xls" => "application/vnd.ms-excel",
        ".eml" => "message/rfc822",
        _ => "application/octet-stream",
    };

    [GeneratedRegex(@"<body[^>]*>(.*)</body>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex BodyContent();

    [GeneratedRegex(@"<head[^>]*>(.*?)</head>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HeadContent();

    [GeneratedRegex(@"<script\b.*?</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptBlock();

    [GeneratedRegex(@"<style\b.*?</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex StyleBlock();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreakTag();

    [GeneratedRegex(@"</(p|div|li|tr|h[1-6])\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEndTag();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"\n[ \t]*\n(\s*\n)+")]
    private static partial Regex ExtraBlankLines();

    [GeneratedRegex(@"<head[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadTag();

    [GeneratedRegex(@"<html[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"(src|background)\s*=\s*[""']?\s*https?://|url\(\s*[""']?\s*https?://", RegexOptions.IgnoreCase)]
    private static partial Regex RemoteReference();
}

public static partial class RecipientParser
{
    /// <summary>
    /// Parses "Ali Veli &lt;ali@sirket.com&gt;; ayse@sirket.com" into addresses.
    /// Tokens that are not addresses are returned in <paramref name="invalid"/>.
    /// </summary>
    public static List<string> Parse(string? text, out List<string> invalid)
    {
        var result = new List<string>();
        invalid = [];
        if (string.IsNullOrWhiteSpace(text)) return result;

        foreach (var raw in SplitTokens(text))
        {
            var token = raw.Trim();
            if (token.Length == 0) continue;
            var angle = AngleAddress().Match(token);
            var address = angle.Success ? angle.Groups[1].Value.Trim() : token;
            if (SimpleAddress().IsMatch(address))
            {
                if (!result.Contains(address, StringComparer.OrdinalIgnoreCase)) result.Add(address);
            }
            else invalid.Add(token);
        }
        return result;
    }

    /// <summary>The complete addresses with the names typed before them ("Ali Veli &lt;ali@sirket.com&gt;"); others are skipped.</summary>
    public static List<Core.Models.MailboxAddress> ParseNamed(string? text)
    {
        var result = new List<Core.Models.MailboxAddress>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var raw in SplitTokens(text))
        {
            var token = raw.Trim();
            var angle = AngleAddress().Match(token);
            var address = angle.Success ? angle.Groups[1].Value.Trim() : token;
            if (!SimpleAddress().IsMatch(address) || result.Any(r => string.Equals(r.Address, address, StringComparison.OrdinalIgnoreCase))) continue;
            var name = angle.Success ? token[..angle.Index].Trim().Trim('"').Trim() : "";
            result.Add(new Core.Models.MailboxAddress(name, address));
        }
        return result;
    }

    /// <summary>Returns the text after the last separator: the part the user is currently typing.</summary>
    public static string LastToken(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var index = text.LastIndexOfAny([';', ',']);
        return text[(index + 1)..].Trim();
    }

    public static string ReplaceLastToken(string? text, string replacement)
    {
        text ??= "";
        var index = text.LastIndexOfAny([';', ',']);
        var prefix = index < 0 ? "" : text[..(index + 1)].TrimEnd() + " ";
        return prefix + replacement + "; ";
    }

    // Splits on ; and , but not inside quotes ("Veli, Ali" <ali@x>).
    internal static IEnumerable<string> SplitTokens(string text)
    {
        var start = 0;
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') inQuotes = !inQuotes;
            else if (!inQuotes && text[i] is ';' or ',')
            {
                yield return text[start..i];
                start = i + 1;
            }
        }
        yield return text[start..];
    }

    [GeneratedRegex(@"<([^<>]+)>")]
    private static partial Regex AngleAddress();

    [GeneratedRegex(@"^[^\s@<>""]+@[^\s@<>""]+\.[^\s@<>""]+$")]
    private static partial Regex SimpleAddress();
}
