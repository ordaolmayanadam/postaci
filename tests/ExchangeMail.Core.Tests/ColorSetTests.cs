using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using ExchangeMail.ViewModels.Theming;

namespace ExchangeMail.Core.Tests;

/// <summary>The color set (JSON) behind status colors and the dark message page, and how a status picks its color.</summary>
public class ColorSetTests
{
    [Theory]
    [InlineData(FreeBusyStatus.Busy, false, StatusKind.Busy)]
    [InlineData(FreeBusyStatus.Tentative, false, StatusKind.Tentative)]
    [InlineData(FreeBusyStatus.OOF, false, StatusKind.Away)]
    [InlineData(FreeBusyStatus.Free, false, StatusKind.Free)]
    [InlineData(FreeBusyStatus.WorkingElsewhere, false, StatusKind.Free)]
    [InlineData(FreeBusyStatus.NoData, false, StatusKind.Free)]
    [InlineData(FreeBusyStatus.Busy, true, StatusKind.Cancelled)]
    [InlineData(FreeBusyStatus.Free, true, StatusKind.Cancelled)]
    public void A_status_kind_follows_free_busy_and_cancellation(FreeBusyStatus status, bool cancelled, StatusKind expected) =>
        Assert.Equal(expected, StatusKinds.Of(status, cancelled));

    [Fact]
    public void The_default_set_keeps_todays_colors()
    {
        var set = ColorSet.Default;
        Assert.Equal("Windows", set.Name);
        foreach (var values in new[] { set.Light, set.Dark })
        {
            Assert.Equal("#0F6CBD", values.Status(StatusKind.Busy));
            Assert.Equal("#C19C00", values.Status(StatusKind.Tentative));
            Assert.Equal("#8764B8", values.Status(StatusKind.Away));
            Assert.Equal("#8A8A8A", values.Status(StatusKind.Free));
            Assert.Equal("#C42B1C", values.Status(StatusKind.Cancelled));
        }
        Assert.Equal("#FFFFFF", set.Light.MessageBackground);
        Assert.Equal("#2C2C2C", set.Dark.MessageBackground);
        Assert.Equal("#2C2C2C", MailFormat.DarkPageBackground);
        Assert.Null(set.Light.Accent);
        Assert.Null(set.Dark.Accent);
        Assert.Equal("#C42B1C", set.Light.Importance);
        Assert.Equal("#FF99A4", set.Dark.Importance);
        Assert.Equal("#C42B1C", set.Light.NowLine);
        Assert.Equal("#FF99A4", set.Dark.NowLine);
    }

    [Fact]
    public void New_keys_fall_back_for_older_sets()
    {
        var set = ColorSet.Parse("""{ "name": "Old", "light": { "statusBusy": "#112233" } }""");
        Assert.Equal("#C42B1C", set.Light.Importance);
        Assert.Equal("#FF99A4", set.Dark.NowLine);
    }

    [Theory]
    [InlineData("""{ "light": { } }""")]
    [InlineData("""{ "light": { "accent": null } }""")]
    public void Accent_is_optional(string json) => Assert.Null(ColorSet.Parse(json).Light.Accent);

    [Fact]
    public void Accent_on_one_theme_only()
    {
        var set = ColorSet.Parse("""{ "light": { "accent": "#0d60b2" } }""");
        Assert.Equal("#0D60B2", set.Light.Accent);
        Assert.Null(set.Dark.Accent);
    }

    [Fact]
    public void Bad_accent_names_its_key() =>
        Assert.Contains("light.accent", Assert.Throws<FormatException>(() => ColorSet.Parse("""{ "light": { "accent": "blue" } }""")).Message);

    [Fact]
    public void Json_round_trips()
    {
        foreach (var set in ColorSet.BuiltIns) Assert.Equal(set, ColorSet.Parse(set.ToJson()));
        Assert.Contains("\"accent\": null", ColorSet.Default.ToJson());
    }

    [Fact]
    public void Built_ins_are_windows_then_postaci_blue()
    {
        Assert.Equal(["Windows", "Postacı mavisi"], ColorSet.BuiltIns.Select(s => s.Name));
        Assert.Same(ColorSet.BuiltIns[0], ColorSet.Default);
        Assert.True(ColorSet.BuiltIns[1].IsBuiltIn);
        Assert.False((ColorSet.Default with { Name = "Mine" }).IsBuiltIn);
    }

    [Fact]
    public void Postaci_blue_values()
    {
        var blue = ColorSet.BuiltIns[1];
        Assert.Equal("#0D60B2", blue.Light.Accent);
        Assert.Equal("#6CB8F6", blue.Dark.Accent);
        Assert.Equal("#1A7ACF", blue.Light.StatusBusy);
        Assert.Equal("#1A7ACF", blue.Dark.StatusBusy);
        Assert.Equal(ColorSet.Default.Light with { Accent = "#0D60B2", StatusBusy = "#1A7ACF" }, blue.Light);
        Assert.Equal(ColorSet.Default.Dark with { Accent = "#6CB8F6", StatusBusy = "#1A7ACF" }, blue.Dark);
    }

    [Fact]
    public void Keys_and_get_with()
    {
        Assert.Equal(["accent", "statusBusy", "statusTentative", "statusAway", "statusFree", "statusCancelled", "importance", "nowLine", "messageBackground"], ColorSet.Keys);
        var light = ColorSet.Default.Light;
        foreach (var key in ColorSet.Keys) Assert.Equal(light.Get(key), light.With(key, light.Get(key)).Get(key));
        var changed = light.With("nowLine", "#123456");
        Assert.Equal("#123456", changed.NowLine);
        Assert.Equal("#C42B1C", light.NowLine);
        Assert.Null(light.With("accent", "#ABCDEF").With("accent", null).Accent);
        Assert.Throws<ArgumentException>(() => light.Get("nope"));
    }

    [Fact]
    public void A_partial_set_takes_the_rest_from_the_default()
    {
        var set = ColorSet.Parse("""{ "name": "Mine", "dark": { "statusBusy": "#112233" } }""");
        Assert.Equal("Mine", set.Name);
        Assert.Equal("#112233", set.Dark.StatusBusy);
        Assert.Equal("#C19C00", set.Dark.StatusTentative);
        Assert.Equal(ColorSet.Default.Light, set.Light);
    }

    [Fact]
    public void Unknown_keys_are_ignored() =>
        Assert.Equal("#112233", ColorSet.Parse("""{ "future": 1, "light": { "statusBusy": "#112233", "glow": "#000000" } }""").Light.StatusBusy);

    [Theory]
    [InlineData("""{ "dark": { "statusBusy": "blue" } }""", "dark.statusBusy")]
    [InlineData("""{ "light": { "statusFree": "#12345" } }""", "light.statusFree")]
    [InlineData("""{ "light": { "statusFree": 5 } }""", "light.statusFree")]
    public void A_bad_color_names_its_key(string json, string key) =>
        Assert.Contains(key, Assert.Throws<FormatException>(() => ColorSet.Parse(json)).Message);

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "dark": [] }""")]
    public void A_broken_file_is_a_format_error(string json) =>
        Assert.Throws<FormatException>(() => ColorSet.Parse(json));
}
