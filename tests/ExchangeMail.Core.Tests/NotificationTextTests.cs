using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Text from mail on a Windows notification: Windows refuses the whole notification over one character XML does not allow.</summary>
public class NotificationTextTests
{
    [Fact]
    public void Characters_XML_does_not_allow_are_left_out()
    {
        Assert.Equal("Fatura hazır", NotificationText.Clean("Fatura\u0001 hazır\u000B"));
        Assert.Equal("ab", NotificationText.Clean("a\uD83Db")); // half of an emoji
        Assert.Equal("ab", NotificationText.Clean("a￾b"));
    }

    [Fact]
    public void What_is_allowed_stays_as_it_is()
    {
        const string text = "Merhaba 👋🏽 · ğüşiöç\tson\nsatır";
        Assert.Same(text, NotificationText.Clean(text));
        Assert.Equal("", NotificationText.Clean(null));
    }

    [Fact]
    public void Shortening_never_splits_an_emoji()
    {
        // The emoji's two halves sit on either side of the limit: cut there, the first half alone made the notification fail.
        var text = new string('a', 139) + "😀" + "devamı";
        var shortened = NotificationText.Shorten(text, 140);

        Assert.Equal(new string('a', 139) + "…", shortened);
        Assert.DoesNotContain(shortened, c => char.IsSurrogate(c));
    }

    [Fact]
    public void Shortening_keeps_a_joined_emoji_whole_or_leaves_it_out()
    {
        var family = "👨‍👩‍👧"; // three people joined into one emoji
        var shortened = NotificationText.Shorten("ab" + family + "cd", 4);

        Assert.Equal("ab…", shortened);
    }

    [Fact]
    public void Short_text_is_not_shortened_and_is_cleaned()
    {
        Assert.Equal("kısa", NotificationText.Shorten("kı\u0002sa", 140));
        Assert.Equal(new string('a', 140), NotificationText.Shorten(new string('a', 140), 140));
        Assert.Equal(new string('a', 140) + "…", NotificationText.Shorten(new string('a', 141), 140));
    }
}
