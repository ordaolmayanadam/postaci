using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// The small card shown for a sender or recipient: the directory entry, the chain of managers above it (top first)
/// and its direct reports; for a person also today's free/busy and their automatic reply, for a distribution list its
/// members. Everything comes from the user's own Exchange server.
/// </summary>
/// <param name="selfAddress">The signed-in user, whom Exchange's MailTips (the automatic reply) are asked for.</param>
public sealed partial class PersonCardViewModel(EwsClient client, string? selfAddress = null) : ObservableObject
{
    /// <summary>Stops at the top of the organization, or after this many levels if the directory has a loop.</summary>
    private const int MaxManagerLevels = 10;

    private CancellationTokenSource? _cts;

    /// <summary>The clock; tests set it.</summary>
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

    /// <summary>"Busy now · free after 15:00" and the like, from today's free/busy; null when unknown.</summary>
    [ObservableProperty] private string? _todayStatus;

    /// <summary>The automatic reply a message would get now, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomaticReplyTitle), nameof(AutomaticReplyText))]
    private AutomaticReply? _automaticReply;

    /// <summary>A distribution list's members, once loaded.</summary>
    [ObservableProperty] private DistributionListMembers? _members;

    [ObservableProperty] private bool _isLoadingMembers;

    public string AutomaticReplyTitle => AutomaticReply?.End is { } end
        ? Loc.Format(Strings.Person_AutomaticReplyUntil, end.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
        : Strings.Person_AutomaticReply;

    /// <summary>The reply as plain text (Exchange gives the HTML the person wrote).</summary>
    public string AutomaticReplyText => AutomaticReply is { } reply ? MailFormat.HtmlToPlainText(reply.Message) : "";

    /// <summary>The address that was clicked, shown while loading and when it is not in the directory.</summary>
    [ObservableProperty] private MailboxAddress? _address;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInDirectory), nameof(Title))]
    private DirectoryPerson? _person;

    /// <summary>Managers from the top of the organization down to the person's own manager.</summary>
    [ObservableProperty] private IReadOnlyList<DirectoryPerson> _managers = [];

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isLoadingManagers;
    [ObservableProperty] private string? _errorMessage;

    public bool IsInDirectory => Person is not null;

    /// <summary>"Job title · Department", whichever are known.</summary>
    public string Title => Person is null ? "" : string.Join(" · ", new[] { Person.JobTitle, Person.Department }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>Shows <paramref name="address"/>: its directory entry first, then walks up the manager chain.</summary>
    public async Task LoadAsync(MailboxAddress address)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        Address = address;
        Person = null;
        Managers = [];
        TodayStatus = null;
        AutomaticReply = null;
        Members = null;
        ErrorMessage = null;
        IsLoading = true;
        try
        {
            var person = await client.GetDirectoryPersonAsync(address.Address.Length > 0 ? address.Address : address.Display, ct);
            if (ct.IsCancellationRequested) return;
            Person = person;
            IsLoading = false;
            if (person is null) return; // outside the company: the directory, free/busy and MailTips know nothing
            if (person.IsDistributionList)
            {
                if (person.Email is { } list) await LoadMembersAsync(list, ct);
                return;
            }
            // The extras arrive alongside the manager chain, each filling in its part of the card.
            await Task.WhenAll(LoadManagersAsync(person, ct), LoadTodayAsync(person, ct), LoadAutomaticReplyAsync(person, ct));
        }
        catch (OperationCanceledException)
        {
        }
        catch (EwsException ex)
        {
            if (!ct.IsCancellationRequested) ErrorMessage = Loc.Format(Strings.Person_LoadFailed, ex.Message);
        }
        finally
        {
            if (_cts == cts)
            {
                IsLoading = false;
                IsLoadingManagers = false;
                IsLoadingMembers = false;
            }
        }
    }

    private async Task LoadMembersAsync(string list, CancellationToken ct)
    {
        IsLoadingMembers = true;
        try
        {
            var members = await client.ExpandDistributionListAsync(list, ct);
            if (!ct.IsCancellationRequested) Members = members;
        }
        catch (EwsException ex)
        {
            Diagnostics.Log("Distribution list members", ex); // the card still shows the list itself
        }
        IsLoadingMembers = false;
    }

    private async Task LoadTodayAsync(DirectoryPerson person, CancellationToken ct)
    {
        if (person.Email is not { } email) return;
        try
        {
            var now = Now();
            var dayStart = new DateTimeOffset(now.Date, now.Offset);
            var dayEnd = dayStart.AddDays(1);
            var availability = (await client.GetAvailabilityAsync([email], dayStart, dayEnd, ct)).FirstOrDefault();
            if (ct.IsCancellationRequested || availability is null || availability.Error is not null) return;
            TodayStatus = TodayStatusText(availability.Busy, now, dayEnd);
        }
        catch (EwsException ex)
        {
            Diagnostics.Log("Person card free/busy", ex);
        }
    }

    private async Task LoadAutomaticReplyAsync(DirectoryPerson person, CancellationToken ct)
    {
        if (person.Email is not { } email || string.IsNullOrEmpty(selfAddress)) return;
        try
        {
            var reply = await client.GetAutomaticReplyAsync(selfAddress, email, ct);
            if (!ct.IsCancellationRequested) AutomaticReply = reply;
        }
        catch (EwsException ex)
        {
            Diagnostics.Log("Person card automatic reply", ex);
        }
    }

    /// <summary>
    /// Today at a glance from the free/busy blocks: busy or out of office now and until when (back-to-back blocks
    /// count as one stretch), otherwise the next meeting or absence today. Tentative counts as busy; working elsewhere
    /// as available.
    /// </summary>
    internal static string TodayStatusText(IReadOnlyList<BusyInterval> busy, DateTimeOffset now, DateTimeOffset dayEnd)
    {
        static string Time(DateTimeOffset t) => t.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        var ahead = busy
            .Where(b => b.End > now && b.Start < dayEnd && b.Status is FreeBusyStatus.Busy or FreeBusyStatus.Tentative or FreeBusyStatus.OOF)
            .OrderBy(b => b.Start).ToList();

        var current = ahead.Where(b => b.Start <= now).ToList();
        if (current.Count > 0)
        {
            var away = current.Any(b => b.Status == FreeBusyStatus.OOF);
            var end = current.Max(b => b.End);
            foreach (var b in ahead)
                if (b.Start <= end && b.End > end) end = b.End;
            if (end >= dayEnd) return away ? Strings.Person_OofToday : Strings.Person_BusyRestOfDay;
            return Loc.Format(away ? Strings.Person_OofUntil : Strings.Person_BusyUntil, Time(end));
        }
        if (ahead.FirstOrDefault() is { } next)
            return Loc.Format(next.Status == FreeBusyStatus.OOF ? Strings.Person_FreeThenOof : Strings.Person_FreeThenMeeting, Time(next.Start));
        return Strings.Person_FreeRestOfDay;
    }

    private async Task LoadManagersAsync(DirectoryPerson person, CancellationToken ct)
    {
        IsLoadingManagers = true;
        var chain = new List<DirectoryPerson>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { person.Email ?? person.DisplayName };
        var current = person;
        while (chain.Count < MaxManagerLevels && ManagerKey(current) is { } key && seen.Add(key))
        {
            var manager = await client.GetDirectoryPersonAsync(key, ct);
            if (manager is null || ct.IsCancellationRequested) break;
            chain.Insert(0, manager);
            current = manager;
            Managers = chain.ToList(); // show each level as it arrives
        }
        IsLoadingManagers = false;
    }

    /// <summary>The manager's SMTP address when known (exact), otherwise the name the directory gives.</summary>
    private static string? ManagerKey(DirectoryPerson p) =>
        p.ManagerEmail is { } email && email.Contains('@') ? email : p.ManagerName;
}
