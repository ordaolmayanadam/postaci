using System.Runtime.InteropServices;
using ExchangeMail.App.Helpers;
using ExchangeMail.App.Services;
using ExchangeMail.App.Views;
using ExchangeMail.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;

namespace ExchangeMail.App;

public sealed partial class MainWindow : Window
{
    public static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "Postaci.ico");
    // The tray icon: the colored one, or (a setting) monochrome in the taskbar's light or dark variant.
    private static TrayIconSet TrayIcons { get; } = new(
        IconPath, Asset("Postaci-unread.ico"),
        Asset("Tray-dark.ico"), Asset("Tray-dark-unread.ico"), Asset("Tray-light.ico"), Asset("Tray-light-unread.ico"));
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    // The package's name: "Postacı", or "Postacı Dev" for a debug build installed beside it.
    private static string DisplayName { get; } = Windows.ApplicationModel.Package.Current.DisplayName;

    private TrayIcon? _tray;
    private bool _exitRequested;

    public MainWindow()
    {
        InitializeComponent();
        SystemBackdrop = new AppBackdrop();
        Title = DisplayName;
        TitleText.Text = DisplayName;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        AppWindow.SetIcon(IconPath);
        WindowHelper.Resize(this, 1440, 900);
        ApplyTheme(App.Preferences.Theme);
        if (Content is FrameworkElement themed) WindowHelper.FollowCaptionTheme(this, themed);
        // Plain text (no style) inherits the interface font and size from the frame.
        if (App.InterfaceFontFamily is { } font) RootFrame.FontFamily = font;
        if (Ui.TextScale != 1) RootFrame.FontSize = 14 * Ui.TextScale;

        try
        {
            _tray = new TrayIcon(TrayIcons, DisplayName, App.Preferences.MonochromeTrayIcon);
            _tray.Clicked += (_, _) => BringToFront();
            App.Preferences.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ViewModels.UserPreferences.MonochromeTrayIcon) && _tray is { } tray)
                    tray.Monochrome = App.Preferences.MonochromeTrayIcon;
            };
            _tray.MenuProvider = BuildTrayMenu;
        }
        catch (Exception ex)
        {
            // Without a tray icon the window simply closes normally.
            System.Diagnostics.Debug.WriteLine("Could not create the tray icon: " + ex);
        }

        // As Windows' own title bars: icon and title fade while another window is active, as the caption buttons do
        // (their inactive color is half opacity too, see WindowHelper.ApplyCaptionTheme).
        Activated += (_, e) => TitleContent.Opacity = e.WindowActivationState == WindowActivationState.Deactivated ? 0.5 : 1;
        AppWindow.Closing += OnClosing;
        Closed += (_, _) => _tray?.Dispose();

        ShowLogin(autoConnect: true);
    }

    public ElementTheme CurrentTheme => (Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default;

    public void ApplyTheme(AppTheme theme)
    {
        if (Content is not FrameworkElement root) return;
        root.RequestedTheme = Ui.ToElementTheme(theme);
        WindowHelper.ApplyCaptionTheme(this, root.ActualTheme);
    }

    public void ShowLogin(bool autoConnect)
    {
        RootFrame.Navigate(typeof(LoginPage), autoConnect, new DrillInNavigationTransitionInfo());
        RootFrame.BackStack.Clear();
    }

    public void ShowMail(MailSession session)
    {
        RootFrame.Navigate(typeof(ShellPage), session, new DrillInNavigationTransitionInfo());
        RootFrame.BackStack.Clear();
    }

    /// <summary>Shows the window (also when hidden in the tray or minimized) and gives it focus.</summary>
    public void BringToFront()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    /// <summary>Whether the app has its tray icon (without one, a hidden window could not be brought back).</summary>
    public bool HasTrayIcon => _tray is not null;

    /// <summary>Hides the window; the app keeps checking mail and stays reachable from the tray icon.</summary>
    public void HideToTray(bool showHint = true)
    {
        if (_tray is null) return;
        AppWindow.Hide();

        var preferences = App.Preferences;
        if (showHint && !preferences.TrayHintShown)
        {
            preferences.TrayHintShown = true;
            App.SavePreferences();
            App.Notifications.ShowInfo(Loc.Format(Strings.Tray_StillRunningTitle, DisplayName), Strings.Tray_StillRunningText);
        }
    }

    /// <summary>Updates the tray icon and tooltip with the inbox's unread count.</summary>
    public void SetUnreadCount(int unread) =>
        _tray?.Update(unread > 0, unread > 0
            ? Loc.Format(unread == 1 ? Strings.Tray_UnreadTooltip_One : Strings.Tray_UnreadTooltip, DisplayName, unread)
            : DisplayName);

    /// <summary>Really closes the app (tray menu "Çıkış").</summary>
    /// <summary>Takes the icon out of the notification area now (before a restart ends the process).</summary>
    public void RemoveTrayIcon()
    {
        _tray?.Dispose();
        _tray = null;
    }

    public void Exit()
    {
        _exitRequested = true;
        Close();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitRequested || _tray is null || !App.Preferences.MinimizeToTray) return;
        args.Cancel = true;
        HideToTray();
    }

    private IReadOnlyList<TrayMenuItem> BuildTrayMenu()
    {
        var shell = ShellPage.Current;
        return
        [
            new TrayMenuItem(Loc.Format(Strings.Tray_Open, DisplayName), BringToFront, IsDefault: true),
            new TrayMenuItem(Strings.Mail_New, () =>
            {
                BringToFront();
                shell?.Mail.NewMailCommand.Execute(null);
            }, Enabled: shell is not null),
            new TrayMenuItem(Strings.Tray_CheckMail, () => shell?.RefreshNow(), Enabled: shell is not null),
            TrayMenuItem.Separator,
            new TrayMenuItem(Strings.Tray_Exit, Exit),
        ];
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
