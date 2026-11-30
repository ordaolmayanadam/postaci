using System.Text;
using System.Text.RegularExpressions;

namespace ExchangeMail.ViewModels;

/// <summary>
/// "Did you forget the attachment?": finds a word that promises an attachment ("ekte", "attached"…) in the subject or
/// in what the user wrote. The quoted original of a reply or forward and the signature are not looked at. Turkish and
/// English are searched together, whatever the interface language, since either may be written.
/// </summary>
public static partial class AttachmentReminder
{
    /// <summary>The word as written, or null when nothing in the message promises an attachment.</summary>
    public static string? Find(string subject, string html, string signatureHtml)
    {
        var text = MailFormat.HtmlToPlainText(OwnPart(html));
        var signature = MailFormat.HtmlToPlainText(signatureHtml).Trim();
        if (signature.Length > 0) text = text.Replace(signature, " ", StringComparison.Ordinal);
        return FindIn(subject) ?? FindIn(text);
    }

    private static string? FindIn(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = Words().Match(Fold(text));
        return match.Success ? text.Substring(match.Index, match.Length) : null;
    }

    /// <summary>The body up to the quoted original Exchange adds to replies and forwards.</summary>
    private static string OwnPart(string html)
    {
        var cut = html.Length;
        var reply = html.IndexOf("divRplyFwdMsg", StringComparison.OrdinalIgnoreCase);
        if (reply >= 0) cut = Math.Max(0, html.LastIndexOf('<', reply));
        var rule = html.IndexOf("<hr", StringComparison.OrdinalIgnoreCase);
        if (rule >= 0 && rule < cut) cut = rule;
        return html[..cut];
    }

    // Lower case without Turkish letters, one character for one, so match positions stay those of the text.
    private static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            folded.Append(c switch
            {
                'ç' or 'Ç' => 'c',
                'ğ' or 'Ğ' => 'g',
                'ı' or 'İ' or 'I' => 'i',
                'ö' or 'Ö' => 'o',
                'ş' or 'Ş' => 's',
                'ü' or 'Ü' => 'u',
                _ => char.ToLowerInvariant(c),
            });
        }
        return folded.ToString();
    }

    // Folded forms. "ek" alone is left out: "bir ek soru" is no attachment.
    [GeneratedRegex(@"\b(ekteki|ektedir|ekte|ekli|ekledim|eklenmistir|ek\s+olarak|ilistirdim|ilistirilmistir|attachments|attachment|attached|enclosed)\b")]
    private static partial Regex Words();
}

/// <summary>The answer to "did you forget the attachment?".</summary>
public enum AttachmentChoice { AddAttachment, SendAnyway, Cancel }
