using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Recipient pills: text in and out, and which pills a warning marks.</summary>
public class RecipientTokenTests
{
    [Fact]
    public void Text_becomes_pills_and_back()
    {
        var (pills, typing) = RecipientTokens.Split("Elif Kaya <elif@sirket.com>; ali@ornek.example, \"Kaya, Can\" <can@sirket.com>; yaz");
        Assert.Equal(["elif@sirket.com", "ali@ornek.example", "can@sirket.com"], pills.Select(p => p.Address));
        Assert.Equal("Kaya, Can", pills[2].Name);
        Assert.Equal("yaz", typing);
        Assert.Equal("Elif Kaya <elif@sirket.com>; ali@ornek.example; \"Kaya, Can\" <can@sirket.com>; yaz", RecipientTokens.Join(pills, "yaz"));
        Assert.Equal("Elif Kaya <elif@sirket.com>", RecipientTokens.Join([pills[0]], " "));
    }

    [Fact]
    public void A_typed_word_that_is_no_address_stays_text() =>
        Assert.Equal((0, "elif"), (RecipientTokens.Split("elif").Pills.Count, RecipientTokens.Split("elif").Typing));

    [Theory]
    [InlineData("ali@ornek.example", true)]
    [InlineData("Ali <ali@ornek.example>", true)]
    [InlineData("ali", false)]
    [InlineData("", false)]
    public void Typed_text_becomes_a_pill_only_as_an_address(string text, bool pill) =>
        Assert.Equal(pill, RecipientTokens.TryParse(text, out _));

    private static RecipientMailTips Tip(string address, bool full = false, int? total = null, int? external = null) =>
        new(address, null, full, null, total, external, null, false, false, false);

    [Fact]
    public void Warnings_mark_their_pills()
    {
        var tips = new[] { Tip("full@sirket.com", full: true), Tip("out@ornek.example", total: 1, external: 1), Tip("ok@sirket.com"), Tip("big@sirket.com", total: 300) };
        var marks = RecipientTokens.Marks(tips, messageBytes: 0);
        Assert.Equal(RecipientMark.Warning, marks["FULL@sirket.com"]);
        Assert.Equal(RecipientMark.External, marks["out@ornek.example"]);
        Assert.Equal(RecipientMark.Warning, marks["big@sirket.com"]);
        Assert.False(marks.ContainsKey("ok@sirket.com"));
    }

    [Fact]
    public void Same_addresses_ignore_order_names_and_case()
    {
        Assert.True(RecipientTokens.SameAddresses("elif@sirket.com; can@sirket.com", "Can Demir <CAN@sirket.com>; Elif <elif@sirket.com>"));
        Assert.True(RecipientTokens.SameAddresses("", null));
        Assert.False(RecipientTokens.SameAddresses("elif@sirket.com", "elif@sirket.com; can@sirket.com"));
        Assert.False(RecipientTokens.SameAddresses("elif@sirket.com", "elif@sirket.com; yazilan"));
    }
}
