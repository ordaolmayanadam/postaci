using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace ExchangeMail.App.Views;

/// <summary>
/// The frame of a message being written: title bar, size and closing. What is in it, with its bindings, is
/// <see cref="ComposeView"/>: x:Bind in a Window ties the window to its own Activated event, so a closed window was
/// never freed; in a control the bindings go with the control.
/// </summary>
public sealed class ComposeWindow : Window
{
    private readonly ComposeView _view;
    private bool _canClose;

    public ComposeWindow(ComposeViewModel viewModel)
    {
        _view = new ComposeView(viewModel, this) { RequestedTheme = App.MainWindow.CurrentTheme };
        Content = _view;
        SystemBackdrop = new AppBackdrop();

        Title = viewModel.WindowTitle;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(_view.TitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        WindowHelper.SetAppIcon(this);
        WindowHelper.Resize(this, 920, 760);
        WindowHelper.ApplyCaptionTheme(this, _view.ActualTheme);
        _view.ActualThemeChanged += (sender, _) => WindowHelper.ApplyCaptionTheme(this, sender.ActualTheme);

        viewModel.Sent += (_, _) => CloseNow();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ComposeViewModel.WindowTitle)) Title = viewModel.WindowTitle;
        };
        AppWindow.Closing += OnClosing;
        Closed += OnWindowClosed;
    }

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_canClose) return;

        // The editor can only be read asynchronously, so cancel first and close again if nothing would be lost.
        args.Cancel = true;
        if (await _view.ConfirmCloseAsync()) CloseNow();
    }

    /// <summary>
    /// Closes without asking. The title bar is handed back to Windows first, out of sight: drawn by Postacı it keeps
    /// GDI objects of every closed window until Postacı quits, and after closing it is too late to hand back.
    /// </summary>
    private void CloseNow()
    {
        _canClose = true;
        AppWindow.Hide();
        ExtendsContentIntoTitleBar = false;
        AppWindow.TitleBar.ResetToDefault();
        Close();
    }

    /// <summary>
    /// The window's own events (Closed, AppWindow.Closing) hold it from outside .NET, a cycle the collector cannot see:
    /// unhooked here, or every closed window stays, with the writing area, until Postacı quits. The writing area's
    /// browser is closed now too.
    /// </summary>
    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Closed -= OnWindowClosed;
        AppWindow.Closing -= OnClosing;
        _view.Close();
    }
}
