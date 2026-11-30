using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ExchangeMail.ViewModels.Theming;

/// <summary>A readability note under the color picker: green when the color is readable, a warning when not.</summary>
public sealed record ColorNote(bool Ok, string Text);

/// <summary>One color of the set in Settings: its light and dark value (a null accent is the Windows accent).</summary>
public sealed partial class ColorRowViewModel(string key, string label) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    public bool IsAccent => Key == "accent";

    [ObservableProperty] private string? _light;
    [ObservableProperty] private string? _dark;

    public string? Value(bool dark) => dark ? Dark : Light;
}

/// <summary>
/// Settings → Appearance → Color set: the sets to choose from, the colors of the chosen one, import, export and
/// delete. Changes go to the <see cref="ColorSetLibrary"/>, which applies them to the app at once; the chosen set's
/// name is kept in the preferences.
/// </summary>
public sealed partial class ColorSetEditorViewModel : ObservableObject
{
    private readonly ColorSetLibrary _library;
    private readonly UserPreferences _preferences;

    public ColorSetEditorViewModel(ColorSetLibrary library, UserPreferences preferences)
    {
        _library = library;
        _preferences = preferences;
        Sets = new ObservableCollection<ColorSet>(library.Sets);
        Rows = ColorSet.Keys.Select(k => new ColorRowViewModel(k, Label(k))).ToList();
        _selected = library.Current;
        FillRows();
        library.CurrentChanged += (_, _) => OnCurrentChanged();
    }

    public ObservableCollection<ColorSet> Sets { get; }

    public IReadOnlyList<ColorRowViewModel> Rows { get; }

    private ColorSet _selected;

    /// <summary>The set in use; choosing one applies it.</summary>
    public ColorSet Selected
    {
        get => _selected;
        set
        {
            if (value is null || value == _selected) return;
            _library.Select(value.Name);
        }
    }

    /// <summary>Only the user's own sets can be deleted; the built-in ones are never changed.</summary>
    public bool CanDelete => !_selected.IsBuiltIn;

    /// <summary>The last import or export failure, shown above the colors; null when the last one worked.</summary>
    [ObservableProperty] private string? _error;

    /// <summary>
    /// Changes one color of the chosen set (null: the Windows accent). A built-in set is copied first, and the copy
    /// becomes the chosen set.
    /// </summary>
    public void SetColor(string key, bool dark, string? value)
    {
        var set = _selected;
        var values = set.Values(dark).With(key, value?.ToUpperInvariant());
        var changed = dark ? set with { Dark = values } : set with { Light = values };
        if (changed == set) return;
        try
        {
            _library.Update(changed);
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = Loc.Format(Strings.Settings_ColorSetExportFailed, ex.Message);
        }
    }

    public void Import(string path)
    {
        try
        {
            _library.Import(path);
            Error = null;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            Error = Loc.Format(Strings.Settings_ColorSetImportFailed, ex.Message);
        }
    }

    public void Export(string path)
    {
        try
        {
            _library.Export(_selected, path);
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = Loc.Format(Strings.Settings_ColorSetExportFailed, ex.Message);
        }
    }

    public void Delete()
    {
        if (!CanDelete) return;
        try
        {
            _library.Delete(_selected);
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = Loc.Format(Strings.Settings_ColorSetDeleteFailed, ex.Message);
        }
    }

    /// <summary>The readability note for a color, or null for colors without a check (and for the Windows accent).</summary>
    public static ColorNote? Note(string key, bool dark, string? value)
    {
        if (value is null || ColorMath.Readability(key, dark, value) is not { } r) return null;
        // In the language of the interface ("6,3" in Turkish).
        var culture = Strings.Culture ?? CultureInfo.CurrentUICulture;
        string Ratio(double x) => x.ToString("0.0", culture);
        var minimum = key is "importance" or "nowLine" ? 3 : 4.5;
        return r.Ok
            ? new ColorNote(true, string.Format(culture, Strings.Settings_ColorReadable, Ratio(r.Ratio)))
            : new ColorNote(false, string.Format(culture, Strings.Settings_ColorHardToRead, Ratio(r.Ratio), Ratio(minimum)));
    }

    private void OnCurrentChanged()
    {
        _selected = _library.Current;
        var sets = _library.Sets;
        if (!sets.SequenceEqual(Sets))
        {
            // Replace what differs, so the combo box keeps its items (and its selection) where nothing changed.
            for (var i = Sets.Count - 1; i >= 0; i--)
                if (!sets.Contains(Sets[i])) Sets.RemoveAt(i);
            for (var i = 0; i < sets.Count; i++)
            {
                if (i < Sets.Count && Sets[i] == sets[i]) continue;
                Sets.Insert(i, sets[i]);
            }
            while (Sets.Count > sets.Count) Sets.RemoveAt(Sets.Count - 1);
        }
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(CanDelete));
        FillRows();
        var name = _selected.Name == ColorSet.Default.Name ? "" : _selected.Name;
        if (_preferences.ColorSet != name) _preferences.ColorSet = name;
    }

    private void FillRows()
    {
        foreach (var row in Rows)
        {
            row.Light = _selected.Light.Get(row.Key);
            row.Dark = _selected.Dark.Get(row.Key);
        }
    }

    private static string Label(string key) => key switch
    {
        "accent" => Strings.Settings_ColorAccent,
        "statusBusy" => Strings.Settings_ColorStatusBusy,
        "statusTentative" => Strings.Settings_ColorStatusTentative,
        "statusAway" => Strings.Settings_ColorStatusAway,
        "statusFree" => Strings.Settings_ColorStatusFree,
        "statusCancelled" => Strings.Settings_ColorStatusCancelled,
        "importance" => Strings.Settings_ColorImportance,
        "nowLine" => Strings.Settings_ColorNowLine,
        _ => Strings.Settings_ColorMessageBackground,
    };
}
