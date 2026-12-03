using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// Settings: the searched words marked in a result, closed cards that show their value, the signature saved as it is
/// typed, the password row and the auto reply switch's description.
/// </summary>
public class SettingsPolishTests
{
    private static SettingsViewModel Settings(ICredentialStore? credentials = null, bool windowsSignIn = false) =>
        new(new MailSession(new FakeEwsServer().CreateClient(), new AccountSettings { Email = "deniz.kaya@sirket.com", UseWindowsAuth = windowsSignIn }),
            new SettingsStore(Path.Combine(Path.GetTempPath(), "postaci-tests-" + Guid.NewGuid().ToString("N"))),
            credentials ?? new Credentials(null));

    [Fact]
    public void The_searched_words_are_marked_in_a_result_even_without_turkish_letters()
    {
        Assert.Equal([(0, 6)], SettingsSearch.MatchRanges("yazdir", "Yazdır"));
        Assert.Equal([(11, 8)], SettingsSearch.MatchRanges("bildirim", "Yeni posta bildirimleri"));
        // Two words; overlapping ones are one mark.
        Assert.Equal([(0, 4), (12, 5), (24, 4)], SettingsSearch.MatchRanges("koyu ileti", "Koyu temada iletiler de koyu"));
        Assert.Equal([(0, 6)], SettingsSearch.MatchRanges("sess sessiz", "Sessiz saatler"));
        Assert.Empty(SettingsSearch.MatchRanges("xyz", "Tema"));
        Assert.Empty(SettingsSearch.MatchRanges("tema", null));
    }

    [Fact]
    public void Closed_cards_show_what_is_chosen()
    {
        var vm = Settings();
        Assert.Equal($"{SettingsViewModel.DefaultFontLabel} · {Strings.Settings_SizeNormal}", vm.InterfaceSummary);
        Assert.Equal($"{SettingsViewModel.DefaultFontLabel} · {SettingsViewModel.ZoomLabel(100)}", vm.ReadingSummary);

        vm.ComposeFontSizeIndex = 4;
        Assert.EndsWith("· 14 pt", vm.ComposeSummary);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.UiTextScaleIndex = 2;
        vm.ReadingZoomIndex = 4;
        Assert.Contains(nameof(SettingsViewModel.InterfaceSummary), changed);
        Assert.Contains(nameof(SettingsViewModel.ReadingSummary), changed);
        Assert.EndsWith(Strings.Settings_SizeLarge, vm.InterfaceSummary);
        Assert.EndsWith(SettingsViewModel.ZoomLabel(125), vm.ReadingSummary);
    }

    [Fact]
    public void Quiet_hours_show_off_or_their_range()
    {
        var vm = Settings();
        vm.QuietHoursEnabled = false;
        Assert.Equal(Strings.Common_Off, vm.QuietHoursSummary);

        vm.QuietHoursEnabled = true;
        vm.QuietStartTime = TimeSpan.FromHours(18);
        vm.QuietEndTime = TimeSpan.FromHours(9);
        vm.QuietWeekends = false;
        var range = $"{DateTime.Today.AddHours(18):t} – {DateTime.Today.AddHours(9):t}";
        Assert.Equal(range, vm.QuietHoursSummary);

        vm.QuietWeekends = true;
        Assert.Equal(string.Format(Strings.Settings_QuietSummaryWeekends, range), vm.QuietHoursSummary);
    }

    [Fact]
    public void The_signature_is_saved_only_when_it_changed()
    {
        var vm = Settings();
        Assert.True(vm.SaveSignature("<b>Deniz</b>"));
        Assert.Equal("<b>Deniz</b>", vm.Preferences.SignatureHtml);
        Assert.False(vm.SaveSignature("<b>Deniz</b>"));
        // Emptied: saved as no signature, and not shown as a message at the top of the page.
        Assert.True(vm.SaveSignature("<br>"));
        Assert.Equal("", vm.Preferences.SignatureHtml);
        Assert.Null(vm.InfoMessage);
    }

    [Fact]
    public void The_password_row_says_where_it_is_or_that_there_is_none()
    {
        var saved = Settings(new Credentials("parola"));
        Assert.True(saved.ShowPassword);
        Assert.Equal(Strings.Settings_PasswordSavedHint, saved.PasswordDescription);

        var changed = new List<string?>();
        saved.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        saved.ForgetPasswordCommand.Execute(null);
        Assert.Contains(nameof(SettingsViewModel.PasswordDescription), changed);
        Assert.Equal(Strings.Settings_PasswordNotSaved, saved.PasswordDescription);
        Assert.False(saved.ForgetPasswordCommand.CanExecute(null));

        Assert.False(Settings(windowsSignIn: true).ShowPassword);
    }

    [Theory]
    [InlineData("deniz.kaya@sirket.com", "deniz kaya")]
    [InlineData("mert_yilmaz+is@sirket.com", "mert yilmaz is")]
    [InlineData("ayse@sirket.com", "ayse")]
    [InlineData("", "")]
    public void The_accounts_initials_come_from_the_words_of_its_address(string address, string name)
    {
        Assert.Equal(name, AccountText.NameFromAddress(address));
        Assert.Equal("DK", AvatarColor.Initials(AccountText.NameFromAddress("deniz.kaya@sirket.com")));
    }

    [Fact]
    public void The_auto_reply_switch_does_not_repeat_on_or_off()
    {
        var now = DateTimeOffset.Now;
        var off = AutoReplyViewModel.Status(new AutoReplySettings(AutoReplyState.Disabled, null, null, "", "", ExternalAudience.None), now);
        var on = AutoReplyViewModel.Status(new AutoReplySettings(AutoReplyState.Enabled, null, null, "", "", ExternalAudience.None), now);
        Assert.NotEqual(Strings.Common_Off, off);
        Assert.NotEqual(Strings.Common_On, on);
        Assert.EndsWith(".", off);
        Assert.EndsWith(".", on);
    }

    private sealed class Credentials(string? password) : ICredentialStore
    {
        private string? _password = password;
        public string? GetPassword(string userName) => _password;
        public void SavePassword(string userName, string password) => _password = password;
        public void RemovePassword(string userName) => _password = null;
    }
}
