using System.Net;
using ExchangeMail.Core.Ews;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// The sign-in page: the method is picked from two segments (0 user name and password, 1 the Windows session), an
/// empty user name shows what it stands for, connecting goes in steps that can be cancelled, and an error is shown
/// by the field it is about. Connecting goes to the demo mailbox (DemoLoginHandler), with no network.
/// </summary>
public class LoginAuthChoiceTests
{
    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(30);

    private static LoginViewModel NewLogin(TimeSpan? stepTime = null, ICredentialStore? credentials = null, Action<SettingsStore>? setUp = null)
    {
        var settings = new SettingsStore(Path.Combine(Path.GetTempPath(), "postaci-tests-" + Guid.NewGuid().ToString("N")));
        setUp?.Invoke(settings);
        var mailbox = new DemoEwsHandler(new DemoMailbox("tr"));
        return new LoginViewModel(settings, credentials ?? new MemoryCredentialStore(), new UserPreferences(),
            c => new DemoLoginHandler(mailbox, c, stepTime ?? Quick));
    }

    private static readonly string DemoAddress = new DemoMailbox("tr").Me.Address;

    [Fact]
    public void The_index_follows_the_method()
    {
        var login = NewLogin();

        login.UseWindowsAuth = false;
        Assert.Equal(0, login.AuthMethodIndex);
        login.UseWindowsAuth = true;
        Assert.Equal(1, login.AuthMethodIndex);
    }

    [Fact]
    public void Picking_a_segment_sets_the_method_and_shows_the_password_fields()
    {
        var login = NewLogin();
        var changed = new List<string?>();
        login.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        login.AuthMethodIndex = 0;
        Assert.False(login.UseWindowsAuth);
        Assert.True(login.IsPasswordLogin);

        login.AuthMethodIndex = 1;
        Assert.True(login.UseWindowsAuth);
        Assert.Contains(nameof(LoginViewModel.AuthMethodIndex), changed);
    }

    [Fact]
    public void No_selection_leaves_the_method_alone()
    {
        var login = NewLogin();
        login.UseWindowsAuth = true;

        login.AuthMethodIndex = -1;

        Assert.True(login.UseWindowsAuth);
    }

    [Fact]
    public void An_empty_user_name_shows_the_address_it_stands_for()
    {
        var login = NewLogin();
        Assert.Equal("ŞİRKET\\kullanıcı", login.UserNamePlaceholder); // the interface is in Turkish in the tests

        var changed = new List<string?>();
        login.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        login.Email = " deniz@sirket.example ";

        Assert.Equal("deniz@sirket.example", login.UserNamePlaceholder);
        Assert.Contains(nameof(LoginViewModel.UserNamePlaceholder), changed);
    }

    [Fact]
    public void The_server_address_is_open_only_when_one_was_saved()
    {
        Assert.False(NewLogin().ShowServerField);

        var saved = NewLogin(setUp: s => s.Save(new AccountSettings { Email = "a@b.example", EwsUrl = "https://mail.b.example/EWS/Exchange.asmx" }));
        Assert.True(saved.ShowServerField);

        var login = NewLogin();
        login.ShowServerCommand.Execute(null);
        Assert.True(login.ShowServerField);
    }

    [Fact]
    public async Task Connecting_finds_the_server_then_signs_in()
    {
        var credentials = new MemoryCredentialStore();
        var login = NewLogin(credentials: credentials);
        var steps = new List<string>();
        login.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LoginViewModel.ServerStepText) && login.ShowServerStep) steps.Add(login.ServerStepText);
            if (e.PropertyName == nameof(LoginViewModel.ConnectingText) && login.ConnectingText is { } text) steps.Add(text);
        };
        MailSession? session = null;
        login.Connected += (_, s) => session = s;
        login.Email = DemoAddress;
        login.Password = "parola";
        login.RememberPassword = true;

        await login.ConnectCommand.ExecuteAsync(null);

        Assert.True(login.IsConnected);
        Assert.NotNull(session);
        Assert.Equal(["Autodiscover ile sunucu aranıyor…", "Sunucu bulundu", "mail.demo.example sunucusuna bağlanılıyor…"], steps);
        Assert.False(login.IsBusy);
        Assert.False(login.ShowServerStep);
        Assert.Equal(DemoEwsHandler.EwsUrl.ToString(), login.EwsUrl);
        Assert.Equal("parola", credentials.GetPassword(DemoAddress));
    }

    [Fact]
    public async Task Connecting_can_be_cancelled()
    {
        var login = NewLogin(stepTime: TimeSpan.FromSeconds(30));
        login.Email = DemoAddress;
        login.Password = "parola";

        var connecting = login.ConnectCommand.ExecuteAsync(null);
        await WaitUntil(() => login.IsFindingServer);
        Assert.True(login.ConnectCancelCommand.CanExecute(null));
        login.ConnectCancelCommand.Execute(null);
        await connecting;

        Assert.False(login.IsBusy);
        Assert.False(login.IsConnected);
        Assert.False(login.HasError);
        Assert.False(login.ShowServerStep);
    }

    [Fact]
    public async Task A_refused_password_is_told_under_the_password()
    {
        var login = NewLogin();
        login.Email = DemoAddress;
        login.Password = "yanlis";

        await login.ConnectCommand.ExecuteAsync(null);

        Assert.False(login.IsConnected);
        Assert.Equal(Strings.Autodiscover_AuthFailed, login.PasswordError);
        Assert.Null(login.ErrorMessage);
        Assert.True(login.HasPasswordError);

        login.Password = "parol"; // typing again clears it
        Assert.False(login.HasPasswordError);
    }

    [Fact]
    public async Task A_missing_password_is_told_under_the_password()
    {
        var login = NewLogin();
        login.Email = DemoAddress;

        await login.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Login_PasswordRequired, login.PasswordError);
        Assert.Null(login.ErrorMessage);
    }

    [Fact]
    public async Task A_server_not_found_opens_its_address_with_the_error()
    {
        var login = NewLogin();
        login.Email = "deniz@baska.example";
        login.Password = "parola";

        await login.ConnectCommand.ExecuteAsync(null);

        Assert.True(login.ShowServerField);
        Assert.StartsWith(Strings.Autodiscover_NotFound, login.ServerError);
        Assert.Null(login.ErrorMessage);

        // A wrong address is told there too; changing it clears the error.
        login.EwsUrl = "http://mail.baska.example/EWS/Exchange.asmx";
        await login.ConnectCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Login_EwsUrlInvalid, login.ServerError);
        login.EwsUrl = DemoEwsHandler.EwsUrl.ToString();
        Assert.False(login.HasServerError);

        await login.ConnectCommand.ExecuteAsync(null);
        Assert.True(login.IsConnected);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
