using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>Out of Office ("Otomatik yanıtlar"): edited on the settings page, shown as a banner while active.</summary>
public sealed partial class AutoReplyViewModel(MailSession session) : ObservableObject
{
    private bool _loaded;

    [ObservableProperty] private bool _isEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSchedule))]
    private bool _isScheduled;

    [ObservableProperty] private DateTimeOffset? _startDate = DateTimeOffset.Now.Date;
    [ObservableProperty] private TimeSpan _startTime = new(9, 0, 0);
    [ObservableProperty] private DateTimeOffset? _endDate = DateTimeOffset.Now.Date.AddDays(1);
    [ObservableProperty] private TimeSpan _endTime = new(9, 0, 0);
    [ObservableProperty] private string _internalMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditExternal))]
    private bool _replyToExternal;

    /// <summary>0 = only my contacts, 1 = everyone outside the organization.</summary>
    [ObservableProperty] private int _externalAudienceIndex = 1;

    [ObservableProperty] private string _externalMessage = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(TurnOffCommand))]
    private bool _isBusy;

    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _infoMessage;

    /// <summary>Replies are currently being sent (drives the banner).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BannerText))]
    private bool _isActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BannerText), nameof(StatusText))]
    private AutoReplySettings? _serverState;

    public bool CanEditSchedule => IsScheduled;
    public bool CanEditExternal => ReplyToExternal;

    // The form as last loaded or saved; HasChanges compares the form with it.
    private EditState? _saved;

    private sealed record EditState(bool IsEnabled, bool IsScheduled, DateTimeOffset? StartDate, TimeSpan StartTime, DateTimeOffset? EndDate,
        TimeSpan EndTime, string InternalMessage, bool ReplyToExternal, int ExternalAudienceIndex, string ExternalMessage);

    private EditState Current => new(IsEnabled, IsScheduled, StartDate, StartTime, EndDate, EndTime, InternalMessage, ReplyToExternal,
        ExternalAudienceIndex, ExternalMessage);

    private static readonly HashSet<string> EditedProperties =
    [
        nameof(IsEnabled), nameof(IsScheduled), nameof(StartDate), nameof(StartTime), nameof(EndDate), nameof(EndTime),
        nameof(InternalMessage), nameof(ReplyToExternal), nameof(ExternalAudienceIndex), nameof(ExternalMessage),
    ];

    /// <summary>
    /// The form differs from what the server has: nothing goes to the server before Save, so the page says so (a
    /// switch turned on and left would otherwise look like replies being sent).
    /// </summary>
    public bool HasChanges => _saved is not null && _saved != Current;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && EditedProperties.Contains(name))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(HasChanges)));
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// What the server has, for the switch's card: off, on, on until an end, starting later, or ended.
    /// </summary>
    public string StatusText => Status(ServerState, DateTimeOffset.Now);

    internal static string Status(AutoReplySettings? state, DateTimeOffset now)
    {
        static string When(DateTimeOffset t) => $"{MailFormat.DayMonth(t.LocalDateTime)} {t.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}";
        return state switch
        {
            null => "",
            { State: AutoReplyState.Disabled } => Strings.AutoReply_StatusOff,
            { State: AutoReplyState.Scheduled, Start: { } start } when now < start => Loc.Format(Strings.AutoReply_StatusStarts, When(start)),
            { State: AutoReplyState.Scheduled, End: { } end } when now >= end => Loc.Format(Strings.AutoReply_StatusEnded, When(end)),
            { State: AutoReplyState.Scheduled, End: { } end } => Loc.Format(Strings.AutoReply_StatusUntil, When(end)),
            _ => Strings.AutoReply_StatusOn,
        };
    }

    /// <summary>"Copy the internal reply": usually the same text goes outside too.</summary>
    [RelayCommand]
    private void CopyInternalReply() => ExternalMessage = InternalMessage;

    public string BannerText
    {
        get
        {
            if (ServerState is not { } s) return "";
            return s.State == AutoReplyState.Scheduled && s.End is { } end
                ? Loc.Format(Strings.AutoReply_ActiveUntil,
                    $"{MailFormat.DayMonth(end.LocalDateTime)} {end.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}")
                : Strings.AutoReply_Active;
        }
    }

    public async Task LoadAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            Apply(await session.Client.GetAutoReplyAsync(session.Account.Email));
            _loaded = true;
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.AutoReply_LoadFailed, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(AutoReplySettings s)
    {
        ServerState = s;
        IsActive = s.IsActive(DateTimeOffset.Now);
        IsEnabled = s.State != AutoReplyState.Disabled;
        IsScheduled = s.State == AutoReplyState.Scheduled;
        if (s.Start is { } start && s.End is { } end && s.State == AutoReplyState.Scheduled)
        {
            StartDate = start.ToLocalTime().Date;
            StartTime = start.ToLocalTime().TimeOfDay;
            EndDate = end.ToLocalTime().Date;
            EndTime = end.ToLocalTime().TimeOfDay;
        }
        InternalMessage = MailFormat.HtmlToPlainText(s.InternalReplyHtml);
        ExternalMessage = MailFormat.HtmlToPlainText(s.ExternalReplyHtml);
        ReplyToExternal = s.ExternalAudience != ExternalAudience.None;
        ExternalAudienceIndex = s.ExternalAudience == ExternalAudience.Known ? 0 : 1;
        _saved = Current;
        OnPropertyChanged(nameof(HasChanges));
        SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Save waits for a change (and, before the page could load, is open so that loading is tried again).</summary>
    private bool CanSave() => !IsBusy && (HasChanges || _saved is null);

    private bool CanTurnOff() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        InfoMessage = null;
        if (!_loaded) await LoadAsync();

        DateTimeOffset? start = null, end = null;
        if (IsEnabled && IsScheduled)
        {
            if (StartDate is not { } sd || EndDate is not { } ed)
            {
                ErrorMessage = Strings.AutoReply_PickDates;
                return;
            }
            start = new DateTimeOffset(DateTime.SpecifyKind(sd.Date + StartTime, DateTimeKind.Local));
            end = new DateTimeOffset(DateTime.SpecifyKind(ed.Date + EndTime, DateTimeKind.Local));
            if (end <= start)
            {
                ErrorMessage = Strings.Common_EndBeforeStart;
                return;
            }
        }
        if (IsEnabled && string.IsNullOrWhiteSpace(InternalMessage))
        {
            ErrorMessage = Strings.AutoReply_InternalRequired;
            return;
        }

        var settings = new AutoReplySettings(
            !IsEnabled ? AutoReplyState.Disabled : IsScheduled ? AutoReplyState.Scheduled : AutoReplyState.Enabled,
            start,
            end,
            MailFormat.PlainTextToHtml(InternalMessage),
            MailFormat.PlainTextToHtml(ReplyToExternal ? ExternalMessage : ""),
            !ReplyToExternal ? ExternalAudience.None : ExternalAudienceIndex == 0 ? ExternalAudience.Known : ExternalAudience.All);
        await SaveCoreAsync(settings, settings.State == AutoReplyState.Disabled ? Strings.AutoReply_TurnedOff : Strings.AutoReply_Saved);
    }

    /// <summary>The banner's "Kapat" button.</summary>
    [RelayCommand(CanExecute = nameof(CanTurnOff))]
    private Task TurnOffAsync()
    {
        IsEnabled = false;
        var current = ServerState ?? new AutoReplySettings(AutoReplyState.Disabled, null, null, "", "", ExternalAudience.None);
        return SaveCoreAsync(current with { State = AutoReplyState.Disabled }, Strings.AutoReply_TurnedOff);
    }

    private async Task SaveCoreAsync(AutoReplySettings settings, string doneText)
    {
        IsBusy = true;
        try
        {
            await session.Client.SetAutoReplyAsync(session.Account.Email, settings);
            Apply(settings);
            InfoMessage = doneText;
        }
        catch (Exception ex) when (ex is EwsException or ArgumentException)
        {
            ErrorMessage = Loc.Format(Strings.AutoReply_SaveFailed, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
