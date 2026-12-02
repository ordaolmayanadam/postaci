using System.ComponentModel;
using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using Windows.UI.Core;

namespace ExchangeMail.App.Views;

public sealed partial class LoginPage : Page
{
    public LoginPage()
    {
        ViewModel = new LoginViewModel(App.Settings, App.Credentials, App.Preferences, DemoMode.LoginHandlers());
        ViewModel.Connected += (_, session) => App.MainWindow.ShowMail(session);
        ViewModel.PropertyChanged += OnViewModelChanged;
        InitializeComponent();
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, FocusFirstEmptyField);
    }

    /// <summary>
    /// The address is focused when the page opens (WinUI's first field). When it is already filled in (after signing
    /// out, or when the password is not saved), the password is what is left to type: start there instead.
    /// </summary>
    private void FocusFirstEmptyField()
    {
        if (ViewModel.IsPasswordLogin && !string.IsNullOrWhiteSpace(ViewModel.Email) && string.IsNullOrEmpty(PasswordInput.Password))
            PasswordInput.Focus(FocusState.Programmatic);
    }

    public LoginViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        PasswordInput.Password = ViewModel.Password;
        if (e.Parameter is not true) return;

        if (ViewModel.CanAutoConnect && ViewModel.ConnectCommand.CanExecute(null))
        {
            await ViewModel.ConnectCommand.ExecuteAsync(null);
            if (ViewModel.IsConnected) return; // the shell is showing
        }

        // Started hidden in the tray (Windows sign-in) but the user has to sign in: show the window.
        // Deferred, because on the synchronous path the window is still being constructed.
        if (App.StartedInTray) DispatcherQueue.TryEnqueue(() => App.MainWindow?.BringToFront());
    }

    /// <summary>
    /// Keeps the keyboard where the work is: Connect turns into Cancel while connecting and back; a refused password is
    /// selected to type again, a server that was not found puts the cursor in its address. A field's error is read out.
    /// </summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Deferred: the field is still disabled (connecting) or collapsed (the server address) when the error is set.
        var low = Microsoft.UI.Dispatching.DispatcherQueuePriority.Low;
        switch (e.PropertyName)
        {
            case nameof(LoginViewModel.IsBusy):
                // The fields are disabled while connecting, so the keyboard goes to Cancel, and back to Connect after.
                if (ViewModel.IsBusy)
                    DispatcherQueue.TryEnqueue(low, () => CancelButton.Focus(FocusState.Programmatic));
                else if (CancelButton.FocusState != FocusState.Unfocused)
                    DispatcherQueue.TryEnqueue(low, () =>
                    {
                        if (!ViewModel.HasError) ConnectButton.Focus(FocusState.Programmatic);
                    });
                break;
            case nameof(LoginViewModel.PasswordError) when ViewModel.PasswordError is not null:
                DispatcherQueue.TryEnqueue(low, () =>
                {
                    PasswordInput.Focus(FocusState.Programmatic);
                    PasswordInput.SelectAll();
                });
                Announce(PasswordErrorText);
                break;
            case nameof(LoginViewModel.ServerError) when ViewModel.ServerError is not null:
                DispatcherQueue.TryEnqueue(low, () =>
                {
                    ServerInput.Focus(FocusState.Programmatic);
                    ServerInput.SelectAll();
                });
                Announce(ServerErrorText);
                break;
        }
    }

    /// <summary>Has a screen reader read out <paramref name="element"/> (a live region) once it is shown.</summary>
    private void Announce(FrameworkElement element) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            FrameworkElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => ViewModel.Password = PasswordInput.Password;

    private void OnPasswordFocusChanged(object sender, RoutedEventArgs e) => UpdateCapsLock();

    private void OnPasswordKeyUp(object sender, KeyRoutedEventArgs e) => UpdateCapsLock();

    /// <summary>"Caps Lock is on" under the password, only while typing there.</summary>
    private void UpdateCapsLock()
    {
        var on = PasswordInput.FocusState != FocusState.Unfocused
                 && InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.CapitalLock).HasFlag(CoreVirtualKeyStates.Locked);
        var visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (CapsLockWarning.Visibility == visibility) return;
        CapsLockWarning.Visibility = visibility;
        if (on) Announce(CapsLockWarning);
    }

    /// <summary>The server address field opens (ShowServerCommand); the cursor goes there.</summary>
    private void OnShowServerClick(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => ServerInput.Focus(FocusState.Programmatic));

    /// <summary>Enter in any field connects, as the Connect button does (not only in the password box).</summary>
    private void OnFieldKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && ViewModel.ConnectCommand.CanExecute(null))
        {
            e.Handled = true;
            ViewModel.ConnectCommand.Execute(null);
        }
    }
}
