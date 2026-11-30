using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExchangeMail.ViewModels.Theming;

/// <summary>The colors a set gives one theme (light or dark), each "#RRGGBB".</summary>
public sealed record ColorSetValues(
    string StatusBusy,
    string StatusTentative,
    string StatusAway,
    string StatusFree,
    string StatusCancelled,
    string MessageBackground)
{
    public string Status(StatusKind kind) => kind switch
    {
        StatusKind.Busy => StatusBusy,
        StatusKind.Tentative => StatusTentative,
        StatusKind.Away => StatusAway,
        StatusKind.Cancelled => StatusCancelled,
        _ => StatusFree,
    };
}

/// <summary>
/// A named color set: the colors Postacı's own meanings (free/busy, the dark message page) take in light and dark
/// theme. Stored as JSON; the built-in "Windows" set ships as <c>Theming/Windows.json</c>. Windows' own control colors
/// and the accent are not part of it, and high contrast themes ignore it.
/// </summary>
public sealed partial record ColorSet(string Name, ColorSetValues Light, ColorSetValues Dark)
{
    private static readonly Lazy<ColorSet> BuiltIn = new(LoadDefault);

    /// <summary>The built-in set.</summary>
    public static ColorSet Default => BuiltIn.Value;

    /// <summary>
    /// Reads a set. Keys it leaves out come from <see cref="Default"/> and keys it doesn't know are ignored, so sets
    /// from other versions still open. Throws <see cref="FormatException"/> for broken JSON or a bad color, naming
    /// the key (e.g. "dark.statusBusy").
    /// </summary>
    public static ColorSet Parse(string json) => Parse(json, Default);

    private static ColorSet Parse(string json, ColorSet? fallback)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException(e.Message, e);
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("A color set is a JSON object.");
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : fallback?.Name;
            if (name is null) throw new FormatException("Missing key: name");
            return new ColorSet(name, Values(root, "light", fallback?.Light), Values(root, "dark", fallback?.Dark));
        }
    }

    private static ColorSetValues Values(JsonElement root, string theme, ColorSetValues? fallback)
    {
        JsonElement? values = null;
        if (root.TryGetProperty(theme, out var element))
        {
            if (element.ValueKind != JsonValueKind.Object) throw new FormatException($"{theme} must be an object.");
            values = element;
        }

        string Color(string key, string? fallbackValue)
        {
            if (values is { } v && v.TryGetProperty(key, out var value))
            {
                var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (text is null || !HexColor().IsMatch(text)) throw new FormatException($"{theme}.{key} is not a #RRGGBB color.");
                return text.ToUpperInvariant();
            }
            return fallbackValue ?? throw new FormatException($"Missing key: {theme}.{key}");
        }

        return new ColorSetValues(
            Color("statusBusy", fallback?.StatusBusy),
            Color("statusTentative", fallback?.StatusTentative),
            Color("statusAway", fallback?.StatusAway),
            Color("statusFree", fallback?.StatusFree),
            Color("statusCancelled", fallback?.StatusCancelled),
            Color("messageBackground", fallback?.MessageBackground));
    }

    private static ColorSet LoadDefault()
    {
        using var stream = typeof(ColorSet).Assembly.GetManifestResourceStream("ExchangeMail.ViewModels.Theming.Windows.json")
            ?? throw new InvalidOperationException("The built-in color set is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), fallback: null);
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
