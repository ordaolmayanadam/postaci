using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;

namespace ExchangeMail.ViewModels;

public sealed partial class LoginViewModel : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly ICredentialStore _credentials;
    private readonly UserPreferences? _preferences;
    private readonly Func<ICredentials, HttpMessageHandler> _createHandler;
    private string _password = "";

    /// <param name="preferences">The app's live preferences instance; loaded from <paramref name="settings"/> when null.</param>
    /// <param name="createHandler">
    /// Makes the HTTP handler that carries the credentials, for Autodiscover and for the mailbox (the demo and the tests
    /// answer without a network); <see cref="EwsClient.CreateHandler"/> when null.
    /// </param>
    public LoginViewModel(SettingsStore settings, ICredentialStore credentials, UserPreferences? preferences = null,
        Func<ICredentials, HttpMessageHandler>? createHandler = null)
    {
        _settings = settings;
        _credentials = credentials;
        _preferences = preferences;
        _createHandler = createHandler ?? EwsClient.CreateHandler;

        var saved = settings.Load();
        _email = saved.Email;
        _userName = saved.UserName;
        _ewsUrl = saved.EwsUrl;
        _showServerField = saved.EwsUrl.Length > 0;
        _useWindowsAuth = saved.UseWindowsAuth;
        _rememberPassword = saved.RememberPassword;
        if (!saved.UseWindowsAuth && saved.RememberPassword && saved.EffectiveUserName.Length > 0)
            Password = credentials.GetPassword(saved.EffectiveUserName) ?? "";

        CanAutoConnect = settings.Exists && saved.Email.Length > 0 && (saved.UseWindowsAuth || Password.Length > 0);
        if (settings.Exists && !saved.UseWindowsAuth && saved.RememberPassword && Password.Length == 0)
            _errorMessage = Strings.Login_SavedPasswordMissing;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    [NotifyPropertyChangedFor(nameof(UserNamePlaceholder))]
    private string _email;

    [ObservableProperty]
    private string _userName;

    [ObservableProperty]
    private string _ewsUrl;

    /// <summary>The server address field: shown once asked for, when an address was saved, or when Autodiscover failed.</summary>
    [ObservableProperty]
    private bool _showServerField;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPasswordLogin), nameof(AuthMethodIndex))]
    private bool _useWindowsAuth;

    /// <summary>The sign-in method's segment: 0 user name and password, 1 the Windows session; -1 (none) is ignored.</summary>
    public int AuthMethodIndex
    {
        get => UseWindowsAuth ? 1 : 0;
        set { if (value is 0 or 1) UseWindowsAuth = value == 1; }
    }

    [ObservableProperty]
    private bool _rememberPassword;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    /// <summary>An error that belongs to no one field (shown above Connect).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string? _errorMessage;

    /// <summary>The password was refused or is missing: shown under the password.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPasswordError))]
    private string? _passwordError;

    /// <summary>The server could not be found or its address is wrong: shown under the server address.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasServerError))]
    private string? _serverError;

    /// <summary>The first step while connecting, when the address is not typed in: looking for the server, then found.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowServerStep), nameof(ServerStepText))]
    private bool _isFindingServer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowServerStep), nameof(ServerStepText))]
    private bool _serverFound;

    /// <summary>The second step, connecting to the server by name; null until then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnecting))]
    private string? _connectingText;

    /// <summary>Set by the view from PasswordBox.PasswordChanged; deliberately not observable. A new password clears its error.</summary>
    public string Password
    {
        get => _password;
        set
        {
            _password = value;
            PasswordError = null;
        }
    }

    public bool IsPasswordLogin => !UseWindowsAuth;

    public bool IsIdle => !IsBusy;

    public bool IsConnecting => ConnectingText is not null;

    public bool HasErrorMessage => ErrorMessage is not null;

    public bool HasPasswordError => PasswordError is not null;

    public bool HasServerError => ServerError is not null;

    /// <summary>What an empty user name stands for: the e-mail address once one is typed, else the DOMAIN\user form.</summary>
    public string UserNamePlaceholder => Email.Trim() is { } email && email.Contains('@') ? email : Strings.Login_UserNamePlaceholder;

    public bool ShowServerStep => IsFindingServer || ServerFound;

    public string ServerStepText => ServerFound ? Strings.Login_ServerFound : Strings.Login_Autodiscovering;

    public bool HasError => ErrorMessage is not null || PasswordError is not null || ServerError is not null;

    /// <summary>True when saved settings are complete enough to connect without user input.</summary>
    public bool CanAutoConnect { get; }

    /// <summary>True once signed in (<see cref="Connected"/> was raised).</summary>
    public bool IsConnected { get; private set; }

    public event EventHandler<MailSession>? Connected;

    partial void OnEwsUrlChanged(string value) => ServerError = null;

    [RelayCommand]
    private void ShowServer() => ShowServerField = true;

    private bool CanConnect() => !IsBusy && Email.Contains('@');

    [RelayCommand(CanExecute = nameof(CanConnect), IncludeCancelCommand = true)]
    private async Task ConnectAsync(CancellationToken ct)
    {
        ErrorMessage = null;
        PasswordError = null;
        ServerError = null;
        if (!UseWindowsAuth && Password.Length == 0)
        {
            PasswordError = Strings.Login_PasswordRequired;
            return;
        }

        var account = new AccountSettings
        {
            Email = Email.Trim(),
            UserName = UserName.Trim(),
            EwsUrl = EwsUrl.Trim(),
            UseWindowsAuth = UseWindowsAuth,
            RememberPassword = RememberPassword,
        };

        IsBusy = true;
        EwsClient? client = null;
        try
        {
            var credentials = account.CreateCredentials(Password);
            Uri ewsUri;
            if (account.EwsUrl.Length > 0)
            {
                if (!Uri.TryCreate(account.EwsUrl, UriKind.Absolute, out ewsUri!) || ewsUri.Scheme != Uri.UriSchemeHttps)
                {
                    ServerError = Strings.Login_EwsUrlInvalid;
                    return;
                }
            }
            else
            {
                IsFindingServer = true;
                ewsUri = await Autodiscover.DiscoverEwsUrlAsync(account.Email, _createHandler(credentials), ct);
                IsFindingServer = false;
                ServerFound = true;
                account.EwsUrl = ewsUri.ToString();
                EwsUrl = account.EwsUrl;
            }

            ConnectingText = Loc.Format(Strings.Login_ConnectingFormat, ewsUri.Host);
            client = new EwsClient(ewsUri, _createHandler(credentials));
            await client.GetWellKnownFolderIdsAsync(ct); // verifies credentials and mailbox access

            _settings.Save(account);
            try
            {
                if (!account.UseWindowsAuth && account.RememberPassword)
                    _credentials.SavePassword(account.EffectiveUserName, Password);
                else
                    _credentials.RemovePassword(account.EffectiveUserName);
            }
            catch (Exception ex)
            {
                // Not fatal: the user is signed in, they will just be asked again next time.
                System.Diagnostics.Debug.WriteLine("Could not save the password: " + ex);
            }

            var session = new MailSession(client, account, _preferences ?? _settings.LoadPreferences());
            client = null;
            IsConnected = true;
            Connected?.Invoke(this, session);
        }
        catch (OperationCanceledException)
        {
        }
        catch (AutodiscoverNotFoundException ex)
        {
            ShowServerField = true;
            ServerError = ex.Message;
        }
        catch (EwsAuthenticationException ex) when (!account.UseWindowsAuth)
        {
            PasswordError = ex.Message;
        }
        catch (Exception ex) when (ex is EwsException or ArgumentException)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            client?.Dispose();
            IsFindingServer = false;
            ServerFound = false;
            ConnectingText = null;
            IsBusy = false;
        }
    }
}
