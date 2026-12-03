using ExchangeMail.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ExchangeMail.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        SetUpSections();
        SetUpSignature();
        ReadingZoomBox.ItemsSource = SettingsViewModel.ReadingZooms.Select(SettingsViewModel.ZoomLabel).ToList();
        ShortcutsExpander.Items.Add(new CommunityToolkit.WinUI.Controls.SettingsCard
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ContentAlignment = CommunityToolkit.WinUI.Controls.ContentAlignment.Vertical,
            Content = BuildShortcutList(),
        });
    }

    /// <summary>
    /// The shortcuts in one card, by group (so a key used in two places says where), each key in a key cap as in
    /// Windows' and Outlook's lists. Screen readers hear "Reply: Ctrl+R" on the action.
    /// </summary>
    private StackPanel BuildShortcutList()
    {
        var list = new StackPanel();
        foreach (var group in Helpers.Shortcuts.Groups)
        {
            list.Children.Add(new TextBlock
            {
                Text = group.Name,
                Style = Helpers.Ui.AppStyle("ShortcutGroupHeaderStyle"),
                Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 16, 0, 4),
            });
            foreach (var shortcut in group.Shortcuts)
            {
                var row = new Grid { Padding = new Thickness(0, 4, 0, 4), ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var separator = shortcut.Separator ?? Strings.Common_Or;
                var spoken = string.Join($" {separator} ", shortcut.Alternatives.Select(a => string.Join("+", a)));
                var action = new TextBlock { Text = shortcut.Action, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(action, $"{shortcut.Action}: {spoken}");
                row.Children.Add(action);
                var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(keys, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                for (var i = 0; i < shortcut.Alternatives.Count; i++)
                {
                    if (i > 0) keys.Children.Add(new TextBlock { Text = separator, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), Style = Helpers.Ui.AppStyle("SecondaryTextStyle") });
                    foreach (var key in shortcut.Alternatives[i])
                        keys.Children.Add(new Border { Style = Helpers.Ui.AppStyle("KeyCapStyle"), Child = new TextBlock { Text = key, Style = Helpers.Ui.AppStyle("KeyCapTextStyle") } });
                }
                Grid.SetColumn(keys, 1);
                row.Children.Add(keys);
                list.Children.Add(row);
                _shortcutRows.Add((shortcut, row));
            }
        }
        return list;
    }

    public SettingsViewModel ViewModel { get; private set; } = null!;

    /// <summary>The sender of the interface font's sample row (its initials and color too).</summary>
    public string SampleSender { get; } = Strings.Settings_SampleSender;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not SettingsViewModel vm) return;
        // Every visit: the startup switch can be changed in Windows Settings meanwhile.
        _ = vm.LoadStartupAsync();
        if (vm == ViewModel) return;
        ViewModel = vm;
        ViewModel.RestartRequested += (_, _) => App.Restart();
        Bindings.Update();
        try
        {
            SetUpColorSet();
        }
        catch (Exception ex)
        {
            // Settings stay usable without the color set section.
            Diagnostics.Log("Color set section", ex);
        }
        _ = LoadAccountPhotoAsync();
        try
        {
            await LoadSignatureAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Signature editor", ex);
        }
    }

    /// <summary>Shows the diagnostics log in Explorer (selected), or its folder when there is no log yet.</summary>
    private void OnOpenDiagnostics(object sender, RoutedEventArgs e)
    {
        var log = Diagnostics.LogPath;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe",
                File.Exists(log) ? $"/select,\"{log}\"" : $"\"{AppInfo.DataDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ViewModel.ErrorMessage = ex.Message;
        }
    }

    // The signature is saved as it is typed, like the other settings: while the editor has the focus, every moment it
    // changed since the last look (the editor runs no page scripts, so it cannot tell), and when the focus or the page
    // is left. "Saved" shows for a few seconds after each save.
    private DispatcherQueueTimer? _signatureTimer;
    private DispatcherQueueTimer? _signatureSavedTimer;
    private string? _savedSignature; // the editor's HTML as last saved; null until the signature is in the editor
    private bool _savingSignature;

    private void SetUpSignature()
    {
        SignatureEditor.Placeholder = Strings.Settings_SignaturePlaceholder;
        _signatureTimer = DispatcherQueue.CreateTimer();
        _signatureTimer.Interval = TimeSpan.FromSeconds(1.5);
        _signatureTimer.Tick += async (_, _) => await SaveSignatureAsync();
        _signatureSavedTimer = DispatcherQueue.CreateTimer();
        _signatureSavedTimer.Interval = TimeSpan.FromSeconds(3);
        _signatureSavedTimer.IsRepeating = false;
        _signatureSavedTimer.Tick += (_, _) => SignatureSavedText.Opacity = 0;
        SignatureEditor.GotFocus += (_, _) => _signatureTimer.Start();
        SignatureEditor.LostFocus += async (_, _) =>
        {
            _signatureTimer.Stop();
            await SaveSignatureAsync();
        };
    }

    private async Task LoadSignatureAsync()
    {
        await SignatureEditor.SetHtmlAsync(ViewModel.SignatureHtml);
        // As the editor gives it back (it may write the same signature a little differently): only a real edit saves.
        _savedSignature = await SignatureEditor.GetHtmlAsync();
    }

    private async Task SaveSignatureAsync()
    {
        if (_savingSignature || _savedSignature is null) return;
        _savingSignature = true;
        try
        {
            var html = await SignatureEditor.GetHtmlAsync();
            if (html == _savedSignature) return;
            _savedSignature = html;
            if (!ViewModel.SaveSignature(html)) return;
            SignatureSavedText.Opacity = 1;
            _signatureSavedTimer?.Stop();
            _signatureSavedTimer?.Start();
            var peer = FrameworkElementAutomationPeer.FromElement(SignatureSavedText) ?? FrameworkElementAutomationPeer.CreatePeerForElement(SignatureSavedText);
            peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent,
                Strings.Settings_Saved, "SignatureSaved");
        }
        catch (Exception ex)
        {
            _signatureTimer?.Stop();
            ViewModel.ErrorMessage = Loc.Format(Strings.Settings_SignatureSaveFailed, ex.Message);
        }
        finally
        {
            _savingSignature = false;
        }
    }

    protected override async void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _signatureTimer?.Stop();
        await SaveSignatureAsync();
    }

    /// <summary>The account's directory photo in place of its initials, when it has one.</summary>
    private async Task LoadAccountPhotoAsync()
    {
        try
        {
            AccountPicture.ProfilePicture = await Helpers.PhotoImages.GetAsync(ViewModel.AccountEmail, _ => ViewModel.GetAccountPhotoAsync());
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Account photo", ex); // the initials stay
        }
    }

    /// <summary>Copies the server address; the button says so for two seconds.</summary>
    private void OnCopyServer(object sender, RoutedEventArgs e) =>
        Helpers.CopyFeedback.CopyAddress(CopyServerButton, CopyServerIcon, ViewModel.ServerUrl);
}
