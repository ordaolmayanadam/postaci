using System.ComponentModel;
using System.Globalization;
using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExchangeMail.App.Views;

public sealed partial class CalendarPage : Page
{
    private readonly HtmlViewer _body;
    private CalendarDetailViewModel? _shownDetail;
    private bool _syncingMonthView;
    private GridLength _detailWidth;

    public CalendarPage()
    {
        InitializeComponent();
        _body = new HtmlViewer(BodyView);
        // The month view follows the interface language, like the week grid (Monday in Turkish, Sunday in US English).
        MonthView.FirstDayOfWeek = (Windows.Globalization.DayOfWeek)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

        var preferences = App.Preferences;
        // The month view fills its column; by default the column fits its standard 40 px day cells at the chosen text size.
        Ui.RestoreWidth(SidebarColumn, preferences.CalendarSidebarWidth, 300 * Ui.TextScale + 16);
        Ui.RestoreWidth(DetailColumn, preferences.CalendarDetailPaneWidth);
        Ui.SaveWidthOnResize(SidebarSplitter, SidebarColumn, w => preferences.CalendarSidebarWidth = w);
        Ui.SaveWidthOnResize(DetailSplitter, DetailColumn, w => preferences.CalendarDetailPaneWidth = w);
        _detailWidth = DetailColumn.Width;
        ShowDetailPane(false);

        WeekGrid.EventSelected += (_, entry) => ViewModel.SelectedEvent = entry;
        WeekGrid.EventOpened += (_, entry) =>
        {
            ViewModel.SelectedEvent = entry;
            if (entry.CanEdit) _ = EditWhenLoadedAsync(entry);
        };
        WeekGrid.SlotDoubleTapped += async (_, start) => await CreateEventAsync(start);
        WeekGrid.EventMoved += async (_, move) => await ViewModel.MoveAsync(move.Entry, move.NewStart);
        WeekGrid.EventResized += async (_, resize) => await ViewModel.ResizeAsync(resize.Entry, resize.NewEnd);
        SetUpBusyDays();
    }

    public CalendarViewModel ViewModel { get; private set; } = null!;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not CalendarViewModel vm || vm == ViewModel) return;

        ViewModel = vm;
        ViewModel.ConfirmAsync = (title, message, confirm) => Dialogs.ConfirmAsync(XamlRoot, title, message, confirm);
        ViewModel.AskScopeAsync = (title, message) => Dialogs.AskScopeAsync(XamlRoot, title, message);
        ViewModel.IsBusy = () => WeekGrid.IsInteracting;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.EventsReloaded += (_, _) =>
        {
            ShowGrid();
            RefreshBusyDays();
        };
        ViewModel.EditRequested += async (_, detail) => await EditEventAsync(detail);
        Bindings.Update();
        SyncMonthView();
        ShowDetailPane(ViewModel.SelectedEvent is not null);

        try
        {
            await _body.InitializeAsync();
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = Loc.Format(Strings.Calendar_WebViewFailed, ex.Message);
        }

        await ViewModel.InitializeAsync();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CalendarViewModel.Detail):
                if (_shownDetail is not null) _shownDetail.PropertyChanged -= OnDetailPropertyChanged;
                _shownDetail = ViewModel.Detail;
                if (_shownDetail is not null) _shownDetail.PropertyChanged += OnDetailPropertyChanged;
                _body.Show(_shownDetail?.DisplayHtml);
                break;
            case nameof(CalendarViewModel.AnchorDate):
                SyncMonthView();
                break;
            case nameof(CalendarViewModel.SelectedEvent):
                WeekGrid.Select(ViewModel.SelectedEvent);
                ShowDetailPane(ViewModel.SelectedEvent is not null);
                break;
        }
    }

    /// <summary>The description's pictures arrive after its text.</summary>
    private void OnDetailPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CalendarDetailViewModel.DisplayHtml)) _body.Show(_shownDetail?.DisplayHtml);
    }

    /// <summary>
    /// The details take their column only while an event is selected; otherwise the week grid or the list has the
    /// width. The pane comes back at the width it had (the one saved from the splitter).
    /// </summary>
    private void ShowDetailPane(bool show)
    {
        if (show == (DetailPane.Visibility == Visibility.Visible)) return;
        if (!show && DetailColumn.Width.Value > 0) _detailWidth = DetailColumn.Width;
        DetailPane.Visibility = DetailSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DetailColumn.MinWidth = show ? 280 : 0;
        DetailColumn.Width = show ? _detailWidth : new GridLength(0);
    }

    private void OnCloseDetail(object sender, RoutedEventArgs e) => ViewModel.SelectedEvent = null;

    private void ShowGrid()
    {
        if (!ViewModel.IsGridMode) return;
        WeekGrid.Show(ViewModel.GetRange().Start, ViewModel.DayCount, ViewModel.Events.ToList(), ViewModel.SelectedEvent);
    }

    private void SyncMonthView()
    {
        _syncingMonthView = true;
        try
        {
            var date = new DateTimeOffset(ViewModel.AnchorDate);
            MonthView.SelectedDates.Clear();
            MonthView.SelectedDates.Add(date);
            MonthView.SetDisplayDate(date);
        }
        finally
        {
            _syncingMonthView = false;
        }
    }

    private void OnSelectedDatesChanged(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
    {
        if (_syncingMonthView || args.AddedDates.Count == 0) return;
        ViewModel.AnchorDate = args.AddedDates[0].Date;
    }

    private async void OnNewEvent(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var day = ViewModel.AnchorDate.Date;
        await CreateEventAsync(day == DateTime.Today ? DateTime.Now : day.AddHours(9));
    }

    private async Task CreateEventAsync(DateTime start)
    {
        var dialog = new AppointmentDialog(start, ViewModel) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Result is { } appointment)
            await ViewModel.CreateAsync(appointment);
    }

    private async Task EditEventAsync(CalendarDetailViewModel detail)
    {
        var dialog = AppointmentDialog.ForEdit(detail, ViewModel);
        dialog.XamlRoot = XamlRoot;
        dialog.RequestedTheme = ActualTheme;
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Result is { } changes)
            await ViewModel.UpdateAsync(detail, changes, dialog.BodyChanged, dialog.AttendeesChanged);
    }

    /// <summary>Double-clicking a block selects it; the editor opens once its details have loaded.</summary>
    private async Task EditWhenLoadedAsync(CalendarEntryViewModel entry)
    {
        for (var i = 0; i < 50; i++)
        {
            if (ViewModel.SelectedEvent != entry) return;
            if (ViewModel.Detail?.Event.ItemId.Id == entry.Event.ItemId.Id && !ViewModel.IsLoadingDetail)
            {
                if (ViewModel.EditCommand.CanExecute(null)) ViewModel.EditCommand.Execute(null);
                return;
            }
            await Task.Delay(100);
        }
    }

    /// <summary>Opens the meeting in its app (Teams, Zoom, ...) or the browser.</summary>
    private void OnJoinMeeting(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (ViewModel.Detail?.JoinUrl is { } url) _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url));
    }

    /// <summary>A file of the invitation: saved where the user picks, like a message attachment.</summary>
    private async void OnInvitationAttachmentClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ExchangeMail.Core.Models.AttachmentInfo attachment) return;
        try
        {
            var extension = Path.GetExtension(attachment.Name);
            var picker = new Windows.Storage.Pickers.FileSavePicker
            {
                SuggestedFileName = Path.GetFileNameWithoutExtension(attachment.Name),
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads,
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

    private void OnErrorClosed(InfoBar sender, object args) => ViewModel.ErrorMessage = null;

    /// <summary>
    /// F6 (Shift+F6 back): the month, the events (the agenda's selected one, or the week's first) and the open
    /// event's details in turn; the details are skipped while none is open.
    /// </summary>
    private void OnPaneAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Ui.FocusNextPane(XamlRoot, sender,
            (MonthPane, () => MonthView),
            (AgendaPane, () => (ViewModel.IsListMode && AgendaList.Items.Count > 0 ? AgendaList : null)
                ?? (ViewModel.IsGridMode ? FocusManager.FindFirstFocusableElement(WeekGrid) : null)
                ?? FocusManager.FindFirstFocusableElement(AgendaPane)),
            (DetailPane, () => FocusManager.FindFirstFocusableElement(DetailPane)));
    }
}
