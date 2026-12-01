using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ExchangeMail.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        SetUpSections();
        ReadingZoomBox.ItemsSource = SettingsViewModel.ReadingZooms
            .Select(z => (z / 100.0).ToString("P0", System.Globalization.CultureInfo.CurrentUICulture)).ToList();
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
    private static StackPanel BuildShortcutList()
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
        await SignatureEditor.SetHtmlAsync(ViewModel.SignatureHtml);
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

    private async void OnSaveSignature(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.SignatureHtml = await SignatureEditor.GetHtmlAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Settings_SignatureSaveFailed, ex.Message);
        }
    }
}
