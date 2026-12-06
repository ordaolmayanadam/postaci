using System.Globalization;
using System.Text;
using System.Xml;

namespace ExchangeMail.ViewModels;

/// <summary>
/// Text from mail (sender, subject, preview, place) made fit for a Windows notification. Notifications are XML, and
/// Windows refuses the whole notification over a single character XML does not allow: a control character, or half
/// of an emoji left by cutting the text in its middle.
/// </summary>
public static class NotificationText
{
    /// <summary>The text without the characters XML does not allow; the same string when it has none.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (IsClean(text)) return text;

        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c))
            {
                clean.Append(c).Append(text[++i]);
            }
            else if (XmlConvert.IsXmlChar(c))
            {
                clean.Append(c);
            }
        }
        return clean.ToString();
    }

    /// <summary>
    /// The cleaned text, cut to at most <paramref name="max"/> characters (and "…") when longer; an emoji, joined
    /// ones included, stays whole or goes whole.
    /// </summary>
    public static string Shorten(string? text, int max)
    {
        var clean = Clean(text);
        if (clean.Length <= max) return clean;

        var length = 0;
        while (length < clean.Length)
        {
            var next = StringInfo.GetNextTextElementLength(clean, length);
            if (length + next > max) break;
            length += next;
        }
        return clean[..length] + "…";
    }

    private static bool IsClean(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i])) i++;
            else if (!XmlConvert.IsXmlChar(text[i])) return false;
        }
        return true;
    }
}
