using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

public sealed partial class ComposeViewModel : ObservableObject
{
    private static readonly string[] ReplyPrefixes = ["YNT:", "RE:", "AW:", "SV:"];
    private static readonly string[] ForwardPrefixes = ["İLT:", "ILT:", "FW:", "FWD:", "WG:"];

    private readonly MailSession _session;

    /// <summary>The message replied to or forwarded.</summary>
    private readonly MailDetail? _original;
    private readonly EwsItemId? _referenceId;
    private readonly List<string> _removedAttachmentIds = [];

    /// <summary>The draft this window writes to, once it exists on the server.</summary>
    private EwsItemId? _draftId;

    /// <summary>The draft was created only to show the quoted original; it is deleted if the window is discarded.</summary>
    private bool _isAutoDraft;

    /// <summary>The window was discarded; a draft that is still being created gets removed when it arrives.</summary>
    private bool _discarded;

    /// <summary>The draft opened for editing, loaded into the editor in full by <see cref="PrepareAsync"/>.</summary>
    private MailDetail? _draftSource;

    /// <summary>&lt;head&gt; of the draft's HTML (the original's styles), put back around the editor's body when saving.</summary>
    private string? _bodyHead;

    /// <summary>
    /// Inline images shown in the editor as data: URIs, by content id; turned back into cid: when saving. The URI of a
    /// quoted image names its content id (<see cref="MailFormat.InlineImageUri"/>), so each is told apart from another
    /// with the same content, such as the logo in every signature of a thread.
    /// </summary>
    private readonly Dictionary<string, string> _inlineImages = [];

    /// <summary>The draft's attachments behind <see cref="_inlineImages"/>, by content id; removed with their picture.</summary>
    private readonly Dictionary<string, string> _inlineAttachmentIds = [];

    /// <summary>Pictures added in the editor that go out with the message being saved (see <see cref="BuildMessageAsync"/>).</summary>
    private List<(string DataUri, OutgoingAttachment Attachment)> _newPictures = [];

    private const long MaxInlineImageBytes = 15 * 1024 * 1024;

    public ComposeViewModel(MailSession session, ComposeMode mode, MailDetail? original)
    {
        if (mode != ComposeMode.New && original is null)
            throw new ArgumentNullException(nameof(original), "Replies and forwards need the original message.");

        _session = session;
        Mode = mode;
        _original = original;
        Attachments.CollectionChanged += (_, _) => OnAttachmentsChanged();
        ExistingAttachments.CollectionChanged += (_, _) => OnAttachmentsChanged();
        _referenceId = original?.ItemId;

        var self = session.Account.Email;
        bool NotSelf(MailboxAddress m) => !string.Equals(m.Address, self, StringComparison.OrdinalIgnoreCase);

        switch (mode)
        {
            case ComposeMode.Reply:
                _to = Join(original!.From is null ? [] : [original.From]);
                _subject = Prefixed(Strings.Compose_ReplyPrefix, original.Subject, ReplyPrefixes);
                break;
            case ComposeMode.ReplyAll:
                var to = (original!.From is null ? [] : new[] { original.From }).Concat(original.To.Where(NotSelf));
                _to = Join(to.DistinctBy(m => m.Address.ToLowerInvariant()));
                _cc = Join(original.Cc.Where(NotSelf));
                _subject = Prefixed(Strings.Compose_ReplyPrefix, original.Subject, ReplyPrefixes);
                break;
            case ComposeMode.Forward:
                _subject = Prefixed(Strings.Compose_ForwardPrefix, original!.Subject, ForwardPrefixes);
                break;
        }
        _showCc = _cc.Length > 0;
        // Who and when; the subject is already in the window's title and the subject box.
        OriginalSummary = original is null ? "" : $"{original.From?.Display} · {MailFormat.HeaderDate(original.Received ?? original.Sent)}";

        // Two empty paragraphs to type in, then the signature.
        var signature = session.Preferences.GetSignatureHtml();
        InitialHtml = "<p><br></p>" + (signature.Length > 0 ? "<p><br></p>" + signature : "");
    }

    /// <summary>Opens an existing message from the Drafts folder for editing.</summary>
    public static ComposeViewModel ForDraft(MailSession session, MailDetail draft)
    {
        var vm = new ComposeViewModel(session, ComposeMode.New, null)
        {
            IsEditingDraft = true,
            To = Join(draft.To),
            Cc = Join(draft.Cc),
            Bcc = Join(draft.Bcc),
            Subject = draft.Subject,
            IsHighImportance = draft.Importance == Importance.High,
            InitialHtml = draft.IsHtml ? MailFormat.ExtractBodyHtml(draft.Body) : MailFormat.PlainTextToHtml(draft.Body),
        };
        vm._draftId = draft.ItemId;
        vm._draftSource = draft;
        foreach (var a in draft.Attachments.Where(a => !a.IsInline)) vm.ExistingAttachments.Add(a);
        return vm;
    }

    public ComposeMode Mode { get; }

    public bool IsEditingDraft { get; private init; }

    public string WindowTitle => (IsEditingDraft ? Strings.Compose_TitleDraft : Mode switch
    {
        ComposeMode.Reply => Strings.Compose_TitleReply,
        ComposeMode.ReplyAll => Strings.Compose_TitleReplyAll,
        ComposeMode.Forward => Strings.Compose_TitleForward,
        _ => Strings.Compose_TitleNew,
    }) + (string.IsNullOrWhiteSpace(Subject) ? "" : " – " + Subject);

    /// <summary>A reply/forward whose quoted original Exchange has not added to the body yet.</summary>
    public bool IsResponse => Mode != ComposeMode.New && _draftId is null;
    public string OriginalSummary { get; }

    /// <summary>HTML the editor starts with (signature, or the draft's body).</summary>
    public string InitialHtml { get; private init; }

    /// <summary>Reads the editor's current HTML; supplied by the view.</summary>
    public Func<Task<string>>? ReadBodyHtmlAsync { get; set; }

    [ObservableProperty] private string _to = "";
    [ObservableProperty] private string _cc = "";
    [ObservableProperty] private string _bcc = "";

    /// <summary>
    /// Whether the Cc and Bcc rows are shown. As in Outlook they start hidden, offered at the end of To ("Bilgi · Gizli",
    /// see <see cref="OffersCopies"/>), and show once chosen or filled (a reply all's Cc, a draft's); they then stay.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersCopies), nameof(OffersBothCopies))]
    private bool _showCc;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersCopies), nameof(OffersBothCopies))]
    private bool _showBcc;

    /// <summary>Whether To ends with a choice of copies still hidden.</summary>
    public bool OffersCopies => !ShowCc || !ShowBcc;

    /// <summary>Whether both are still hidden, so To ends with "Bilgi · Gizli".</summary>
    public bool OffersBothCopies => !ShowCc && !ShowBcc;

    /// <summary>Ask Exchange about the recipients as they are typed (MailTips); the window turns it on.</summary>
    public bool CheckRecipients { get; set; }

    /// <summary>The recipient warnings, one line each (see <see cref="MailTipsText"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMailTips), nameof(MailTipsText))]
    private IReadOnlyList<string> _mailTips = [];

    public bool HasMailTips => MailTips.Count > 0;

    /// <summary>How each recipient's pill is drawn (by address), from the same MailTips as the warnings.</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, RecipientMark> _recipientMarks = new Dictionary<string, RecipientMark>();

    /// <summary>For the person card a recipient pill opens.</summary>
    public EwsClient Client => _session.Client;
    public string AccountEmail => _session.Account.Email;

    public string MailTipsText => string.Join(Environment.NewLine, MailTips);

    private static readonly TimeSpan MailTipsDelay = TimeSpan.FromMilliseconds(800);
    private IReadOnlyList<RecipientMailTips> _tips = [];
    private IReadOnlyList<MailboxAddress> _tipRecipients = [];
    private string? _tipsKey;
    private CancellationTokenSource? _tipsWait;

    partial void OnToChanged(string value) => ScheduleMailTips();
    partial void OnCcChanged(string value)
    {
        if (value.Length > 0) ShowCc = true;
        ScheduleMailTips();
    }
    partial void OnBccChanged(string value)
    {
        if (value.Length > 0) ShowBcc = true;
        ScheduleMailTips();
    }

    // Asks once typing has paused, so a half-typed address is not sent.
    private async void ScheduleMailTips()
    {
        if (!CheckRecipients) return;
        _tipsWait?.Cancel();
        var wait = _tipsWait = new CancellationTokenSource();
        try
        {
            await Task.Delay(MailTipsDelay, wait.Token);
            await RefreshMailTipsAsync(wait.Token);
        }
        catch (OperationCanceledException)
        {
            // more typing
        }
    }

    /// <summary>
    /// Asks Exchange about the complete addresses in To, Cc and Bcc (not again for the same ones) and shows the
    /// warnings. A failure shows none: the warnings only inform, sending does not depend on them.
    /// </summary>
    public async Task RefreshMailTipsAsync(CancellationToken ct = default)
    {
        var recipients = RecipientParser.ParseNamed(To).Concat(RecipientParser.ParseNamed(Cc)).Concat(RecipientParser.ParseNamed(Bcc))
            .DistinctBy(r => r.Address.ToLowerInvariant()).ToList();
        var key = string.Join(";", recipients.Select(r => r.Address.ToLowerInvariant()).Order(StringComparer.Ordinal));
        if (key != _tipsKey)
        {
            IReadOnlyList<RecipientMailTips> tips = [];
            if (recipients.Count > 0)
            {
                try
                {
                    tips = await _session.Client.GetMailTipsAsync(_session.Account.Email, recipients.Select(r => r.Address).ToList(), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Diagnostics.Log("MailTips", ex);
                }
            }
            ct.ThrowIfCancellationRequested();
            (_tips, _tipRecipients, _tipsKey) = (tips, recipients, key);
        }
        UpdateMailTips();
    }

    // Size limits depend on the attachments, which change without asking Exchange again.
    private void UpdateMailTips()
    {
        var bytes = Attachments.Sum(a => (long)a.Content.Length) + ExistingAttachments.Sum(a => a.Size);
        MailTips = global::ExchangeMail.ViewModels.MailTipsText.Lines(_tips, _tipRecipients, bytes);
        RecipientMarks = RecipientTokens.Marks(_tips, bytes);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string _subject = "";

    [ObservableProperty] private bool _isHighImportance;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(SaveDraftCommand))]
    private bool _isBusy;

    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _infoMessage;

    /// <summary>New files to attach.</summary>
    public ObservableCollection<OutgoingAttachment> Attachments { get; } = [];

    /// <summary>Attachments already on the draft (editing a draft, or after saving).</summary>
    public ObservableCollection<AttachmentInfo> ExistingAttachments { get; } = [];

    /// <summary>True when attachments were added or removed since the last save.</summary>
    public bool HasAttachmentChanges => Attachments.Count > 0 || _removedAttachmentIds.Count > 0;

    private string? _savedFields;

    /// <summary>
    /// True when recipients, subject or importance changed since the window filled its fields or the last save.
    /// Recipients compare by address, so a pill that only got its name is no change.
    /// </summary>
    public bool HasFieldChanges => _savedFields is not null && FieldsKey() != _savedFields;

    /// <summary>Takes the fields as they are now as unchanged: the window calls it once it has filled them.</summary>
    public void MarkFieldsSaved() => _savedFields = FieldsKey();

    private string FieldsKey()
    {
        static string Addresses(string text)
        {
            var valid = RecipientParser.Parse(text, out var invalid);
            return string.Join(";", valid.Concat(invalid).Select(a => a.Trim().ToLowerInvariant()).Order());
        }
        return string.Join("\n", Addresses(To), Addresses(Cc), Addresses(Bcc), Subject.Trim(), IsHighImportance);
    }

    /// <summary>
    /// The attachment area shows only with something in it: files, or a reply's offer to take the original's files.
    /// Files dragged over the window show where to drop them anyway.
    /// </summary>
    public bool ShowsAttachmentArea => HasAnyAttachments || CanAddOriginalAttachments;

    /// <summary>Asks whether to add the attachment the message mentions (the word found); supplied by the view.</summary>
    public Func<string, Task<AttachmentChoice>>? AskAttachmentAsync { get; set; }

    /// <summary>Raised when the user chose to add an attachment instead of sending; the view opens the file picker.</summary>
    public event EventHandler? AttachRequested;

    /// <summary>Asks the user to confirm (title, question, the action's button); supplied by the view.</summary>
    public Func<string, string, string, Task<bool>>? ConfirmAsync { get; set; }

    /// <summary>Raised after the message was sent; the view closes itself.</summary>
    public event EventHandler? Sent;

    /// <summary>Raised after a successful save; the view resets its "unsaved changes" baseline.</summary>
    public event EventHandler? DraftSaved;

    /// <summary>Raised when the body must be replaced (the server added the quoted original to a reply draft).</summary>
    public event EventHandler<string>? BodyReplaced;

    public void AddAttachment(string fileName, byte[] content) =>
        Attachments.Add(new OutgoingAttachment(Path.GetFileName(fileName), MailFormat.GuessContentType(fileName), content));

    [RelayCommand]
    private void RemoveAttachment(OutgoingAttachment? attachment)
    {
        if (attachment is not null) Attachments.Remove(attachment);
    }

    [RelayCommand]
    private void RemoveExistingAttachment(AttachmentInfo? attachment)
    {
        if (attachment is null) return;
        ExistingAttachments.Remove(attachment);
        _removedAttachmentIds.Add(attachment.Id);
    }

    public string AttachmentsSizeText => MailFormat.FileSize(Attachments.Sum(a => (long)a.Content.Length) + ExistingAttachments.Sum(a => a.Size));

    public bool HasAnyAttachments => Attachments.Count + ExistingAttachments.Count > 0;

    /// <summary>The lists of the attachment area are shown only when they have files, so empty ones leave no gap.</summary>
    public bool HasExistingAttachments => ExistingAttachments.Count > 0;
    public bool HasNewAttachments => Attachments.Count > 0;

    /// <summary>"Attachments", or "Attachments · total 1.2 MB" once there are some.</summary>
    public string AttachmentsHeader => HasAnyAttachments ? $"{Strings.Compose_AttachmentsTotal} {AttachmentsSizeText}" : Strings.Compose_Attachments;

    private void OnAttachmentsChanged()
    {
        UpdateMailTips();
        OnPropertyChanged(nameof(AttachmentsSizeText));
        OnPropertyChanged(nameof(HasAnyAttachments));
        OnPropertyChanged(nameof(HasExistingAttachments));
        OnPropertyChanged(nameof(HasNewAttachments));
        OnPropertyChanged(nameof(AttachmentsHeader));
        OnPropertyChanged(nameof(ShowsAttachmentArea));
    }

    /// <summary>
    /// Files of the original that a reply can take along. Exchange (like Outlook) leaves them out of replies; forwards
    /// already carry them.
    /// </summary>
    private IReadOnlyList<AttachmentInfo> OriginalFiles =>
        Mode is ComposeMode.Reply or ComposeMode.ReplyAll && !_originalAttachmentsAdded
            ? _original?.Attachments.Where(a => !a.IsInline).ToList() ?? []
            : [];

    private bool _originalAttachmentsAdded;

    public bool CanAddOriginalAttachments => OriginalFiles.Count > 0;
    public string AddOriginalAttachmentsText => Loc.Format(Strings.Compose_AddOriginalAttachments, OriginalFiles.Count);

    /// <summary>Downloads the original's files and attaches them to this reply.</summary>
    [RelayCommand]
    private async Task AddOriginalAttachmentsAsync()
    {
        var files = OriginalFiles;
        if (files.Count == 0) return;
        try
        {
            foreach (var file in files)
            {
                var content = await _session.Client.GetAttachmentAsync(file);
                Attachments.Add(new OutgoingAttachment(content.FileName, content.ContentType ?? MailFormat.GuessContentType(content.FileName), content.Content));
            }
            _originalAttachmentsAdded = true;
            OnPropertyChanged(nameof(CanAddOriginalAttachments));
            OnPropertyChanged(nameof(ShowsAttachmentArea));
        }
        catch (EwsException ex)
        {
            ErrorMessage = Loc.Format(Strings.Compose_AddOriginalAttachmentsFailed, ex.Message);
        }
    }

    /// <summary>The quoted original of a reply/forward is being loaded into the editor.</summary>
    [ObservableProperty] private bool _isLoadingOriginal;

    /// <summary>Recipient suggestions from the global address list for the token being typed.</summary>
    public Task<IReadOnlyList<MailboxAddress>> SuggestRecipientsAsync(string fieldText, CancellationToken ct) =>
        RecipientTokens.SuggestAsync(_session.Client, fieldText, ct);

    /// <summary>The directory's name for a recipient typed as an address (see <see cref="RecipientTokens.FindNameAsync"/>).</summary>
    public Task<string?> FindNameAsync(string address, CancellationToken ct) => RecipientTokens.FindNameAsync(_session.Client, address, ct);

    /// <summary>
    /// Called once the editor is ready. A reply or forward is saved as a draft right away so Exchange adds the quoted
    /// original (and, for a forward, its attachments), which then appears in the editor; a draft being edited gets
    /// its inline images and styles. Failure leaves the window usable: Exchange then adds the original when sending.
    /// </summary>
    public async Task PrepareAsync()
    {
        if (_draftSource is { } source)
        {
            _draftSource = null;
            try
            {
                BodyReplaced?.Invoke(this, await ToEditorHtmlAsync(source));
            }
            catch (EwsException)
            {
                // The draft stays editable as loaded, only its inline images don't show.
            }
            return;
        }
        if (Mode == ComposeMode.New || _draftId is not null) return;

        var message = await BuildMessageAsync(requireRecipients: false);
        if (message is null) return;
        IsLoadingOriginal = true;
        await RunAsync(async () =>
        {
            _draftId = await _session.Client.SaveDraftAsync(message);
            KeepNewPictures();
            _isAutoDraft = true;
            if (_discarded)
            {
                await DeleteAutoDraftAsync();
                return;
            }
            try
            {
                await ReloadDraftAsync(replaceBody: true);
            }
            catch (EwsException)
            {
                // Without the body in the editor, sending would overwrite the quote; fall back to letting Exchange
                // add the original at send time, as if no draft had been made.
                await DeleteAutoDraftAsync();
                _draftId = null;
                OnPropertyChanged(nameof(IsResponse));
                throw;
            }
        });
        IsLoadingOriginal = false;
    }

    /// <summary>The window is closed without sending: a draft created only to show the original is removed.</summary>
    public Task DiscardAsync()
    {
        _discarded = true;
        return DeleteAutoDraftAsync();
    }

    private async Task DeleteAutoDraftAsync()
    {
        if (!_isAutoDraft || _draftId is not { } id) return;
        _isAutoDraft = false;
        try
        {
            await _session.Client.DeleteItemsAsync([id], DeleteMode.SoftDelete);
        }
        catch (EwsException)
        {
            // It stays in Drafts; nothing is lost.
        }
    }

    private bool CanSubmit() => !IsBusy;

    /// <summary>A send is under way (or done). IsBusy only starts once the body is read, which leaves a gap.</summary>
    private bool _sending;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SendAsync()
    {
        // A second click or Ctrl+Enter while the first send is still being prepared must not send twice.
        if (_sending) return;
        _sending = true;
        var sent = false;
        try
        {
            var message = await BuildMessageAsync(requireRecipients: true);
            if (message is null) return;

            if (string.IsNullOrWhiteSpace(Subject) && ConfirmAsync is not null
                && !await ConfirmAsync(Strings.Compose_NoSubjectTitle, Strings.Compose_NoSubjectQuestion, Strings.Compose_SendAnyway))
                return;

            if (_session.Preferences.AttachmentReminder && !HasAnyAttachments && AskAttachmentAsync is not null
                && AttachmentReminder.Find(message.Subject, message.HtmlBody, _session.Preferences.GetSignatureHtml()) is { } word)
            {
                switch (await AskAttachmentAsync(word))
                {
                    case AttachmentChoice.AddAttachment:
                        AttachRequested?.Invoke(this, EventArgs.Empty);
                        return;
                    case AttachmentChoice.Cancel:
                        return;
                }
            }

            await RunAsync(async () =>
            {
                await _session.Client.SendAsync(message);
                sent = true;
                Sent?.Invoke(this, EventArgs.Empty);
            });
        }
        finally
        {
            if (!sent) _sending = false; // a failed or cancelled send can be tried again
        }
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SaveDraftAsync()
    {
        var message = await BuildMessageAsync(requireRecipients: false);
        if (message is null) return;
        await RunAsync(async () =>
        {
            var wasResponse = IsResponse;
            _draftId = await _session.Client.SaveDraftAsync(message);
            KeepNewPictures();
            _isAutoDraft = false; // the user wants to keep it
            await ReloadDraftAsync(replaceBody: wasResponse);

            InfoMessage = Loc.Format(Strings.Compose_DraftSavedAt, DateTime.Now.ToString("t", System.Globalization.CultureInfo.CurrentCulture));
            MarkFieldsSaved();
            DraftSaved?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// Reloads what the server now holds: saved attachments (and, for a forward, the original's attachments) and,
    /// when <paramref name="replaceBody"/>, the body including the quoted original.
    /// </summary>
    private async Task ReloadDraftAsync(bool replaceBody)
    {
        var saved = await _session.Client.GetItemAsync(_draftId!);
        _draftId = saved.ItemId;
        Attachments.Clear();
        _removedAttachmentIds.Clear();
        ExistingAttachments.Clear();
        foreach (var a in saved.Attachments.Where(a => !a.IsInline)) ExistingAttachments.Add(a);
        OnAttachmentsChanged();
        RememberInlineAttachments(saved);
        if (!replaceBody) return;
        OnPropertyChanged(nameof(IsResponse));
        BodyReplaced?.Invoke(this, await ToEditorHtmlAsync(saved));
    }

    /// <summary>
    /// The pictures just saved with the draft are now its attachments: the editor keeps showing them as data: URIs,
    /// which later saves turn back into the same cid: references instead of attaching them again.
    /// </summary>
    private void KeepNewPictures()
    {
        foreach (var (dataUri, attachment) in _newPictures) _inlineImages[attachment.ContentId!] = dataUri;
        _newPictures = [];
    }

    /// <summary>Notes which of the draft's attachments the editor's inline images are; images whose attachment is gone are forgotten.</summary>
    private void RememberInlineAttachments(MailDetail saved)
    {
        _inlineAttachmentIds.Clear();
        foreach (var a in saved.Attachments.Where(a => !a.IsItemAttachment && !string.IsNullOrEmpty(a.ContentId)))
        {
            var cid = a.ContentId!.Trim('<', '>');
            if (_inlineImages.ContainsKey(cid)) _inlineAttachmentIds[cid] = a.Id;
        }
        foreach (var cid in _inlineImages.Keys.Except(_inlineAttachmentIds.Keys).ToList()) _inlineImages.Remove(cid);
    }

    /// <summary>The body of a saved draft for the editor, with inline images loaded and the head kept aside.</summary>
    private async Task<string> ToEditorHtmlAsync(MailDetail saved)
    {
        if (!saved.IsHtml) return MailFormat.PlainTextToHtml(saved.Body);
        _bodyHead = MailFormat.ExtractHead(saved.Body);
        var html = MailFormat.ExtractBodyHtml(saved.Body);

        long loaded = 0;
        foreach (var a in saved.Attachments.Where(a => !a.IsItemAttachment && MailFormat.ReferencesContentId(html, a.ContentId)))
        {
            if (loaded + a.Size > MaxInlineImageBytes) break;
            AttachmentContent content;
            try
            {
                content = await _session.Client.GetAttachmentAsync(a);
            }
            catch (EwsException)
            {
                continue; // stays a cid: reference: broken in the editor, intact in the message
            }
            loaded += content.Content.Length;
            var data = MailFormat.InlineImageUri(content.ContentType ?? a.ContentType ?? "image/png", a.ContentId!, content.Content);
            _inlineImages[a.ContentId!.Trim('<', '>')] = data;
            html = MailFormat.ReplaceContentId(html, a.ContentId!, data);
        }
        RememberInlineAttachments(saved);
        return html;
    }

    /// <summary>
    /// The editor's HTML with its pictures as cid: references: those already on the draft point to their attachment,
    /// new ones become inline attachments (<see cref="_newPictures"/>).
    /// </summary>
    private string FromEditorHtml(string html)
    {
        foreach (var (cid, data) in _inlineImages) html = html.Replace(data, "cid:" + cid, StringComparison.Ordinal);
        _newPictures = [];
        return MailFormat.ExtractInlineImages(html, _newPictures);
    }

    private async Task<OutgoingMessage?> BuildMessageAsync(bool requireRecipients)
    {
        ErrorMessage = null;
        InfoMessage = null;
        var to = RecipientParser.Parse(To, out var badTo);
        var cc = RecipientParser.Parse(Cc, out var badCc);
        var bcc = RecipientParser.Parse(Bcc, out var badBcc);
        var invalid = badTo.Concat(badCc).Concat(badBcc).ToList();
        if (invalid.Count > 0)
        {
            ErrorMessage = Loc.Format(Strings.Compose_InvalidAddresses, string.Join(", ", invalid));
            return null;
        }
        if (requireRecipients && to.Count + cc.Count + bcc.Count == 0)
        {
            ErrorMessage = Strings.Compose_RecipientRequired;
            return null;
        }

        var html = FromEditorHtml(ReadBodyHtmlAsync is null ? InitialHtml : await ReadBodyHtmlAsync());
        // Pictures deleted in the editor take their attachment off the draft.
        var removedPictures = _inlineAttachmentIds.Where(p => !MailFormat.ReferencesContentId(html, p.Key)).Select(p => p.Value);
        return new OutgoingMessage
        {
            Mode = Mode,
            ReferenceItemId = _referenceId,
            ExistingDraftId = _draftId,
            RemovedAttachmentIds = _removedAttachmentIds.Concat(removedPictures).ToList(),
            To = to,
            Cc = cc,
            Bcc = bcc,
            Subject = Subject.Trim(),
            HtmlBody = _draftId is null
                ? MailFormat.WrapComposedHtml(html, _session.Preferences.ComposeFontFamily, _session.Preferences.ComposeFontSize)
                : _bodyHead is null ? html : $"<html><head>{_bodyHead}</head><body>{html}</body></html>",
            Importance = IsHighImportance ? Importance.High : Importance.Normal,
            Attachments = Attachments.Concat(_newPictures.Select(p => p.Attachment)).ToList(),
        };
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is EwsException or ArgumentException)
        {
            ErrorMessage = ex.Message;
            Diagnostics.Log($"Sending or saving a message ({(ex as EwsException)?.ResponseCode ?? "no code"})", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Join(IEnumerable<MailboxAddress> addresses)
    {
        var text = string.Join("; ", addresses.Where(a => a.Address.Length > 0).Select(FormatRecipient));
        return text.Length == 0 ? "" : text + "; ";
    }

    // Names such as "Yılmaz, Ali" are quoted so the separator inside them is not treated as a recipient boundary.
    public static string FormatRecipient(MailboxAddress m) =>
        string.IsNullOrWhiteSpace(m.Name) || m.Name == m.Address ? m.Address
        : m.Name.IndexOfAny([',', ';']) >= 0 ? $"\"{m.Name.Replace("\"", "")}\" <{m.Address}>"
        : $"{m.Name} <{m.Address}>";

    private static string Prefixed(string prefix, string subject, string[] knownPrefixes)
    {
        var trimmed = subject.TrimStart();
        return knownPrefixes.Any(p => trimmed.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ? trimmed : prefix + trimmed;
    }
}
