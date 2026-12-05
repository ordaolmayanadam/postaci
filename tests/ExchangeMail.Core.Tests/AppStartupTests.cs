using System.Text.RegularExpressions;

namespace ExchangeMail.Core.Tests;

/// <summary>How the app starts: hidden in the tray when Windows or a notification button starts it, and the demo's reach.</summary>
public class AppStartupTests
{
    private static string AppSource() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ExchangeMail.App", "App.xaml.cs"));

    [Fact]
    public void A_start_for_the_tray_never_shows_the_window()
    {
        var source = AppSource();

        // Shown and then hidden, the window flashed for a moment at Windows sign-in or on a notification button.
        Assert.Matches(new Regex(@"var startHidden = StartedInTray && MainWindow\.HasTrayIcon;\s*if \(!startHidden\) MainWindow\.Activate\(\);"), source);
        Assert.DoesNotContain("HideToTray(showHint: false)", source);
    }

    [Fact]
    public void The_demo_shows_no_Windows_notifications()
    {
        // They outlive the demo, and a click on one starts the real app with the demo's item ids.
        Assert.Contains("if (!DemoMode.IsRequested) Notifications.Register();", AppSource());
    }
}
