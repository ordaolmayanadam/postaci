using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ExchangeMail.ViewModels.Theming;

/// <summary>
/// The colors a set gives one theme (light or dark), each "#RRGGBB". <see cref="Accent"/> is optional: null keeps the
/// Windows accent.
/// </summary>
public sealed record ColorSetValues(
    string? Accent,
    string StatusBusy,
    string StatusTentative,
    string StatusAway,
    string StatusFree,
    string StatusCancelled,
    string Importance,
    string NowLine,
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

    /// <summary>The color of a JSON key (one of <see cref="ColorSet.Keys"/>).</summary>
    public string? Get(string key) => key switch
    {
        "accent" => Accent,
        "statusBusy" => StatusBusy,
        "statusTentative" => StatusTentative,
        "statusAway" => StatusAway,
        "statusFree" => StatusFree,
        "statusCancelled" => StatusCancelled,
        "importance" => Importance,
        "nowLine" => NowLine,
        "messageBackground" => MessageBackground,
        _ => throw new ArgumentException($"Unknown color key: {key}", nameof(key)),
    };

    /// <summary>A copy with one color changed; only <c>accent</c> takes null.</summary>
    public ColorSetValues With(string key, string? value)
    {
        string Required() => value ?? throw new ArgumentNullException(nameof(value), $"{key} needs a color.");
        return key switch
        {
            "accent" => this with { Accent = value },
            "statusBusy" => this with { StatusBusy = Required() },
            "statusTentative" => this with { StatusTentative = Required() },
            "statusAway" => this with { StatusAway = Required() },
            "statusFree" => this with { StatusFree = Required() },
            "statusCancelled" => this with { StatusCancelled = Required() },
            "importance" => this with { Importance = Required() },
            "nowLine" => this with { NowLine = Required() },
            "messageBackground" => this with { MessageBackground = Required() },
            _ => throw new ArgumentException($"Unknown color key: {key}", nameof(key)),
        };
    }
}

/// <summary>
/// A named color set: the accent and the colors of Postacı's own meanings (free/busy, importance, the now line, the
/// dark message page) in light and dark theme. Stored as JSON; the built-in sets ship as <c>Theming/*.json</c>.
/// Windows' own control colors other than the accent are not part of it, and high contrast themes ignore it.
/// </summary>
public sealed partial record ColorSet(string Name, ColorSetValues Light, ColorSetValues Dark)
{
    /// <summary>The JSON keys of a theme, in the order Settings lists them.</summary>
    public static IReadOnlyList<string> Keys { get; } =
        ["accent", "statusBusy", "statusTentative", "statusAway", "statusFree", "statusCancelled", "importance", "nowLine", "messageBackground"];

    private static readonly Lazy<IReadOnlyList<ColorSet>> BuiltInSets = new(LoadBuiltIns);

    /// <summary>The sets that ship with Postacı: "Windows", then "Postacı mavisi". They never change.</summary>
    public static IReadOnlyList<ColorSet> BuiltIns => BuiltInSets.Value;

    /// <summary>The "Windows" set: today's colors and the Windows accent.</summary>
    public static ColorSet Default => BuiltIns[0];

    /// <summary>Whether this set has the name of a built-in one (those are copied, not changed).</summary>
    public bool IsBuiltIn => BuiltIns.Any(b => b.Name == Name);

    public ColorSetValues Values(bool dark) => dark ? Dark : Light;

    /// <summary>
    /// Reads a set. Keys it leaves out come from <see cref="Default"/> (the accent stays unset) and keys it doesn't know
    /// are ignored, so sets from other versions still open. Throws <see cref="FormatException"/> for broken JSON or a
    /// bad color, naming the key (e.g. "dark.statusBusy").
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
            throw new FormatException(Loc.Format(Strings.ColorSet_BrokenJson, e.Message), e);
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException(Strings.ColorSet_NotAnObject);
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : fallback?.Name;
            if (name is null) throw new FormatException("Missing key: name");
            return new ColorSet(name, ReadValues(root, "light", fallback?.Light), ReadValues(root, "dark", fallback?.Dark));
        }
    }

    private static ColorSetValues ReadValues(JsonElement root, string theme, ColorSetValues? fallback)
    {
        JsonElement? values = null;
        if (root.TryGetProperty(theme, out var element))
        {
            if (element.ValueKind != JsonValueKind.Object) throw new FormatException(Loc.Format(Strings.ColorSet_ThemeNotAnObject, theme));
            values = element;
        }

        string? Read(string key, bool optional)
        {
            if (values is { } v && v.TryGetProperty(key, out var value))
            {
                if (optional && value.ValueKind == JsonValueKind.Null) return null;
                var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (text is null || !HexColor().IsMatch(text)) throw new FormatException(Loc.Format(Strings.ColorSet_BadColor, $"{theme}.{key}"));
                return text.ToUpperInvariant();
            }
            if (optional) return null;
            return fallback?.Get(key) ?? throw new FormatException($"Missing key: {theme}.{key}");
        }

        string Color(string key) => Read(key, optional: false)!;

        return new ColorSetValues(
            Read("accent", optional: true),
            Color("statusBusy"),
            Color("statusTentative"),
            Color("statusAway"),
            Color("statusFree"),
            Color("statusCancelled"),
            Color("importance"),
            Color("nowLine"),
            Color("messageBackground"));
    }

    /// <summary>The set as JSON, with every key (an unset accent as null), for export and the user's set files.</summary>
    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("name", Name);
            foreach (var (theme, values) in new[] { ("light", Light), ("dark", Dark) })
            {
                writer.WriteStartObject(theme);
                foreach (var key in Keys)
                {
                    if (values.Get(key) is { } color) writer.WriteString(key, color);
                    else writer.WriteNull(key);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static IReadOnlyList<ColorSet> LoadBuiltIns()
    {
        var windows = Parse(ReadResource("Windows"), fallback: null);
        return [windows, Parse(ReadResource("PostaciMavisi"), windows)];
    }

    private static string ReadResource(string name)
    {
        using var stream = typeof(ColorSet).Assembly.GetManifestResourceStream($"ExchangeMail.ViewModels.Theming.{name}.json")
            ?? throw new InvalidOperationException($"The built-in color set {name} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
