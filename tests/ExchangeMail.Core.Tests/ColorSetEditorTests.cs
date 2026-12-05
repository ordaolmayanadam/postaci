using ExchangeMail.ViewModels;
using ExchangeMail.ViewModels.Theming;

namespace ExchangeMail.Core.Tests;

/// <summary>The color set section of Settings: choosing, editing, importing, deleting, readability notes.</summary>
public sealed class ColorSetEditorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "postaci-editor-" + Guid.NewGuid().ToString("N"));
    private readonly ColorSetLibrary _library;
    private readonly UserPreferences _preferences = new();
    private readonly ColorSetEditorViewModel _vm;

    public ColorSetEditorTests()
    {
        _library = new ColorSetLibrary(_dir);
        _vm = new ColorSetEditorViewModel(_library, _preferences);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string Outside(string text)
    {
        var path = Path.Combine(Path.GetTempPath(), $"postaci-editor-in-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Starts_with_the_current_set_and_the_rows_in_key_order()
    {
        Assert.Same(ColorSet.Default, _vm.Selected);
        Assert.Equal(ColorSet.Keys, _vm.Rows.Select(r => r.Key));
        Assert.Equal("Vurgu", _vm.Rows[0].Label);
        Assert.Null(_vm.Rows[0].Light);
        Assert.Equal("#3A3A42", _vm.Rows[^1].Dark);
        Assert.Equal(["Windows", "Postacı mavisi"], _vm.Sets.Select(s => s.Name));
    }

    [Fact]
    public void Choosing_a_set_selects_it_and_stores_the_preference()
    {
        _vm.Selected = _vm.Sets[1];
        Assert.Equal("Postacı mavisi", _library.Current.Name);
        Assert.Equal("Postacı mavisi", _preferences.ColorSet);
        Assert.Equal("#0D60B2", _vm.Rows[0].Light);
        _vm.Selected = _vm.Sets[0];
        Assert.Equal("", _preferences.ColorSet);
    }

    [Fact]
    public void Changing_a_built_in_selects_its_copy()
    {
        _vm.SetColor("statusBusy", dark: true, "#123456");
        Assert.Equal("Windows (özel)", _vm.Selected.Name);
        Assert.Equal("Windows (özel)", _preferences.ColorSet);
        Assert.Contains(_vm.Sets, s => s.Name == "Windows (özel)");
        Assert.Equal("#123456", _vm.Rows.Single(r => r.Key == "statusBusy").Dark);
        Assert.True(_vm.CanDelete);
    }

    [Fact]
    public void Editing_the_copy_again_keeps_one_copy()
    {
        _vm.SetColor("statusBusy", dark: true, "#123456");
        _vm.SetColor("statusBusy", dark: false, "#654321");
        _vm.SetColor("accent", dark: false, "#0d60b2");
        _vm.SetColor("accent", dark: false, null);
        Assert.Equal(3, _vm.Sets.Count);
        Assert.Equal("#654321", _library.Current.Light.StatusBusy);
        Assert.Null(_library.Current.Light.Accent);
    }

    [Fact]
    public void The_same_color_changes_nothing()
    {
        _vm.SetColor("statusBusy", dark: true, "#0f6cbd");
        Assert.Same(ColorSet.Default, _vm.Selected);
        Assert.Equal(2, _vm.Sets.Count);
    }

    [Fact]
    public void Import_error_names_the_key()
    {
        var path = Outside("""{ "dark": { "statusBusy": "red" } }""");
        try
        {
            _vm.Import(path);
            Assert.Contains("dark.statusBusy", _vm.Error);
            Assert.StartsWith("Renk seti okunamadı", _vm.Error);
            Assert.Same(ColorSet.Default, _vm.Selected);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Import_selects_the_new_set_and_clears_the_error()
    {
        var bad = Outside("nope");
        var good = Outside("""{ "name": "Gece", "dark": { "accent": "#6CB8F6" } }""");
        try
        {
            _vm.Import(bad);
            Assert.NotNull(_vm.Error);
            _vm.Import(good);
            Assert.Null(_vm.Error);
            Assert.Equal("Gece", _vm.Selected.Name);
            Assert.Equal("#6CB8F6", _vm.Rows[0].Dark);
        }
        finally
        {
            File.Delete(bad);
            File.Delete(good);
        }
    }

    [Fact]
    public void Delete_hidden_for_built_ins_and_returns_to_windows()
    {
        Assert.False(_vm.CanDelete);
        _vm.SetColor("nowLine", dark: false, "#111111");
        _vm.Delete();
        Assert.Same(ColorSet.Default, _vm.Selected);
        Assert.Equal(2, _vm.Sets.Count);
        Assert.Equal("", _preferences.ColorSet);
        Assert.False(_vm.CanDelete);
    }

    [Fact]
    public void Export_writes_the_selected_set()
    {
        var path = Path.Combine(Path.GetTempPath(), $"postaci-editor-out-{Guid.NewGuid():N}.json");
        try
        {
            _vm.Selected = _vm.Sets[1];
            _vm.Export(path);
            Assert.Equal(ColorSet.BuiltIns[1], ColorSet.Parse(File.ReadAllText(path)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_failed_save_is_an_error_not_a_crash()
    {
        _vm.SetColor("nowLine", dark: false, "#111111");
        Directory.Delete(_dir, recursive: true);
        File.WriteAllText(_dir, "a file where the folder was");
        try
        {
            _vm.SetColor("nowLine", dark: false, "#222222");
            Assert.StartsWith("Renk seti kaydedilemedi", _vm.Error);
        }
        finally
        {
            File.Delete(_dir);
        }
    }

    [Fact]
    public void Notes_for_checked_keys_only()
    {
        Assert.Null(ColorSetEditorViewModel.Note("statusBusy", dark: false, "#FFFF00"));
        Assert.Equal("Okunur (6,3 : 1)", ColorSetEditorViewModel.Note("accent", dark: false, "#0D60B2")!.Text);
        var warning = ColorSetEditorViewModel.Note("accent", dark: false, "#FFD800")!;
        Assert.False(warning.Ok);
        Assert.Contains("4,5 : 1", warning.Text);
        Assert.Null(ColorSetEditorViewModel.Note("accent", dark: false, null));
    }
}
