namespace ExchangeMail.ViewModels.Theming;

/// <summary>
/// The color sets Postacı knows: the built-in ones and the user's own, each a JSON file in one folder (the app's data
/// folder, ColorSets). Holds the current set; views redraw on <see cref="CurrentChanged"/>. A file that can't be read
/// is skipped and logged, so a broken or hostile file never keeps the app from starting.
/// </summary>
public sealed class ColorSetLibrary
{
    /// <summary>Largest set file read or imported; a set is well under 2 KB.</summary>
    public const int MaxFileBytes = 64 * 1024;

    public const int MaxNameLength = 60;

    private readonly string _directory;
    private readonly Action<string, Exception> _log;
    private readonly List<(ColorSet Set, string Path)> _user = [];

    /// <summary>The library the app uses; until the app sets one up, only the built-in sets.</summary>
    public static ColorSetLibrary Shared { get; set; } = new(directory: null);

    public ColorSetLibrary(string? directory, Action<string, Exception>? log = null)
    {
        _directory = directory ?? "";
        _log = log ?? Diagnostics.Log;
        if (directory is not null && Directory.Exists(directory)) Load();
        Current = ColorSet.Default;
    }

    /// <summary>The built-in sets, then the user's by name.</summary>
    public IReadOnlyList<ColorSet> Sets =>
        [.. ColorSet.BuiltIns, .. _user.Select(u => u.Set).OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];

    public ColorSet Current { get; private set; }

    public event EventHandler? CurrentChanged;

    /// <summary>Makes the named set current; an unknown name (a deleted file, an empty preference) is "Windows".</summary>
    public void Select(string? name) => SetCurrent(Find(name) ?? ColorSet.Default);

    /// <summary>Reads a set file, stores it as a new set under a free name and makes it current.</summary>
    /// <exception cref="FormatException">Not a color set; the message names the bad key.</exception>
    /// <exception cref="IOException">Unreadable or larger than <see cref="MaxFileBytes"/>.</exception>
    public ColorSet Import(string path)
    {
        var set = Read(path);
        set = set with { Name = UniqueName(set.Name) };
        Add(set);
        SetCurrent(set);
        return set;
    }

    public void Export(ColorSet set, string path) => File.WriteAllText(path, set.ToJson());

    /// <summary>
    /// Stores a changed set. A built-in set is never changed: the first change makes a copy ("Windows (özel)"), which
    /// becomes current and is returned. A set that is current raises <see cref="CurrentChanged"/>.
    /// </summary>
    public ColorSet Update(ColorSet set)
    {
        if (set.IsBuiltIn)
        {
            var copy = set with { Name = CopyName(set.Name) };
            Add(copy);
            SetCurrent(copy);
            return copy;
        }
        var index = _user.FindIndex(u => Same(u.Set.Name, set.Name));
        if (index < 0) throw new InvalidOperationException($"Unknown color set: {set.Name}");
        File.WriteAllText(_user[index].Path, set.ToJson());
        _user[index] = (set, _user[index].Path);
        if (Same(Current.Name, set.Name))
        {
            Current = set;
            CurrentChanged?.Invoke(this, EventArgs.Empty);
        }
        return set;
    }

    /// <summary>Removes one of the user's sets; when it was current, "Windows" is.</summary>
    public void Delete(ColorSet set)
    {
        var index = _user.FindIndex(u => Same(u.Set.Name, set.Name));
        if (index < 0) throw new InvalidOperationException($"Only the user's own color sets can be deleted: {set.Name}");
        File.Delete(_user[index].Path);
        _user.RemoveAt(index);
        if (Same(Current.Name, set.Name)) SetCurrent(ColorSet.Default);
    }

    /// <summary>The name, or the name with " (2)", " (3)"… when a set already has it.</summary>
    public string UniqueName(string wanted)
    {
        if (Find(wanted) is null) return wanted;
        for (var n = 2; ; n++)
        {
            var name = $"{wanted} ({n})";
            if (Find(name) is null) return name;
        }
    }

    /// <summary>A name as shown: without control characters, trimmed, at most <see cref="MaxNameLength"/> long.</summary>
    public static string CleanName(string name)
    {
        var clean = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length > 0 ? clean : Strings.Settings_ColorSetUnnamed;
    }

    private string CopyName(string original)
    {
        var name = Loc.Format(Strings.Settings_ColorSetCopy, original);
        for (var n = 2; Find(name) is not null; n++) name = Loc.Format(Strings.Settings_ColorSetCopyNumbered, original, n);
        return name;
    }

    private ColorSet? Find(string? name) =>
        string.IsNullOrEmpty(name) ? null : Sets.FirstOrDefault(s => Same(s.Name, name));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    private void SetCurrent(ColorSet set)
    {
        if (ReferenceEquals(set, Current) || set == Current) return;
        Current = set;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        foreach (var path in Directory.EnumerateFiles(_directory, "*.json").Order(StringComparer.Ordinal))
        {
            try
            {
                var set = Read(path);
                _user.Add((set with { Name = UniqueName(set.Name) }, path));
            }
            catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
            {
                _log($"Color set {Path.GetFileName(path)} skipped", ex);
            }
        }
    }

    private static ColorSet Read(string path)
    {
        if (new FileInfo(path).Length > MaxFileBytes) throw new IOException(Strings.ColorSet_TooLarge);
        var set = ColorSet.Parse(File.ReadAllText(path));
        return set with { Name = CleanName(set.Name) };
    }

    private void Add(ColorSet set)
    {
        if (_directory.Length == 0) throw new InvalidOperationException("This color set library has no folder.");
        Directory.CreateDirectory(_directory);
        var path = FreePath(set.Name);
        File.WriteAllText(path, set.ToJson());
        _user.Add((set, path));
    }

    private string FreePath(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var stem = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        // Device names (CON, NUL, COM1…) can't be file names on Windows.
        if (stem.Length == 0 || IsDeviceName(stem)) stem = "_" + stem;
        var path = Path.Combine(_directory, stem + ".json");
        for (var n = 2; File.Exists(path); n++) path = Path.Combine(_directory, $"{stem} ({n}).json");
        return path;
    }

    private static bool IsDeviceName(string stem)
    {
        var upper = stem.Split('.')[0].ToUpperInvariant();
        return upper is "CON" or "PRN" or "AUX" or "NUL"
            || (upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(upper[3]));
    }
}
