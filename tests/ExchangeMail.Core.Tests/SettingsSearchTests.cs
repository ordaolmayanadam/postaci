using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Finding a setting by typing part of its name, with or without Turkish letters.</summary>
public class SettingsSearchTests
{
    [Theory]
    [InlineData("görünüm", "GORUNUM")]
    [InlineData("gorunum", "Görünüm")]
    [InlineData("isik", "Işık")]
    [InlineData("İmza", "imza")]
    [InlineData("IMZA", "İmza")]
    [InlineData("koyu ileti", "Koyu ileti gövdeleri")]
    [InlineData("gövde koyu", "Koyu ileti gövdeleri")]
    [InlineData("  çağrı  ", "Cagri")]
    public void Matches_regardless_of_case_and_turkish_letters(string query, string text) =>
        Assert.True(SettingsSearch.Matches(query, text));

    [Fact]
    public void A_match_in_the_description_counts() =>
        Assert.True(SettingsSearch.Matches("zemin", "Renk seti", "Vurgu, takvim durumları ve ileti zemini"));

    [Fact]
    public void Every_word_must_appear() =>
        Assert.False(SettingsSearch.Matches("koyu xyz", "Koyu ileti gövdeleri"));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_query_matches_nothing(string query) => Assert.False(SettingsSearch.Matches(query, "Tema"));

    [Fact]
    public void Missing_texts_are_skipped()
    {
        Assert.False(SettingsSearch.Matches("tema", null, null));
        Assert.True(SettingsSearch.Matches("tema", null, "Tema"));
    }

    [Fact]
    public void Fold_maps_turkish_letters() => Assert.Equal("cgiiiosu cgiosu", SettingsSearch.Fold("ÇĞIİıÖŞÜ çğıöşü"));
}
