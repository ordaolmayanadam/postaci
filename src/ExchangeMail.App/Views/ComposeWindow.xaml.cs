using ExchangeMail.App.Helpers;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace ExchangeMail.App.Views;

public sealed partial class ComposeWindow : Window
{
    /// <summary>Larger pictures go as attachments: in the body they would make the message too big to edit and send.</summary>
    private const long MaxPictureBytes = 10 * 1024 * 1024;

    private bool _canClose;

    /// <summary>Editor HTML at open or last save; differences count as unsaved changes.</summary>
    private string? _savedHtml;

    public ComposeWindow(ComposeViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        SystemBackdrop = new AppBackdrop();

        Title = ViewModel.WindowTitle;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarArea);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        AppWindow.SetIcon(MainWindow.IconPath);
        WindowHelper.Resize(this, 920, 760);

        ViewModel.ConfirmAsync = ConfirmAsync;
        ViewModel.AskAttachmentAsync = AskAttachmentAsync;
        ViewModel.AttachRequested += (_, _) => OnAttachClick(this, new RoutedEventArgs());
        SetUpRecipients();
        ViewModel.MarkFieldsSaved(); // what the window opened with is no change to ask about on closing
        // Recipient warnings (MailTips) as recipients are typed, and right away for a reply's recipients.
        ViewModel.CheckRecipients = true;
        _ = ViewModel.RefreshMailTipsAsync();
        ViewModel.ReadBodyHtmlAsync = Editor.GetHtmlAsync;
        _ = Editor.SetHtmlAsync(ViewModel.InitialHtml);
        Editor.ImageRequested += async (_, _) => await InsertPictureAsync();
        ViewModel.DraftSaved += async (_, _) => _savedHtml = await Editor.GetHtmlAsync();
        ViewModel.BodyReplaced += async (_, html) =>
        {
            await Editor.SetHtmlAsync(html);
            _savedHtml = await Editor.GetHtmlAsync();
        };
        ViewModel.Sent += (_, _) =>
        {
            _canClose = true;
            Close();
        };
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ComposeViewModel.WindowTitle)) Title = ViewModel.WindowTitle;
        };
        AppWindow.Closing += OnClosing;
        Root.RequestedTheme = App.MainWindow.CurrentTheme;
        WindowHelper.ApplyCaptionTheme(this, Root.ActualTheme);
        Root.ActualThemeChanged += (sender, _) => WindowHelper.ApplyCaptionTheme(this, sender.ActualTheme);
        Root.Loaded += async (_, _) =>
        {
            try
            {
                await Editor.EnsureInitializedAsync();
                _savedHtml = await Editor.GetHtmlAsync();
                var response = ViewModel.IsResponse || ViewModel.IsEditingDraft;
                if (response) await Editor.FocusEditorAsync();
                else ToBox.Focus(FocusState.Programmatic);

                // Loads the quoted original (replies, forwards) or the draft's images; BodyReplaced updates the editor.
                await ViewModel.PrepareAsync();
                if (response) await Editor.FocusEditorAsync();
            }
            catch (Exception ex)
            {
                ViewModel.ErrorMessage = Loc.Format(Strings.Compose_EditorFailed, ex.Message);
            }
        };
    }

    public ComposeViewModel ViewModel { get; }

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_canClose) return;

        // The editor can only be read asynchronously, so cancel first and close again if nothing would be lost.
        args.Cancel = true;
        var changed = ViewModel.HasAttachmentChanges || ViewModel.HasFieldChanges;
        try
        {
            changed |= _savedHtml is not null && await Editor.GetHtmlAsync() != _savedHtml;
        }
        catch (Exception)
        {
            // editor never started; nothing typed
        }

        switch (changed ? await AskSaveAsync() : ContentDialogResult.Secondary)
        {
            case ContentDialogResult.Primary:
                if (!await SaveDraftAsync()) return; // the error shows; the window stays open
                break;
            case ContentDialogResult.Secondary:
                break;
            default:
                return; // Cancel: keep writing
        }
        _canClose = true;
        _ = ViewModel.DiscardAsync(); // removes the draft made only to show the original (a saved one stays)
        Close();
    }

    /// <summary>As in Outlook: Save as draft (the default), Don't save, or Cancel (also Escape).</summary>
    private Task<ContentDialogResult> AskSaveAsync() => new ContentDialog
    {
        Title = Strings.Compose_DiscardTitle,
        Content = new TextBlock { Text = Strings.Compose_DiscardQuestion, TextWrapping = TextWrapping.Wrap },
        PrimaryButtonText = Strings.Compose_SaveAsDraft,
        SecondaryButtonText = Strings.Compose_DontSave,
        CloseButtonText = Strings.Common_Cancel,
        DefaultButton = ContentDialogButton.Primary,
        XamlRoot = Root.XamlRoot,
        RequestedTheme = Root.ActualTheme,
    }.ShowAsync().AsTask();

    /// <summary>Saves the draft before closing; false when it could not be saved (busy, or an error that now shows).</summary>
    private async Task<bool> SaveDraftAsync()
    {
        if (!ViewModel.SaveDraftCommand.CanExecute(null)) return false;
        var saved = false;
        void OnSaved(object? sender, EventArgs e) => saved = true;
        ViewModel.DraftSaved += OnSaved;
        try
        {
            await ViewModel.SaveDraftCommand.ExecuteAsync(null);
        }
        finally
        {
            ViewModel.DraftSaved -= OnSaved;
        }
        return saved;
    }

    /// <summary>Shows the Bcc field (and the button goes) with the cursor in it.</summary>
    private void OnShowBcc(object sender, RoutedEventArgs e)
    {
        ViewModel.ShowBcc = true;
        DispatcherQueue.TryEnqueue(() => BccBox.Focus(FocusState.Programmatic));
    }

    private async void OnAttachClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));

        var files = await picker.PickMultipleFilesAsync();
        await AddFilesAsync(files);
    }

    private async Task InsertPictureAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
        foreach (var type in new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp" }) picker.FileTypeFilter.Add(type);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (await picker.PickSingleFileAsync() is not { } file) return;

        try
        {
            var size = new FileInfo(file.Path).Length;
            if (size > MaxPictureBytes)
            {
                ViewModel.ErrorMessage = Loc.Format(Strings.Compose_ImageTooLarge, file.Name, MailFormat.FileSize(size), MailFormat.FileSize(MaxPictureBytes));
                return;
            }
            await Editor.InsertImageAsync(MailFormat.GuessContentType(file.Name), await File.ReadAllBytesAsync(file.Path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Compose_AttachFailed, file.Name, ex.Message);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = Strings.Compose_DropCaption;
            DropOverlay.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Leaving a field for the overlay also reports a leave (bubbled from the field): the overlay goes only once the
    /// pointer has left the window's content.
    /// </summary>
    private void OnDragLeave(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(Root);
        if (p.X <= 0 || p.Y <= 0 || p.X >= Root.ActualWidth || p.Y >= Root.ActualHeight) DropOverlay.Visibility = Visibility.Collapsed;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        await AddFilesAsync(items.OfType<StorageFile>());
    }

    private async Task AddFilesAsync(IEnumerable<StorageFile> files)
    {
        foreach (var file in files)
        {
            try
            {
                ViewModel.AddAttachment(file.Name, await File.ReadAllBytesAsync(file.Path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ViewModel.ErrorMessage = Loc.Format(Strings.Compose_AttachFailed, file.Name, ex.Message);
            }
        }
    }

    private void OnRemoveAttachment(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is OutgoingAttachment attachment)
            ViewModel.RemoveAttachmentCommand.Execute(attachment);
    }

    private void OnRemoveExistingAttachment(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is AttachmentInfo attachment)
            ViewModel.RemoveExistingAttachmentCommand.Execute(attachment);
    }

    private void OnErrorClosed(InfoBar sender, object args) => ViewModel.ErrorMessage = null;

    private Task<bool> ConfirmAsync(string title, string message) => Dialogs.ConfirmAsync(Root.XamlRoot, title, message);

    /// <summary>
    /// To, Cc and Bcc as pills over the message's recipient text: filled once from it (a reply's or draft's recipients),
    /// then writing back every change. MailTips mark the pills; a pill opens the person's card.
    /// </summary>
    private void SetUpRecipients()
    {
        (Controls.RecipientBox Box, Func<string> Get, Action<string> Set)[] fields =
        [
            (ToBox, () => ViewModel.To, v => ViewModel.To = v),
            (CcBox, () => ViewModel.Cc, v => ViewModel.Cc = v),
            (BccBox, () => ViewModel.Bcc, v => ViewModel.Bcc = v),
        ];
        foreach (var (box, get, set) in fields)
        {
            box.SetValue(get());
            box.SuggestAsync = ViewModel.SuggestRecipientsAsync;
            box.NameFor = ViewModel.FindNameAsync;
            box.CardFor = CardFor;
            box.ValueChanged += (_, _) => set(box.Value);
        }
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ComposeViewModel.RecipientMarks)) return;
            foreach (var (box, _, _) in fields) box.ApplyMarks(ViewModel.RecipientMarks);
        };
    }

    private FrameworkElement CardFor(MailboxAddress address)
    {
        var card = new PersonCardViewModel(ViewModel.Client, ViewModel.AccountEmail);
        _ = card.LoadAsync(address);
        return new Controls.PersonCard(card, Root.ActualTheme, compose: null);
    }

    /// <summary>"Did you forget the attachment?" Escape (no button) keeps the message open.</summary>
    private async Task<AttachmentChoice> AskAttachmentAsync(string word)
    {
        var dialog = new ContentDialog
        {
            Title = Strings.Compose_AttachmentReminderTitle,
            Content = new TextBlock { Text = Loc.Format(Strings.Compose_AttachmentReminderText, word), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Strings.Compose_AddAttachment,
            SecondaryButtonText = Strings.Compose_SendAnyway,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.ActualTheme,
        };
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => AttachmentChoice.AddAttachment,
            ContentDialogResult.Secondary => AttachmentChoice.SendAnyway,
            _ => AttachmentChoice.Cancel,
        };
    }
}
