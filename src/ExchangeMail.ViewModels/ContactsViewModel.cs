using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

public sealed partial class ContactsViewModel : ObservableObject
{
    private const int PageSize = 100;

    private readonly MailSession _session;
    private CancellationTokenSource? _loadCts;
    private int _nextOffset;
    private bool _initialized;

    public ContactsViewModel(MailSession session)
    {
        _session = session;
        Contacts.CollectionChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            UpdateGroups(e);
        };
    }

    /// <summary>For the directory details of the selected contact (see PersonCardViewModel).</summary>
    public Core.Ews.EwsClient Client => _session.Client;
    public string AccountEmail => _session.Account.Email;

    /// <summary>A person's company directory photo, or null; looked up once per session (shared with the message list).</summary>
    public Task<byte[]?> GetPhotoAsync(string? address) => _session.Photos.GetAsync(address);

    /// <summary>Whether the list shows the directory photos (the message list's setting).</summary>
    public bool ShowPhotos => _session.Preferences.ShowSenderPhotos;

    public ObservableCollection<ContactItemViewModel> Contacts { get; } = [];

    /// <summary>
    /// <see cref="Contacts"/> as the list shows them: your contacts under their first letters (as in Windows' People),
    /// search results and the directory in one group without a heading.
    /// </summary>
    public ObservableCollection<ContactGroup> Groups { get; } = [];

    // Set as a list loads: whether its contacts go under letters.
    private bool _byLetter = true;

    private string GroupKey(ContactItemViewModel c) => _byLetter ? c.Letter : "";

    private void UpdateGroups(NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is NotifyCollectionChangedAction.Reset or NotifyCollectionChangedAction.Move)
        {
            Groups.Clear();
            foreach (var c in Contacts) Place(c);
            return;
        }
        foreach (var c in e.OldItems?.OfType<ContactItemViewModel>() ?? [])
        {
            if (Groups.FirstOrDefault(g => g.Contains(c)) is not { } group) continue;
            group.Remove(c);
            if (group.Count == 0) Groups.Remove(group);
        }
        foreach (var c in e.NewItems?.OfType<ContactItemViewModel>() ?? []) Place(c);
    }

    /// <summary>Puts a contact in its group, in the list's order; a new group goes in alphabetical order.</summary>
    private void Place(ContactItemViewModel contact)
    {
        var key = GroupKey(contact);
        var group = Groups.FirstOrDefault(g => g.Key == key);
        if (group is null)
        {
            group = new ContactGroup(key);
            var at = 0;
            while (at < Groups.Count && string.Compare(Groups[at].Key, key, StringComparison.CurrentCultureIgnoreCase) < 0) at++;
            Groups.Insert(at, group);
        }
        var index = Contacts.IndexOf(contact);
        var before = Contacts.Take(Math.Max(index, 0)).Count(c => GroupKey(c) == key && group.Contains(c));
        group.Insert(Math.Min(before, group.Count), contact);
    }

    /// <summary>0 = personal Contacts folder, 1 = company directory (GAL).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirectory), nameof(EmptyText), nameof(SearchPlaceholder))]
    private int _sourceIndex;

    public bool IsDirectory => SourceIndex == 1;

    public string SearchPlaceholder => IsDirectory ? Strings.Contacts_SearchDirectoryPlaceholder : Strings.Contacts_SearchMinePlaceholder;

    [ObservableProperty] private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(SendMailCommand), nameof(SendFileCommand), nameof(ScheduleCommand), nameof(AddToContactsCommand), nameof(EditCommand))]
    private ContactItemViewModel? _selected;

    public bool HasSelection => Selected is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    private bool _hasMore;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoading;

    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string _statusText = "";

    public bool IsEmpty => Contacts.Count == 0 && !IsLoading;

    public string EmptyText => IsDirectory && string.IsNullOrWhiteSpace(SearchText)
        ? Strings.Contacts_DirectoryHint
        : Strings.Contacts_NoneFound;

    public event EventHandler<ComposeViewModel>? ComposeRequested;

    /// <summary>"Send file" for the selected person: the view picks the files and opens a new message.</summary>
    public event EventHandler<MailboxAddress>? SendFileRequested;

    /// <summary>"Meeting" with the selected person: the view opens the new event dialog with them invited.</summary>
    public event EventHandler<MailboxAddress>? ScheduleRequested;

    /// <summary>Raised by the Edit command; the view shows the editor and calls <see cref="UpdateAsync"/>.</summary>
    public event EventHandler<ContactItemViewModel>? EditRequested;

    public Task InitializeAsync()
    {
        if (_initialized) return Task.CompletedTask;
        _initialized = true;
        return LoadAsync(reset: true);
    }

    // Set while ShowPersonAsync switches to the directory and loads it itself.
    private bool _switchingSource;

    partial void OnSourceIndexChanged(int value)
    {
        Selected = null;
        if (!_switchingSource) _ = LoadAsync(reset: true);
    }

    /// <summary>
    /// Shows a person (a name in a contact's organization chain or members): selected in the list when there, else
    /// looked up in the company directory by address.
    /// </summary>
    public async Task ShowPersonAsync(MailboxAddress person)
    {
        bool Same(ContactItemViewModel c) => string.Equals(c.Email, person.Address, StringComparison.OrdinalIgnoreCase);
        if (Contacts.FirstOrDefault(Same) is { } listed)
        {
            Selected = listed;
            return;
        }
        _settingSearch = true;
        try
        {
            SearchText = person.Address; // looked up below, not as typed
        }
        finally
        {
            _settingSearch = false;
        }
        _switchingSource = true;
        try
        {
            SourceIndex = 1;
        }
        finally
        {
            _switchingSource = false;
        }
        await LoadAsync(reset: true);
        Selected = Contacts.FirstOrDefault(Same) ?? Contacts.FirstOrDefault();
    }

    // Set while code, not typing, changes the search text.
    private bool _settingSearch;
    private CancellationTokenSource? _typingCts;

    /// <summary>How long typing in the directory search must pause before it searches.</summary>
    public TimeSpan TypingPause { get; set; } = TimeSpan.FromMilliseconds(400);

    /// <summary>The fewest letters the directory is searched for as you type (Enter searches for fewer too).</summary>
    public const int MinTypedLetters = 3;

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(EmptyText));
        if (!IsDirectory || _settingSearch) return;
        // The directory is searched as you type, once the typing pauses; an emptied box empties the list.
        _typingCts?.Cancel();
        var cts = _typingCts = new CancellationTokenSource();
        _ = SearchWhenTypingPausesAsync(value.Trim(), cts.Token);
    }

    private async Task SearchWhenTypingPausesAsync(string text, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TypingPause, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (text.Length == 0)
        {
            _loadCts?.Cancel();
            Selected = null;
            Contacts.Clear();
            StatusText = "";
        }
        else if (text.Length >= MinTypedLetters) await LoadAsync(reset: true);
    }

    private async Task LoadAsync(bool reset)
    {
        _loadCts?.Cancel();
        _typingCts?.Cancel(); // Enter, or a list switch, searches now
        var cts = _loadCts = new CancellationTokenSource();
        IsLoading = true;
        ErrorMessage = null;
        var byLetter = !IsDirectory && string.IsNullOrWhiteSpace(SearchText);
        try
        {
            IReadOnlyList<ContactInfo> items;
            if (IsDirectory)
            {
                items = await _session.Client.SearchDirectoryAsync(SearchText, cts.Token);
                HasMore = false;
                StatusText = items.Count >= 100 ? Strings.Contacts_First100
                    : items.Count > 0 ? Loc.Count(items.Count, Strings.Common_ResultCount_One, Strings.Common_ResultCount) : "";
            }
            else
            {
                var page = await _session.Client.FindContactsAsync(reset ? 0 : _nextOffset, PageSize, SearchText, cts.Token);
                items = page.Items;
                _nextOffset = page.NextOffset;
                HasMore = !page.IsLastPage;
                StatusText = Loc.Count(page.TotalCount, Strings.Contacts_Count_One, Strings.Contacts_Count);
            }
            if (cts.IsCancellationRequested) return;

            if (reset)
            {
                Selected = null;
                _byLetter = byLetter;
                Contacts.Clear();
            }
            foreach (var c in items) Contacts.Add(new ContactItemViewModel(c));
        }
        catch (OperationCanceledException)
        {
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Contacts_LoadFailed, ex.Message);
        }
        finally
        {
            if (_loadCts == cts) IsLoading = false;
        }
    }

    [RelayCommand]
    private Task SearchAsync() => LoadAsync(reset: true);

    private bool CanLoadMore() => HasMore && !IsLoading;

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    private Task LoadMoreAsync() => LoadAsync(reset: false);

    private bool CanSendMail() => Selected?.HasEmail == true;

    [RelayCommand(CanExecute = nameof(CanSendMail))]
    private void SendMail()
    {
        if (Selected is not { } contact) return;
        var compose = new ComposeViewModel(_session, ComposeMode.New, null)
        {
            To = new MailboxAddress(contact.DisplayName, contact.Email!).ToString() + "; ",
        };
        ComposeRequested?.Invoke(this, compose);
    }

    [RelayCommand(CanExecute = nameof(CanSendMail))]
    private void SendFile()
    {
        if (Selected is { } contact) SendFileRequested?.Invoke(this, new MailboxAddress(contact.DisplayName, contact.Email!));
    }

    [RelayCommand(CanExecute = nameof(CanSendMail))]
    private void Schedule()
    {
        if (Selected is { } contact) ScheduleRequested?.Invoke(this, new MailboxAddress(contact.DisplayName, contact.Email!));
    }

    private bool CanDelete() => Selected is { IsDirectoryEntry: false };

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (Selected is not { Contact.ItemId: { } id } contact) return;
        // No question: to Deleted Items, with Undo offered (a move gives the contact the id Undo moves back).
        try
        {
            var moved = await _session.Client.MoveItemsToAsync([id], "deleteditems");
            Contacts.Remove(contact);
            Selected = null;
            if (moved.FirstOrDefault() is { } deleted)
                Undo.Offer(Loc.Format(Strings.Mail_UndoDeleted, contact.DisplayName), () => RestoreAsync(deleted));
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Contacts_DeleteFailed, ex.Message);
        }
    }

    /// <summary>"Undo" after a delete.</summary>
    public UndoOffer Undo { get; } = new();

    /// <summary>Moves a deleted contact back to Contacts and shows it selected again.</summary>
    private async Task RestoreAsync(EwsItemId deleted)
    {
        try
        {
            var back = (await _session.Client.MoveItemsToAsync([deleted], "contacts")).FirstOrDefault();
            if (IsDirectory) return;
            await LoadAsync(reset: true);
            if (back is not null && Contacts.FirstOrDefault(c => c.Contact.ItemId?.Id == back.Id) is { } restored) Selected = restored;
        }
        catch (EwsException ex)
        {
            ErrorMessage = ex.Message; // as the mail list's Undo
        }
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Edit()
    {
        if (Selected is { } contact) EditRequested?.Invoke(this, contact);
    }

    public async Task<bool> UpdateAsync(ContactItemViewModel contact, NewContact changes)
    {
        if (contact.Contact.ItemId is not { } id) return false;
        try
        {
            await _session.Client.UpdateContactAsync(id, changes);
            var selectedId = id.Id;
            await LoadAsync(reset: true);
            Selected = Contacts.FirstOrDefault(c => c.Contact.ItemId?.Id == selectedId);
            StatusText = Strings.Contacts_Updated;
            return true;
        }
        catch (Exception ex) when (ex is EwsException or ArgumentException)
        {
            ErrorMessage = Loc.Format(Strings.Contacts_UpdateFailed, ex.Message);
            return false;
        }
    }

    private bool CanAddToContacts() => Selected is { IsDirectoryEntry: true, HasEmail: true };

    /// <summary>Copies a directory entry into the personal Contacts folder.</summary>
    [RelayCommand(CanExecute = nameof(CanAddToContacts))]
    private async Task AddToContactsAsync()
    {
        if (Selected is not { } c) return;
        var parts = c.DisplayName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var created = await CreateAsync(new NewContact
        {
            GivenName = parts.ElementAtOrDefault(0) ?? "",
            Surname = parts.ElementAtOrDefault(1) ?? "",
            Email = c.Email ?? "",
            Company = c.Contact.Company ?? "",
            JobTitle = c.Contact.JobTitle ?? "",
            Department = c.Contact.Department ?? "",
            BusinessPhone = c.Contact.BusinessPhone ?? "",
            MobilePhone = c.Contact.MobilePhone ?? "",
        }, reload: false);
        if (created) StatusText = Loc.Format(Strings.Contacts_AddedFormat, c.DisplayName);
    }

    /// <summary>Creates a personal contact from the editor dialog.</summary>
    public async Task<bool> CreateAsync(NewContact contact, bool reload = true)
    {
        try
        {
            await _session.Client.CreateContactAsync(contact);
            if (reload && !IsDirectory) await LoadAsync(reset: true);
            return true;
        }
        catch (Exception ex) when (ex is EwsException or ArgumentException)
        {
            ErrorMessage = Loc.Format(Strings.Contacts_SaveFailed, ex.Message);
            return false;
        }
    }
}

/// <summary>Contacts under one heading: a first letter ("#" for names that start otherwise), or none.</summary>
public sealed class ContactGroup(string key) : ObservableCollection<ContactItemViewModel>
{
    public string Key { get; } = key;
    public bool HasKey => Key.Length > 0;
    public override string ToString() => Key;
}

public sealed class ContactItemViewModel(ContactInfo contact)
{
    public ContactInfo Contact { get; } = contact;
    public string DisplayName => string.IsNullOrWhiteSpace(Contact.DisplayName) ? Contact.Email ?? Strings.Contacts_Unnamed : Contact.DisplayName;

    /// <summary>The heading the contact goes under: its name's first letter, in capitals; "#" for a digit or sign.</summary>
    public string Letter => DisplayName.TrimStart() is { Length: > 0 } name && char.IsLetter(name[0])
        ? name[..1].ToUpper(System.Globalization.CultureInfo.CurrentCulture)
        : "#";

    /// <summary>The address whose directory photo the contact shows.</summary>
    public string? PhotoAddress => HasEmail && !IsGroup ? Contact.Email : null;
    public string? Email => Contact.Email;
    public string AccessibleName => AccessibleText.Join(DisplayName, ListSecondLine);
    public override string ToString() => AccessibleName;
    public bool HasEmail => !string.IsNullOrWhiteSpace(Contact.Email);

    /// <summary>What picks the initials color: the address, else the name.</summary>
    public string AvatarKey => HasEmail ? Contact.Email! : DisplayName;
    public bool IsDirectoryEntry => Contact.IsDirectoryEntry;

    /// <summary>A distribution list: drawn with the group picture instead of initials.</summary>
    public bool IsGroup => Contact.IsDistributionList;

    /// <summary>
    /// The list's second line: who the person is (title and company; in the company directory, where everyone has the
    /// same company, title and department), else the address. Addresses look alike and are on the card anyway.
    /// </summary>
    public string ListSecondLine
    {
        get
        {
            if (Contact.IsDistributionList) return Strings.Contacts_DistributionList;
            var place = IsDirectoryEntry && !string.IsNullOrWhiteSpace(Contact.Department) ? Contact.Department : Contact.Company;
            var who = ContactText.Organization(Contact.JobTitle, place);
            return who.Length > 0 ? who : Email ?? "";
        }
    }

    public string BusinessPhone => Contact.BusinessPhone ?? "";
    public string MobilePhone => Contact.MobilePhone ?? "";
    public bool HasBusinessPhone => !string.IsNullOrWhiteSpace(Contact.BusinessPhone);
    public bool HasMobilePhone => !string.IsNullOrWhiteSpace(Contact.MobilePhone);
    /// <summary>tel: links: a click hands the number to Windows' calling app.</summary>
    public Uri? BusinessPhoneUri => ContactText.PhoneUri(Contact.BusinessPhone);
    public Uri? MobilePhoneUri => ContactText.PhoneUri(Contact.MobilePhone);

    // The card's one-line rows show no labels; screen readers still hear them.
    public string EmailAccessibleName => AccessibleText.Join(Strings.Common_Email, Email);
    public string BusinessPhoneAccessibleName => AccessibleText.Join(Strings.Contacts_BusinessPhone, BusinessPhone);
    public string MobilePhoneAccessibleName => AccessibleText.Join(Strings.Contacts_MobilePhone, MobilePhone);

    // The contact card: the title on a line of its own, department and company together under it.
    public string JobTitle => Contact.JobTitle ?? "";
    public bool HasJobTitle => !string.IsNullOrWhiteSpace(Contact.JobTitle);
    public string Organization => ContactText.Organization(Contact.Department, Contact.Company);
    public bool HasOrganization => Organization.Length > 0;
    public bool HasContactDetails => HasEmail || HasBusinessPhone || HasMobilePhone;
}

/// <summary>Lines shared by the contact card and the person card.</summary>
public static class ContactText
{
    /// <summary>"Department · Company", whichever are known ("" for neither).</summary>
    public static string Organization(string? department, string? company) =>
        string.Join(" · ", new[] { department, company }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));

    /// <summary>
    /// The contact editor's initials: the name they come from (first and last name) and what picks their color, as the
    /// list will (the address when it is one, else the name).
    /// </summary>
    public static (string Name, string Key) Preview(string? givenName, string? surname, string? email)
    {
        var name = $"{givenName?.Trim()} {surname?.Trim()}".Trim();
        var address = string.IsNullOrWhiteSpace(email) ? null : RecipientParser.Parse(email, out _) is [var one] ? one : null;
        return (name, address ?? name);
    }

    /// <summary>A "tel:" link for a phone number: its digits, with a leading "+" kept; null when it has no digits.</summary>
    public static Uri? PhoneUri(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return null;
        var digits = new string([.. number.Where(char.IsAsciiDigit)]);
        if (digits.Length == 0) return null;
        return new Uri("tel:" + (number.TrimStart().StartsWith('+') ? "+" : "") + digits);
    }
}
