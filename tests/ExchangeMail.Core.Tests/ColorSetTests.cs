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
        Assert.Equal("#112233", ColorSet.Parse("""{ "future": 1, "light": { "statusBusy": "#112233", "accent": "#000000" } }""").Light.StatusBusy);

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
