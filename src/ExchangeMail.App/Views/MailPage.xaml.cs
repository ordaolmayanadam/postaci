using System.ComponentModel;
using ExchangeMail.App.Controls;
using ExchangeMail.App.Helpers;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;

namespace ExchangeMail.App.Views;

/// <summary>Mail view. Cached by the shell frame, so it is initialized once per session.</summary>
public sealed partial class MailPage : Page
{
    private readonly HtmlViewer _body;
    private MessageDetailViewModel? _shownDetail;

    /// <summary>Rows being dragged from the message list, until the drag ends.</summary>
    private IReadOnlyList<MessageItemViewModel>? _dragged;

    /// <summary>Set while the list selection is changed from the view model, so it is not echoed back.</summary>
    private bool _syncingSelection;

    public MailPage()
    {
        InitializeComponent();
        ListSkeleton.ItemsSource = Enumerable.Range(0, 8).ToList(); // rows of the placeholder shown while a list loads
        _body = new HtmlViewer(BodyView);
        _body.DarkChanged += (_, _) => UpdateLightBackgroundButton();
        Loaded += (_, _) => UpdateLightBackgroundButton();

        var preferences = App.Preferences;
        Ui.RestoreWidth(FolderColumn, preferences.MailFolderPaneWidth);
        Ui.RestoreWidth(ListColumn, preferences.MailListPaneWidth);
        Ui.SaveWidthOnResize(FolderSplitter, FolderColumn, w => preferences.MailFolderPaneWidth = w);
        Ui.SaveWidthOnResize(ListSplitter, ListColumn, w => preferences.MailListPaneWidth = w);

        ApplyFolderDensity(preferences.CompactFolderList);
        preferences.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UserPreferences.CompactFolderList)) ApplyFolderDensity(preferences.CompactFolderList);
            if (e.PropertyName is nameof(UserPreferences.CompactMessageList) or nameof(UserPreferences.ShowSenderPhotos))
                RefreshMessageRows();
        };
    }

    // Decoded sender photos by address (null: none in the directory), shared by every row showing that sender.
    private readonly Dictionary<string, ImageSource?> _senderPhotos = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A message row came into view or got another message: density, then the sender's photo.</summary>
    private void OnMessageContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not MessageItemViewModel item) return;
        if (args.ItemContainer.ContentTemplateRoot is Grid row) _ = ShowMessageRowAsync(args.ItemContainer, row, item);
    }

    /// <summary>Applies a changed setting to the rows on screen; rows created later get it as they come into view.</summary>
    private void RefreshMessageRows()
    {
        foreach (var item in MessageList.Items.OfType<MessageItemViewModel>())
        {
            if (MessageList.ContainerFromItem(item) is ListViewItem { ContentTemplateRoot: Grid row } container)
                _ = ShowMessageRowAsync(container, row, item);
        }
    }

    private async Task ShowMessageRowAsync(SelectorItem container, Grid row, MessageItemViewModel item)
    {
        var preferences = App.Preferences;
        // A stand-in for a message still loading can't be selected or focused (rows are recycled: set it every time).
        container.IsEnabled = !item.IsPlaceholder;
        row.Padding = preferences.CompactMessageList ? new Thickness(0, 4, 0, 4) : new Thickness(0, 8, 0, 8);
        if (row.FindName("PreviewArea") is FrameworkElement preview)
            preview.Visibility = !preferences.CompactMessageList && item.HasPreview ? Visibility.Visible : Visibility.Collapsed;
        if (row.FindName("PlaceholderAvatar") is FrameworkElement circle)
            circle.Visibility = preferences.ShowSenderPhotos && item.IsPlaceholder ? Visibility.Visible : Visibility.Collapsed;
        if (row.FindName("Avatar") is not PersonPicture avatar) return;

        avatar.Visibility = preferences.ShowSenderPhotos && !item.IsPlaceholder ? Visibility.Visible : Visibility.Collapsed;
        // The message this row is set up for. Not container.Content: while the list prepares a row (an inserted one,
        // or one it re-prepares as a conversation opens or closes) that can still be the earlier message, and a photo
        // already at hand was then left out.
        avatar.Tag = item;
        avatar.ProfilePicture = null;
        if (!preferences.ShowSenderPhotos || item.IsPlaceholder || item.PhotoAddress is not { } address) return;
        if (_senderPhotos.TryGetValue(address, out var photo))
        {
            avatar.ProfilePicture = photo;
            return;
        }
        photo = await DecodePhotoAsync(await ViewModel.GetPhotoAsync(address));
        _senderPhotos[address] = photo;
        // The row may show another message by now (scrolling recycles rows).
        if (avatar.Tag == item) avatar.ProfilePicture = photo;
    }

    private static async Task<ImageSource?> DecodePhotoAsync(byte[]? photo)
    {
        if (photo is null) return null;
        try
        {
            using var stream = new MemoryStream(photo);
            // Decoded at twice the 32 px it is shown at, for sharp edges on high DPI screens without the full size.
            var image = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 64, DecodePixelType = Microsoft.UI.Xaml.Media.Imaging.DecodePixelType.Logical };
            await image.SetSourceAsync(stream.AsRandomAccessStream());
            return image;
        }
        catch (Exception)
        {
            return null; // an unreadable photo keeps the initials
        }
    }

    /// <summary>
    /// Folder row height: compact (32 px) or the standard list spacing (40 px). The style covers rows created later;
    /// rows already on screen are adjusted directly, so a change in Settings applies right away without reloading.
    /// </summary>
    private void ApplyFolderDensity(bool compact)
    {
        var minHeight = compact ? 32d : 40d;
        var padding = compact ? new Thickness(12, 0, 8, 0) : new Thickness(14, 0, 12, 0);

        var style = new Style(typeof(ListViewItem));
        if (Application.Current.Resources.TryGetValue("DefaultListViewItemStyle", out var standard) && standard is Style basedOn)
            style.BasedOn = basedOn;
        style.Setters.Add(new Setter(MinHeightProperty, minHeight));
        style.Setters.Add(new Setter(PaddingProperty, padding));
        FolderList.ItemContainerStyle = style;

        foreach (var item in FolderList.Items)
        {
            if (FolderList.ContainerFromItem(item) is ListViewItem row)
            {
                row.MinHeight = minHeight;
                row.Padding = padding;
            }
        }
    }

    public MainViewModel ViewModel { get; private set; } = null!;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not MainViewModel vm || vm == ViewModel) return;

        ViewModel = vm;
        ViewModel.ConfirmAsync = (title, message) => Dialogs.ConfirmAsync(XamlRoot, title, message);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.RowsUpdated += (_, rows) =>
        {
            foreach (var item in rows)
            {
                if (MessageList.ContainerFromItem(item) is ListViewItem { ContentTemplateRoot: Grid row } container)
                    _ = ShowMessageRowAsync(container, row, item);
            }
        };
        UpdateListSkeleton();
        Bindings.Update();
        _ = ShowAccountPictureAsync();

        try
        {
            await _body.InitializeAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Mail_WebViewFailed, ex.Message);
        }

        await ViewModel.InitializeAsync();
    }

    /// <summary>The placeholder rows pulse only while they are shown.</summary>
    private void UpdateListSkeleton()
    {
        var pulse = (Storyboard)ListSkeleton.Resources["SkeletonPulse"];
        if (ViewModel.ShowListSkeleton) pulse.Begin();
        else pulse.Stop();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ShowListSkeleton))
        {
            UpdateListSkeleton();
            return;
        }
        if (e.PropertyName == nameof(MainViewModel.SelectedItems))
        {
            SyncListSelection();
            return;
        }
        if (e.PropertyName != nameof(MainViewModel.Current)) return;
        if (_shownDetail is not null) _shownDetail.PropertyChanged -= OnDetailPropertyChanged;
        _shownDetail = ViewModel.Current;
        if (_shownDetail is not null) _shownDetail.PropertyChanged += OnDetailPropertyChanged;
        // "Light background" is for the message it was chosen on; the next one is shown dark again.
        LightBackgroundButton.IsChecked = false;
        _body.ForceLight = false;
        UpdateLightBackgroundButton();
        _body.Show(_shownDetail?.DisplayHtml);
        ShowAddresses(_shownDetail?.Detail);
    }

    private void ShowAddresses(MailDetail? detail)
    {
        FillAddresses(ToLine, detail?.To ?? []);
        FillAddresses(CcLine, detail?.Cc ?? []);
        _ = ShowSenderPhotoAsync(detail);
    }

    /// <summary>Your name (for the initials) and photo from the company directory, above the folders.</summary>
    private async Task ShowAccountPictureAsync()
    {
        if (await ViewModel.GetAccountPersonAsync() is not { } person) return;
        AccountPicture.DisplayName = person.DisplayName;
        if (person.Photo is not { } photo) return;
        try
        {
            using var stream = new MemoryStream(photo);
            var image = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 64, DecodePixelType = Microsoft.UI.Xaml.Media.Imaging.DecodePixelType.Logical };
            await image.SetSourceAsync(stream.AsRandomAccessStream());
            AccountPicture.ProfilePicture = image;
        }
        catch (Exception)
        {
            // An unreadable photo keeps the initials.
        }
    }

    /// <summary>The sender's directory photo instead of initials, when the directory has one.</summary>
    private async Task ShowSenderPhotoAsync(MailDetail? detail)
    {
        SenderPicture.ProfilePicture = null;
        if (detail?.From?.Address is not { } address) return;
        var photo = await ViewModel.GetPhotoAsync(address);
        if (photo is null || ViewModel.Current?.Detail != detail) return; // another message was opened meanwhile
        try
        {
            using var stream = new MemoryStream(photo);
            var image = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            await image.SetSourceAsync(stream.AsRandomAccessStream());
            if (ViewModel.Current?.Detail == detail) SenderPicture.ProfilePicture = image;
        }
        catch (Exception)
        {
            // An unreadable photo keeps the initials.
        }
    }

    private void OnFromClicked(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Current?.Detail.From is { } from) ShowPersonCard(from, FromButton);
    }

    /// <summary>One link per address, separated like Outlook's "; ". Link colors come from the theme.</summary>
    /// <summary>
    /// A recipient line: each name a link to the person's card. A long list shows its first names and "and N more",
    /// which opens the rest, so a large distribution does not push the message down (see MailFormat.ShownRecipients).
    /// </summary>
    private void FillAddresses(TextBlock line, IReadOnlyList<MailboxAddress> people, bool all = false)
    {
        line.Inlines.Clear();
        var shown = all ? people.Count : MailFormat.ShownRecipients(people.Count);
        for (var i = 0; i < shown; i++)
        {
            if (i > 0) line.Inlines.Add(new Run { Text = "; " });
            var person = people[i];
            var link = new Hyperlink { UnderlineStyle = UnderlineStyle.None };
            link.Inlines.Add(new Run { Text = person.Display });
            link.Click += (_, _) => ShowPersonCard(person, line);
            line.Inlines.Add(link);
        }
        if (shown == people.Count) return;
        var more = new Hyperlink { UnderlineStyle = UnderlineStyle.None };
        more.Inlines.Add(new Run { Text = Loc.Format(Strings.Mail_MoreRecipients, people.Count - shown) });
        more.Click += (_, _) => FillAddresses(line, people, all: true);
        line.Inlines.Add(new Run { Text = " " });
        line.Inlines.Add(more);
    }

    private void OnSenderPictureTapped(object sender, TappedRoutedEventArgs e)
    {
        if (ViewModel.Current?.Detail.From is { } from && sender is FrameworkElement anchor) ShowPersonCard(from, anchor);
    }

    private void ShowPersonCard(MailboxAddress person, FrameworkElement anchor)
    {
        var card = new PersonCardViewModel(ViewModel.Client, ViewModel.AccountEmail);
        // Popups don't inherit the window's theme; give the flyout the page's own.
        var theme = Ui.ThemeOf(this);
        var presenterStyle = new Style(typeof(FlyoutPresenter));
        presenterStyle.Setters.Add(new Setter(RequestedThemeProperty, theme));
        // A flyout is at most 456 wide by default; the card needs room for its four buttons.
        presenterStyle.Setters.Add(new Setter(MaxWidthProperty, double.PositiveInfinity));
        Flyout? flyout = null;
        flyout = new Flyout
        {
            Content = new PersonCard(card, theme,
                compose: address =>
                {
                    flyout?.Hide();
                    ViewModel.NewMailTo(address);
                },
                sendFile: address =>
                {
                    flyout?.Hide();
                    _ = ShellPage.Current?.SendFileToAsync(address);
                },
                schedule: address =>
                {
                    flyout?.Hide();
                    _ = ShellPage.Current?.ScheduleWithAsync(address);
                }),
            FlyoutPresenterStyle = presenterStyle,
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
        };
        flyout.ShowAt(anchor);
        _ = card.LoadAsync(person);
    }

    private void UpdateLightBackgroundButton()
    {
        LightBackgroundButton.Visibility = _body.IsDark ? Visibility.Visible : Visibility.Collapsed;
        LightBackgroundButton.IsEnabled = _shownDetail is not null;
    }

    /// <summary>
    /// In a narrow reading pane the light background button keeps only its icon (its name stays in the tooltip and
    /// for screen readers), so the subject keeps most of the line.
    /// </summary>
    private void OnSubjectLineSizeChanged(object sender, SizeChangedEventArgs e) =>
        LightBackgroundLabel.Visibility = e.NewSize.Width < 560 * Ui.TextScale ? Visibility.Collapsed : Visibility.Visible;

    private void OnLightBackgroundClick(object sender, RoutedEventArgs e) =>
        _body.ForceLight = LightBackgroundButton.IsChecked == true;

    private void OnDetailPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MessageDetailViewModel.DisplayHtml)) _body.Show(_shownDetail?.DisplayHtml);
    }

    private async void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ViewModel.SearchText = args.QueryText;
        await ViewModel.SearchCommand.ExecuteAsync(null);
    }

    private void OnFocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
    }

    private async void OnToggleConversation(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MessageItemViewModel row }) await ViewModel.ToggleConversationCommand.ExecuteAsync(row);
    }

    private async void OnMessageListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Right opens the selected conversation, Left closes it (or goes back up from one of its messages).
        if (e.Key is VirtualKey.Right or VirtualKey.Left && ViewModel.SelectedMessage is { } row)
        {
            var open = e.Key == VirtualKey.Right;
            if (row.CanExpand && row.IsExpanded != open)
            {
                e.Handled = true;
                await ViewModel.ToggleConversationCommand.ExecuteAsync(row);
                return;
            }
            if (!open && row.Parent is { } parent)
            {
                e.Handled = true;
                ViewModel.SelectedMessage = parent;
                return;
            }
        }

        if (e.Key == VirtualKey.Delete && ViewModel.DeleteCommand.CanExecute(null))
        {
            e.Handled = true;
            ViewModel.DeleteCommand.Execute(null);
        }
    }

    private void OnMessageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || ViewModel is null || ViewModel.IsReorderingList) return;
        ViewModel.SetSelection(MessageList.SelectedItems.OfType<MessageItemViewModel>().ToList());
    }

    /// <summary>Shows a selection the view model made itself (after a delete, from a notification).</summary>
    private void SyncListSelection()
    {
        var wanted = ViewModel.SelectedItems;
        var shown = MessageList.SelectedItems.OfType<MessageItemViewModel>().ToList();
        if (shown.Count == wanted.Count && shown.All(wanted.Contains)) return;

        _syncingSelection = true;
        try
        {
            MessageList.SelectedItems.Clear();
            foreach (var item in wanted) MessageList.SelectedItems.Add(item);
        }
        finally
        {
            _syncingSelection = false;
        }
        if (wanted.Count > 0) MessageList.ScrollIntoView(wanted[0]);
    }

    private void OnMessagesDragStarting(object sender, DragItemsStartingEventArgs e)
    {
        _dragged = e.Items.OfType<MessageItemViewModel>().ToList();
        e.Data.RequestedOperation = DataPackageOperation.Move;
        e.Data.SetText(string.Join(Environment.NewLine, _dragged.Select(m => m.Subject)));
    }

    private void OnMessagesDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => _dragged = null;

    private void OnFolderDragOver(object sender, DragEventArgs e)
    {
        if (_dragged is { Count: > 0 } && sender is Panel { DataContext: FolderViewModel folder } row && folder != ViewModel.SelectedFolder)
        {
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = Loc.Format(Strings.Mail_MoveToFolder, folder.DisplayName);
            row.Style = Ui.AppStyle("FolderRowDropTargetStyle");
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private void OnFolderDragLeave(object sender, DragEventArgs e)
    {
        if (sender is Panel row) row.Style = Ui.AppStyle("FolderRowStyle");
    }

    private async void OnFolderDrop(object sender, DragEventArgs e)
    {
        if (sender is not Panel { DataContext: FolderViewModel folder } row || _dragged is not { Count: > 0 } items) return;
        row.Style = Ui.AppStyle("FolderRowStyle");
        _dragged = null;
        await ViewModel.MoveAsync(items, folder);
    }

    private void OnMessageDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.EditDraftCommand.CanExecute(null)) ViewModel.EditDraftCommand.Execute(null);
    }

    private void OnErrorClosed(InfoBar sender, object args) => ViewModel.ErrorMessage = null;

    /// <summary>The open invitation's meeting in the calendar: its day, with the meeting selected.</summary>
    private void OnShowInvitationInCalendar(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Invitation is { } invitation)
            _ = ShellPage.Current?.ShowInCalendarAsync(invitation.CalendarItemId, invitation.CalendarStart);
    }

    private void OnShowRemoteContent(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Current is { } current) current.AllowRemoteContent = true;
    }

    /// <summary>Fills a Move menu (toolbar, several selected) with the folders.</summary>
    private void OnMoveFlyoutOpening(object sender, object e)
    {
        var flyout = (MenuFlyout)sender;
        flyout.Items.Clear();
        foreach (var item in MoveItems()) flyout.Items.Add(item);
    }

    private IEnumerable<MenuFlyoutItem> MoveItems() => ViewModel.Folders
        .Where(folder => folder != ViewModel.SelectedFolder)
        .Select(folder => new MenuFlyoutItem
        {
            Text = new string('\u2003', folder.Depth) + folder.DisplayName,
            Icon = new FontIcon { Glyph = folder.Glyph },
            Command = ViewModel.MoveToCommand,
            CommandParameter = folder,
        });

    /// <summary>Check boxes on the rows (Multiple) or the usual click, Ctrl and Shift selection (Extended).</summary>
    private void OnSelectModeClick(object sender, RoutedEventArgs e) =>
        MessageList.SelectionMode = SelectModeButton.IsChecked == true ? ListViewSelectionMode.Multiple : ListViewSelectionMode.Extended;

    private void OnGoToInboxAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.GoToInboxCommand.Execute(null);
    }

    private void OnRefreshAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.RefreshCommand.CanExecute(null)) ViewModel.RefreshCommand.Execute(null);
    }

    /// <summary>Esc leaves the check box mode; otherwise it goes on to whatever else uses it (search suggestions, flyouts).</summary>
    private void OnEscapeAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (SelectModeButton.IsChecked != true) return;
        args.Handled = true;
        SelectModeButton.IsChecked = false;
        MessageList.SelectionMode = ListViewSelectionMode.Extended;
    }

    /// <summary>
    /// Right click (or the menu key) on a row: what can be done with the selection. A row outside the selection is
    /// selected alone first, as in Outlook and Explorer.
    /// </summary>
    private void OnMessageListContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var source = e.OriginalSource as FrameworkElement;
        var row = source?.DataContext as MessageItemViewModel ?? (source as ListViewItem)?.Content as MessageItemViewModel;
        if (row is null) return;
        e.Handled = true;
        if (!MessageList.SelectedItems.Contains(row))
        {
            MessageList.SelectedItems.Clear();
            MessageList.SelectedItems.Add(row);
        }

        var move = new MenuFlyoutSubItem { Text = Strings.Mail_Move, Icon = new FontIcon { Glyph = "\uE8DE" } };
        foreach (var item in MoveItems()) move.Items.Add(item);
        var menu = new MenuFlyout
        {
            Items =
            {
                new MenuFlyoutItem { Text = Strings.Mail_MarkRead, Icon = new FontIcon { Glyph = "\uE8C3" }, Command = ViewModel.MarkReadCommand },
                new MenuFlyoutItem { Text = Strings.Mail_MarkUnread, Icon = new FontIcon { Glyph = "\uE715" }, Command = ViewModel.MarkUnreadCommand },
                new MenuFlyoutSeparator(),
                move,
                new MenuFlyoutItem { Text = Strings.Common_Delete, Icon = new FontIcon { Glyph = "\uE74D" }, Command = ViewModel.DeleteCommand },
            },
        };
        if (e.TryGetPosition(sender, out var point)) menu.ShowAt(sender, new FlyoutShowOptions { Position = point });
        else menu.ShowAt(source);
    }

    private async void OnAttachmentClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not AttachmentViewModel attachment) return;
        try
        {
            var extension = attachment.Info.IsItemAttachment ? ".eml" : Path.GetExtension(attachment.Name);
            var picker = new FileSavePicker
            {
                SuggestedFileName = attachment.Info.IsItemAttachment ? attachment.Name : Path.GetFileNameWithoutExtension(attachment.Name),
                SuggestedStartLocation = PickerLocationId.Downloads,
            };
            picker.FileTypeChoices.Add(
                extension.Length > 0 ? Loc.Format(Strings.Mail_FileTypeFormat, extension.TrimStart('.').ToUpperInvariant()) : Strings.Mail_FileType,
                [extension.Length > 0 ? extension : ".bin"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var content = await ViewModel.DownloadAttachmentAsync(attachment);
            await File.WriteAllBytesAsync(file.Path, content.Content);
            ViewModel.StatusText = Loc.Format(Strings.Mail_SavedTo, file.Path);
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Mail_AttachmentSaveFailed, ex.Message);
        }
    }
}
