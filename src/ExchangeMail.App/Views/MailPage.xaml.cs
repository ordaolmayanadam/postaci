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
        // The icon-only toolbar buttons name themselves and their shortcut on hover.
        ToolTipService.SetToolTip(DeleteButton, $"{Strings.Common_Delete} (Ctrl+D)");
        ToolTipService.SetToolTip(MoveButton, $"{Strings.Mail_Move} (Ctrl+Shift+V)");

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
        var showPreview = !preferences.CompactMessageList && item.HasPreview;
        if (row.FindName("PreviewArea") is FrameworkElement preview)
            preview.Visibility = showPreview || item.HasResultFolder ? Visibility.Visible : Visibility.Collapsed;
        // A search result's folder shows also in the compact list, without the preview.
        if (row.FindName("PreviewText") is FrameworkElement previewText && item.HasResultFolder)
            previewText.Visibility = showPreview ? Visibility.Visible : Visibility.Collapsed;
        PlaceRowIcons(row, item, showPreview || item.HasResultFolder);
        MarkSearchedWords(row, item);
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
        if (PhotoImages.TryGet(address, out var photo))
        {
            avatar.ProfilePicture = photo;
            return;
        }
        photo = await PhotoImages.GetAsync(address, ViewModel.GetPhotoAsync);
        // The row may show another message by now (scrolling recycles rows).
        if (avatar.Tag == item) avatar.ProfilePicture = photo;
    }

    /// <summary>
    /// Puts a row's icons at the right end of its second line, the subject or else the preview (which then leaves
    /// them room), or by the time when the row has no second line. Rows are recycled, so this is set every time.
    /// </summary>
    private static void PlaceRowIcons(Grid row, MessageItemViewModel item, bool previewShown)
    {
        if (row.FindName("SecondLineIcons") is not FrameworkElement second
            || row.FindName("SenderLineIcons") is not FrameworkElement sender
            || row.FindName("PreviewArea") is not FrameworkElement preview) return;
        var onSecondLine = item.ShowSubject || previewShown;
        second.Visibility = onSecondLine ? Visibility.Visible : Visibility.Collapsed;
        sender.Visibility = onSecondLine ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(second, item.ShowSubject ? 1 : 2);
        Grid.SetColumnSpan(preview, item.ShowSubject ? 2 : 1);
    }

    /// <summary>
    /// Marks the words searched for in a row's sender, subject and preview with a light yellow (dark yellow in the dark
    /// theme, with white text: 8:1). Rows are recycled, so the marks are set (or cleared) every time.
    /// </summary>
    private void MarkSearchedWords(Grid row, MessageItemViewModel item)
    {
        var terms = ViewModel.HighlightTerms;
        Mark("SenderText", item.Sender);
        Mark("SubjectText", item.Subject);
        Mark("PreviewText", item.Preview);

        void Mark(string name, string text)
        {
            if (row.FindName(name) is TextBlock block) SearchMarks.Apply(block, SearchQuery.HighlightRanges(text, terms));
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
        // On the row itself, so the keyboard (Shift+F10, the menu key) opens it too.
        style.Setters.Add(new Setter(ContextFlyoutProperty, FolderMenu));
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
        ViewModel.ConfirmAsync = (title, message, confirm) => Dialogs.ConfirmAsync(XamlRoot, title, message, confirm);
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

    /// <summary>
    /// The placeholder rows pulse only while they are shown, and only with Windows' animation effects on (off, they
    /// stay still at full opacity: the storyboard is stopped).
    /// </summary>
    private void UpdateListSkeleton()
    {
        var pulse = (Storyboard)ListSkeleton.Resources["SkeletonPulse"];
        if (ViewModel.ShowListSkeleton && Ui.AnimationsEnabled) pulse.Begin();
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
        if (e.PropertyName == nameof(MainViewModel.IsLoadingMessage))
        {
            _ = ShowLoadingRingAsync();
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
        _body.ShowNew(_shownDetail?.DisplayHtml);
        ShowAddresses(_shownDetail?.Detail);
    }

    private int _loadingShown;

    /// <summary>
    /// The loading ring over the reading pane, only once a message takes longer than a moment: a quick one shows
    /// without the ring flashing up and away.
    /// </summary>
    private async Task ShowLoadingRingAsync()
    {
        var version = ++_loadingShown;
        if (!ViewModel.IsLoadingMessage)
        {
            MessageLoadingRing.IsActive = false;
            return;
        }
        await Task.Delay(300);
        if (version == _loadingShown) MessageLoadingRing.IsActive = ViewModel.IsLoadingMessage;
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

    /// <summary>Fills a Move flyout (toolbar, several selected) with a fresh folder list for the selection.</summary>
    private void OnMoveFlyoutOpening(object sender, object e)
    {
        var flyout = (Flyout)sender;
        flyout.Content = MovePicker(flyout);
    }

    private void OnMoveFlyoutOpened(object sender, object e)
    {
        if (((Flyout)sender).Content is MoveFolderPicker picker) picker.FocusFilter();
    }

    /// <summary>
    /// The folders the selection can go to: all but the open folder (a search in all folders shows mail of any folder,
    /// so then all of them; mail already in the chosen one stays).
    /// </summary>
    private MoveFolderPicker MovePicker(FlyoutBase flyout)
    {
        var except = ViewModel.SelectedItems.Any(i => i.HasResultFolder) ? null : ViewModel.SelectedFolder;
        var picker = new MoveFolderPicker(MoveTargets.All(ViewModel.Folders, except), App.Preferences.RecentMoveFolders);
        picker.Chosen += (_, folder) =>
        {
            flyout.Hide();
            if (ViewModel.MoveToCommand.CanExecute(folder)) ViewModel.MoveToCommand.Execute(folder);
        };
        return picker;
    }

    /// <summary>The Move list beside a row (from its context menu).</summary>
    private void ShowMovePicker(FrameworkElement target)
    {
        var flyout = new Flyout { FlyoutPresenterStyle = (Style)Resources["FolderPickerPresenterStyle"], Placement = FlyoutPlacementMode.RightEdgeAlignedTop };
        var picker = MovePicker(flyout);
        flyout.Content = picker;
        flyout.Opened += (_, _) => picker.FocusFilter();
        flyout.ShowAt(target);
    }

    /// <summary>Ctrl+Z undoes the last move or delete while it is offered; in a text box it is left to the box.</summary>
    private void OnUndoAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!ViewModel.HasUndo || FocusManager.GetFocusedElement(XamlRoot) is TextBox or RichEditBox or PasswordBox) return;
        args.Handled = true;
        ViewModel.UndoCommand.Execute(null);
    }

    /// <summary>Check boxes on the rows (Multiple) or the usual click, Ctrl and Shift selection (Extended).</summary>
    private void OnSelectModeClick(object sender, RoutedEventArgs e) =>
        MessageList.SelectionMode = SelectModeButton.IsChecked == true ? ListViewSelectionMode.Multiple : ListViewSelectionMode.Extended;

    private void OnGoToInboxAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.GoToInboxCommand.Execute(null);
    }

    /// <summary>
    /// F6 (Shift+F6 back): focus goes to the next of the folders, the message list and the reading pane, skipping one
    /// with nothing to focus (the reading pane with no message open). From outside the three it starts at either end.
    /// </summary>
    private async void OnPaneAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        FrameworkElement[] panes = [FolderPane, ListPane, ReadingPane];
        var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        var step = sender.Modifiers.HasFlag(VirtualKeyModifiers.Shift) ? -1 : 1;
        var index = Array.FindIndex(panes, pane => Ui.IsWithin(focused, pane));
        if (index < 0) index = step > 0 ? -1 : panes.Length;
        for (var tried = 0; tried < panes.Length; tried++)
        {
            index = (index + step + panes.Length) % panes.Length;
            // The lists take focus themselves (their selected row); in the reading pane, its first control.
            DependencyObject? target = index switch
            {
                0 => FolderList,
                1 => MessageList,
                _ => FocusManager.FindFirstFocusableElement(ReadingPane),
            };
            if (target is not null && (await FocusManager.TryFocusAsync(target, FocusState.Keyboard)).Succeeded) return;
        }
    }

    private void OnRefreshAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.RefreshCommand.CanExecute(null)) ViewModel.RefreshCommand.Execute(null);
    }

    /// <summary>
    /// Esc leaves the check box mode, else ends a search; otherwise it goes on to whatever else uses it (flyouts).
    /// </summary>
    private void OnEscapeAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (SelectModeButton.IsChecked == true)
        {
            args.Handled = true;
            SelectModeButton.IsChecked = false;
            MessageList.SelectionMode = ListViewSelectionMode.Extended;
        }
        else if (ViewModel.IsSearchActive)
        {
            args.Handled = true;
            ViewModel.ClearSearchCommand.Execute(null);
        }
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

        var anchor = MessageList.ContainerFromItem(row) as FrameworkElement ?? source!;
        var move = new MenuFlyoutItem { Text = Strings.Mail_MoveEllipsis, Icon = new FontIcon { Glyph = "\uE8DE" } };
        // Once the menu has closed: one light-dismiss flyout opening while another closes can be dismissed with it.
        move.Click += (_, _) => DispatcherQueue.TryEnqueue(() => ShowMovePicker(anchor));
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

    private void OnMarkReadAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.MarkReadCommand.CanExecute(null)) ViewModel.MarkReadCommand.Execute(null);
    }

    private void OnMarkUnreadAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.MarkUnreadCommand.CanExecute(null)) ViewModel.MarkUnreadCommand.Execute(null);
    }

    /// <summary>
    /// Prints the open message through the print dialog (which also saves as PDF), with the header only printing
    /// shows. A conversation prints its open messages. Messages shown dark are shown light first, so the paper gets
    /// their own colors; "Light background" stays on for this message.
    /// </summary>
    private async void OnPrintClick(object sender, RoutedEventArgs e)
    {
        if (_shownDetail is null) return;
        if (_body.IsDark && !_body.ForceLight)
        {
            LightBackgroundButton.IsChecked = true;
            _body.ForceLight = true;
        }
        await _body.PrintAsync();
    }

    private void OnAttachmentClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AttachmentViewModel attachment) _ = OpenAttachmentAsync(attachment);
    }

    private void OnOpenAttachmentClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is AttachmentViewModel attachment) _ = OpenAttachmentAsync(attachment);
    }

    private void OnSaveAttachmentClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is AttachmentViewModel attachment) _ = SaveAttachmentAsync(attachment);
    }

    /// <summary>The arrow on an attachment opens the card's own menu (the one a right click opens).</summary>
    private void OnAttachmentMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Parent: FrameworkElement { ContextFlyout: { } menu } } button)
            menu.ShowAt(button, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
    }

    /// <summary>The file name an attachment is saved or opened as: a message attached to one is an .eml file.</summary>
    private static string AttachmentFileName(AttachmentViewModel attachment)
    {
        var name = string.Concat(attachment.Name.Split(Path.GetInvalidFileNameChars())).Trim();
        if (name.Length == 0) name = Strings.Mail_FileType;
        return attachment.Info.IsItemAttachment && !name.EndsWith(".eml", StringComparison.OrdinalIgnoreCase) ? name + ".eml" : name;
    }

    /// <summary>
    /// Opens an attachment in its app from a copy in the app's temporary folder (emptied when Postacı starts again).
    /// Windows does not start programs and scripts this way (.exe, .js, .msi…): such a file is offered for saving instead.
    /// </summary>
    private async Task OpenAttachmentAsync(AttachmentViewModel attachment)
    {
        try
        {
            var content = await ViewModel.DownloadAttachmentAsync(attachment);
            var folder = Path.Combine(HtmlViewer.TempRoot, "Attachments", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, AttachmentFileName(attachment));
            await WriteAttachmentAsync(path, content.Content);
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            if (!await Launcher.LaunchFileAsync(file, new LauncherOptions { DisplayApplicationPicker = false }))
                await SaveAttachmentAsync(attachment);
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Mail_AttachmentOpenFailed, ex.Message);
        }
    }

    /// <summary>Saves every attachment into a folder the user picks; a name already there gets a number.</summary>
    private async void OnSaveAllAttachmentsClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Current is not { } detail) return;
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;

            foreach (var attachment in detail.Attachments)
            {
                var content = await ViewModel.DownloadAttachmentAsync(attachment);
                await WriteAttachmentAsync(FreePath(folder.Path, AttachmentFileName(attachment)), content.Content);
            }
            ViewModel.StatusText = Loc.Format(Strings.Mail_SavedAllTo, detail.Attachments.Count, folder.Path);
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Mail_AttachmentSaveFailed, ex.Message);
        }
    }

    /// <summary>A path in <paramref name="folder"/> for <paramref name="name"/> that no file has: "ad (2).pdf" when taken.</summary>
    private static string FreePath(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
        return path;
    }

    /// <summary>
    /// Writes an attachment with the mark of the web (as a browser does with a download): Office then opens it in
    /// Protected View and Windows warns before running it, as with an attachment saved from Outlook.
    /// </summary>
    private static async Task WriteAttachmentAsync(string path, byte[] content)
    {
        await File.WriteAllBytesAsync(path, content);
        try
        {
            await File.WriteAllTextAsync(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // A drive without alternate streams (FAT, some network shares) keeps the file unmarked.
        }
    }

    private async Task SaveAttachmentAsync(AttachmentViewModel attachment)
    {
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
            await WriteAttachmentAsync(file.Path, content.Content);
            ViewModel.StatusText = Loc.Format(Strings.Mail_SavedTo, file.Path);
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Mail_AttachmentSaveFailed, ex.Message);
        }
    }
}
