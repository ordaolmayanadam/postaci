using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The editor's emoji box: the common emoji, the last picked first, kept on this computer.</summary>
public class EmojiChoicesTests
{
    [Fact]
    public void Without_recent_emoji_the_box_shows_the_common_ones_in_order()
    {
        Assert.Equal(EmojiChoices.Common, EmojiChoices.Ordered([]));
        Assert.Equal(32, EmojiChoices.Common.Count);
        Assert.Equal(EmojiChoices.Common.Count, EmojiChoices.Common.Distinct().Count());
    }

    [Fact]
    public void The_last_picked_come_first_without_repeats()
    {
        var ordered = EmojiChoices.Ordered(["🚀", "☕"]);

        Assert.Equal(["🚀", "☕", "👍", "😊"], ordered.Take(4));
        Assert.Equal(EmojiChoices.Common.Count, ordered.Count);
        Assert.Equal(ordered.Count, ordered.Distinct().Count());
    }

    [Fact]
    public void A_recent_emoji_no_longer_in_the_box_is_left_out()
    {
        var ordered = EmojiChoices.Ordered(["🦄", "🎉"]);

        Assert.Equal("🎉", ordered[0]);
        Assert.DoesNotContain("🦄", ordered);
        Assert.Equal(EmojiChoices.Common.Count, ordered.Count);
    }

    [Fact]
    public void Picking_moves_the_emoji_to_the_front_and_keeps_at_most_eight()
    {
        List<string> recent = ["👍", "😊", "🙏", "✅", "😂", "🎉", "👏", "❤️"];

        Assert.Equal(["🙏", "👍", "😊", "✅", "😂", "🎉", "👏", "❤️"], EmojiChoices.Picked(recent, "🙏"));

        var withNew = EmojiChoices.Picked(recent, "🚀");
        Assert.Equal(EmojiChoices.RecentCount, withNew.Count);
        Assert.Equal("🚀", withNew[0]);
        Assert.DoesNotContain("❤️", withNew);
    }

    [Fact]
    public void Recent_emoji_are_kept_with_the_preferences()
    {
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "postaci-tests-" + Guid.NewGuid().ToString("N")));
        store.SavePreferences(new UserPreferences { RecentEmojis = EmojiChoices.Picked(["👍"], "☕") });

        Assert.Equal(["☕", "👍"], store.LoadPreferences().RecentEmojis);
    }
}
