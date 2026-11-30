using ExchangeMail.ViewModels.Theming;

namespace ExchangeMail.Core.Tests;

/// <summary>The user's color sets on disk: loading, choosing, importing, copying built-ins, deleting.</summary>
public sealed class ColorSetLibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "postaci-colorsets-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _errors = [];

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private ColorSetLibrary Library() => new(_dir, (context, _) => _errors.Add(context));

    private string Write(string fileName, string text)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, fileName);
        File.WriteAllText(path, text);
        return path;
    }

    private string Outside(string fileName, string text)
    {
        var dir = _dir + "-in";
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Built_ins_come_first_then_user_sets_by_name()
    {
        Write("b.json", """{ "name": "Zeytin" }""");
        Write("a.json", """{ "name": "Ahududu" }""");
        Assert.Equal(["Windows", "Postacı mavisi", "Ahududu", "Zeytin"], Library().Sets.Select(s => s.Name));
    }

    [Fact]
    public void Loads_user_sets_and_skips_broken_ones()
    {
        Write("good.json", """{ "name": "İyi" }""");
        Write("broken.json", "{ nope");
        Write("big.json", "{ \"name\": \"Big\", \"pad\": \"" + new string('x', 70 * 1024) + "\" }");
        var library = Library();
        Assert.Contains(library.Sets, s => s.Name == "İyi");
        Assert.DoesNotContain(library.Sets, s => s.Name == "Big");
        Assert.Equal(2, _errors.Count);
    }

    [Fact]
    public void A_missing_folder_is_only_the_built_ins() => Assert.Equal(2, Library().Sets.Count);

    [Fact]
    public void Select_unknown_falls_back_to_default()
    {
        var library = Library();
        library.Select("Postacı mavisi");
        Assert.Equal("Postacı mavisi", library.Current.Name);
        library.Select("Gone");
        Assert.Same(ColorSet.Default, library.Current);
        library.Select(null);
        Assert.Same(ColorSet.Default, library.Current);
    }

    [Fact]
    public void Select_raises_changed_only_on_a_change()
    {
        var library = Library();
        var raised = 0;
        library.CurrentChanged += (_, _) => raised++;
        library.Select("Windows");
        library.Select("Postacı mavisi");
        library.Select("Postacı mavisi");
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Import_names_clash_with_numbers()
    {
        var library = Library();
        var first = library.Import(Outside("w.json", """{ "name": "Windows", "light": { "statusBusy": "#112233" } }"""));
        var second = library.Import(Outside("w2.json", """{ "name": "Windows" }"""));
        Assert.Equal("Windows (2)", first.Name);
        Assert.Equal("Windows (3)", second.Name);
        Assert.Equal("#112233", first.Light.StatusBusy);
        Assert.Equal(second, library.Current);
        Assert.Equal(2, Library().Sets.Count - 2);
    }

    [Fact]
    public void Import_rejects_large_files_and_bad_sets()
    {
        var library = Library();
        Assert.Throws<IOException>(() => library.Import(Outside("big.json", new string(' ', 65 * 1024) + "{}")));
        Assert.Contains("dark.statusBusy", Assert.Throws<FormatException>(() => library.Import(Outside("bad.json", """{ "dark": { "statusBusy": "red" } }"""))).Message);
        Assert.Equal(2, library.Sets.Count);
    }

    [Fact]
    public void CleanName_trims_and_limits()
    {
        Assert.Equal("Gece", ColorSetLibrary.CleanName("  Ge\u0007ce \n"));
        Assert.Equal(60, ColorSetLibrary.CleanName(new string('a', 100)).Length);
        Assert.Equal("Renk seti", ColorSetLibrary.CleanName(" \t "));
    }

    [Fact]
    public void Editing_a_built_in_makes_a_copy()
    {
        var library = Library();
        var blue = ColorSet.BuiltIns[1];
        var copy = library.Update(blue with { Light = blue.Light.With("statusBusy", "#123456") });
        Assert.Equal("Postacı mavisi (özel)", copy.Name);
        Assert.Equal(copy, library.Current);
        Assert.Equal("#1A7ACF", ColorSet.BuiltIns[1].Light.StatusBusy);
        Assert.Contains(Library().Sets, s => s.Name == "Postacı mavisi (özel)" && s.Light.StatusBusy == "#123456");
    }

    [Fact]
    public void Second_copy_is_numbered()
    {
        var library = Library();
        library.Update(ColorSet.Default with { Light = ColorSet.Default.Light.With("nowLine", "#111111") });
        var second = library.Update(ColorSet.Default with { Light = ColorSet.Default.Light.With("nowLine", "#222222") });
        Assert.Equal("Windows (özel 2)", second.Name);
    }

    [Fact]
    public void Editing_a_user_set_saves_it_and_raises_changed()
    {
        var library = Library();
        var mine = library.Import(Outside("m.json", """{ "name": "Benim" }"""));
        var raised = 0;
        library.CurrentChanged += (_, _) => raised++;
        var changed = library.Update(mine with { Dark = mine.Dark.With("accent", "#ABCDEF") });
        Assert.Equal("Benim", changed.Name);
        Assert.Equal(1, raised);
        Assert.Equal("#ABCDEF", Library().Sets.Single(s => s.Name == "Benim").Dark.Accent);
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Delete_current_returns_to_default()
    {
        var library = Library();
        var mine = library.Import(Outside("m.json", """{ "name": "Benim" }"""));
        library.Delete(mine);
        Assert.Same(ColorSet.Default, library.Current);
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Throws<InvalidOperationException>(() => library.Delete(ColorSet.Default));
    }

    [Fact]
    public void Export_then_import_round_trips()
    {
        var library = Library();
        var path = Path.Combine(Path.GetTempPath(), $"postaci-export-{Guid.NewGuid():N}.json");
        try
        {
            library.Export(ColorSet.BuiltIns[1], path);
            var imported = library.Import(path);
            Assert.Equal(ColorSet.BuiltIns[1] with { Name = "Postacı mavisi (2)" }, imported);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void File_names_are_safe()
    {
        var library = Library();
        library.Import(Outside("x.json", """{ "name": "a/b:c*" }"""));
        library.Import(Outside("y.json", """{ "name": "a_b_c_" }"""));
        Assert.Equal(2, Directory.GetFiles(_dir).Length);
        Assert.All(Directory.GetFiles(_dir), f => Assert.Equal(_dir, Path.GetDirectoryName(f)));
    }
}
