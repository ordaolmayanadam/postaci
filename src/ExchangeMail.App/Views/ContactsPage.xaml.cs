using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExchangeMail.App.Views;

public sealed partial class ContactsPage : Page
{
    public ContactsPage()
    {
        InitializeComponent();

        var preferences = App.Preferences;
        Ui.RestoreWidth(ListColumn, preferences.ContactsListPaneWidth);
        Ui.SaveWidthOnResize(ListSplitter, ListColumn, w => preferences.ContactsListPaneWidth = w);
    }

    public ContactsViewModel ViewModel { get; private set; } = null!;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not ContactsViewModel vm || vm == ViewModel) return;

        ViewModel = vm;
        ViewModel.EditRequested += async (_, contact) =>
        {
            var dialog = new ContactDialog(contact.Contact) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Result is { } changes)
                await ViewModel.UpdateAsync(contact, changes);
        };
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(ContactsViewModel.Selected)) return;
            ShowDirectoryInfo();
            // One selected from code (a contact brought back by Undo) is shown in the list; a clicked one already is.
            if (ViewModel.Selected is { } selected) ContactList.ScrollIntoView(selected);
        };
        Bindings.Update();
        await ViewModel.InitializeAsync();
    }

    /// <summary>
    /// What the company directory adds to the selected contact, as on a person card: today's status, the automatic
    /// reply, the manager chain and direct reports, or a list's members. A name there opens that person here.
    /// </summary>
    private void ShowDirectoryInfo()
    {
        DirectoryInfo.Content = null;
        _ = ShowPhotoAsync(HeaderPicture, ViewModel.Selected);
        if (ViewModel.Selected is not { HasEmail: true } selected) return;
        var card = new PersonCardViewModel(ViewModel.Client, ViewModel.AccountEmail)
        {
            MailFolders = [ExchangeMail.Core.Ews.EwsClient.InboxFolder],
            LooksInContacts = false, // the page shows the contact itself
        };
        DirectoryInfo.Content = new Controls.PersonCard(card, ElementTheme.Default, compose: null, embedded: true,
            open: person => _ = ViewModel.ShowPersonAsync(person),
            openMail: (person, message) => _ = ShellPage.Current?.ShowMessagesFromAsync(person, message?.ItemId.Id));
        _ = card.LoadAsync(new ExchangeMail.Core.Models.MailboxAddress(selected.DisplayName, selected.Email!));
    }

    /// <summary>A contact row came into view or got another contact: its directory photo.</summary>
    private void OnContactContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not ContactItemViewModel contact) return;
        if (args.ItemContainer.ContentTemplateRoot is Grid row && row.FindName("Avatar") is PersonPicture avatar)
            _ = ShowPhotoAsync(avatar, contact);
    }

    /// <summary>
    /// The contact's directory photo in <paramref name="picture"/> (the initials stay without one). The picture's tag
    /// says which contact it is set up for: rows are recycled while a photo is on its way.
    /// </summary>
    private async Task ShowPhotoAsync(PersonPicture picture, ContactItemViewModel? contact)
    {
        picture.Tag = contact;
        picture.ProfilePicture = null;
        if (contact?.PhotoAddress is not { } address || !ViewModel.ShowPhotos) return;
        if (PhotoImages.TryGet(address, out var known))
        {
            picture.ProfilePicture = known;
            return;
        }
        var photo = await PhotoImages.GetAsync(address, a => ViewModel.GetPhotoAsync(a));
        if (picture.Tag == contact) picture.ProfilePicture = photo;
    }

    private void OnCopyAddress(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected?.Email is { } email) CopyFeedback.CopyAddress(CopyAddressButton, CopyAddressIcon, email);
    }

    private async void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ViewModel.SearchText = args.QueryText;
        await ViewModel.SearchCommand.ExecuteAsync(null);
    }

    private async void OnNewContact(object sender, RoutedEventArgs e)
    {
        var dialog = new ContactDialog { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.Result is { } contact)
        {
            ViewModel.SourceIndex = 0;
            await ViewModel.CreateAsync(contact);
        }
    }

    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        // Also raised while the page is built, before it has a view model.
        if (ViewModel is { } vm && sender is CommunityToolkit.WinUI.Controls.Segmented { SelectedIndex: >= 0 and var index }) vm.SourceIndex = index;
    }

    private void OnErrorClosed(InfoBar sender, object args) => ViewModel.ErrorMessage = null;

    /// <summary>F6 (Shift+F6 back): the list (its selected contact) and the contact's actions and card in turn.</summary>
    private void OnPaneAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Ui.FocusNextPane(XamlRoot, sender,
            (ListPane, () => ContactList.Items.Count > 0 ? ContactList : FocusManager.FindFirstFocusableElement(ListPane)),
            (DetailPane, () => FocusManager.FindFirstFocusableElement(DetailPane)));
    }
}
