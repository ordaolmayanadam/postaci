using System.Text.RegularExpressions;
using ExchangeMail.ViewModels;
using ExchangeMail.ViewModels.Theming;

namespace ExchangeMail.Core.Tests;

/// <summary>Tests that change the app-wide color set; they run alone so other tests keep seeing "Windows".</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalColorSetCollection
{
    public const string Name = "Global color set";
}

/// <summary>The dark message page and its color adaptation follow the color set in use.</summary>
[Collection(GlobalColorSetCollection.Name)]
public sealed partial class CurrentColorSetTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "postaci-current-" + Guid.NewGuid().ToString("N"));
    private readonly ColorSetLibrary _previous = ColorSetLibrary.Shared;

    public void Dispose()
    {
        ColorSetLibrary.Shared = _previous;
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Page_follows_the_current_set()
    {
        var library = new ColorSetLibrary(_dir);
        ColorSetLibrary.Shared = library;
        var before = DarkMessageColors.Apply("<div style=\"background:#ffffff\">x</div>");

        library.Update(ColorSet.Default with { Dark = ColorSet.Default.Dark.With("messageBackground", "#102030") });

        Assert.Equal("#102030", MailFormat.DarkPageBackground);
        var after = DarkMessageColors.Apply("<div style=\"background:#ffffff\">x</div>");
        Assert.NotEqual(before, after);
        // White becomes the page itself: a dark blue now, not the default gray.
        var color = HexColor().Matches(after)[^1].Value; // the second of the pair: the screen's
        Assert.True(int.Parse(color[5..7], System.Globalization.NumberStyles.HexNumber) > int.Parse(color[1..3], System.Globalization.NumberStyles.HexNumber), after);
    }

    [GeneratedRegex("#[0-9a-fA-F]{6}")]
    private static partial Regex HexColor();
}
