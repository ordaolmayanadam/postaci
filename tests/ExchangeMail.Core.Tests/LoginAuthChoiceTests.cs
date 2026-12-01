using ExchangeMail.Core.Ews;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>The sign-in method is picked from two radio buttons: 0 is the Windows session, 1 user name and password.</summary>
public class LoginAuthChoiceTests
{
    private static LoginViewModel NewLogin() =>
        new(new SettingsStore(Path.Combine(Path.GetTempPath(), "postaci-tests-" + Guid.NewGuid().ToString("N"))), new NullCredentials());

    [Fact]
    public void The_index_follows_the_method()
    {
        var login = NewLogin();

        login.UseWindowsAuth = true;
        Assert.Equal(0, login.AuthMethodIndex);
        login.UseWindowsAuth = false;
        Assert.Equal(1, login.AuthMethodIndex);
    }

    [Fact]
    public void Picking_a_button_sets_the_method_and_shows_the_password_fields()
    {
        var login = NewLogin();
        var changed = new List<string?>();
        login.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        login.AuthMethodIndex = 1;
        Assert.False(login.UseWindowsAuth);
        Assert.True(login.IsPasswordLogin);

        login.AuthMethodIndex = 0;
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

    private sealed class NullCredentials : ICredentialStore
    {
        public string? GetPassword(string userName) => null;
        public void SavePassword(string userName, string password) { }
        public void RemovePassword(string userName) { }
    }
}
