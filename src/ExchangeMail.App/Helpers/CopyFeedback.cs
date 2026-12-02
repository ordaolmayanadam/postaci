using ExchangeMail.Core.Localization;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace ExchangeMail.App.Helpers;

/// <summary>The copy button beside an address (person card, contacts page): copies it and says so for two seconds.</summary>
internal static class CopyFeedback
{
    public const string CopyGlyph = "";
    private const string DoneGlyph = "";

    /// <summary>
    /// Copies <paramref name="text"/>; the button's <paramref name="icon"/> turns into a check mark and its tooltip says
    /// "Adres kopyalandı" for two seconds, and screen readers hear it.
    /// </summary>
    public static void CopyAddress(Button button, FontIcon icon, string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);

        icon.Glyph = DoneGlyph;
        ToolTipService.SetToolTip(button, Strings.Person_AddressCopied);
        var peer = FrameworkElementAutomationPeer.FromElement(button) ?? FrameworkElementAutomationPeer.CreatePeerForElement(button);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent,
            Strings.Person_AddressCopied, "AddressCopy");
        var timer = button.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            icon.Glyph = CopyGlyph;
            ToolTipService.SetToolTip(button, Strings.Person_CopyAddress);
        };
        timer.Start();
    }
}
