using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace ExchangeMail.App.Views;

public sealed partial class LoginPage : Page
{
    public LoginPage()
    {
        ViewModel = new LoginViewModel(App.Settings, App.Credentials, App.Preferences);
        ViewModel.Connected += (_, session) => App.MainWindow.ShowMail(session);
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
            if (ViewModel.ErrorMessage is null) return; // signed in; the shell is showing
        }

        // Started hidden in the tray (Windows sign-in) but the user has to sign in: show the window.
        // Deferred, because on the synchronous path the window is still being constructed.
        if (App.StartedInTray) DispatcherQueue.TryEnqueue(() => App.MainWindow?.BringToFront());
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => ViewModel.Password = PasswordInput.Password;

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
