using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

public sealed partial class FolderViewModel(MailFolder folder, int depth) : ObservableObject
{
    public string Id => folder.Id;
    /// <summary>
    /// Standard folders use the interface language; the server names them in the mailbox's language, which can
    /// differ from the language chosen in Postacı.
    /// </summary>
    public string DisplayName => WellKnown switch
    {
        WellKnownFolder.Inbox => Strings.Folder_Inbox,
        WellKnownFolder.Drafts => Strings.Folder_Drafts,
        WellKnownFolder.SentItems => Strings.Folder_SentItems,
        WellKnownFolder.DeletedItems => Strings.Folder_DeletedItems,
        WellKnownFolder.JunkEmail => Strings.Folder_JunkEmail,
        WellKnownFolder.Outbox => Strings.Folder_Outbox,
        _ => folder.DisplayName,
    };
    public int Depth => depth;
    public WellKnownFolder WellKnown => folder.WellKnown;

    /// <summary>Folders whose list should show recipients rather than the sender.</summary>
    public bool ShowsRecipients => WellKnown is WellKnownFolder.SentItems or WellKnownFolder.Drafts or WellKnownFolder.Outbox;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnreadText), nameof(HasUnread), nameof(AccessibleName))]
    private int _unreadCount = folder.UnreadCount;

    [ObservableProperty]
    private int _totalCount = folder.TotalCount;

    /// <summary>The folder that holds this one; null at the top.</summary>
    public FolderViewModel? Parent { get; private set; }

    private IReadOnlyList<FolderViewModel> _descendants = [];

    public bool HasChildren => folder.Children.Count > 0;

    /// <summary>Its subfolders are listed under it (a folder without any counts as open).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnreadText), nameof(HasUnread), nameof(AccessibleName), nameof(ChevronGlyph), nameof(ToggleLabel))]
    private bool _isExpanded = true;

    /// <summary>Unread mail that counts here: none in Sent Items and Outbox.</summary>
    private int OwnUnread => WellKnown is WellKnownFolder.SentItems or WellKnownFolder.Outbox ? 0 : UnreadCount;

    /// <summary>The count on the row: a closed folder adds its subfolders' unread mail, which is out of sight.</summary>
    private int ShownUnread => OwnUnread + (IsExpanded ? 0 : _descendants.Sum(d => d.OwnUnread));

    public bool HasUnread => ShownUnread > 0;
    public string UnreadText => HasUnread ? ShownUnread.ToString() : "";

    /// <summary>Down while closed, up while open, as the subitems of Windows' navigation menus.</summary>
    public string ChevronGlyph => IsExpanded ? "" : "";

    public string ToggleLabel => IsExpanded ? Strings.Folder_Collapse : Strings.Folder_Expand;

    public string AccessibleName => AccessibleText.Join(DisplayName,
        HasChildren ? (IsExpanded ? Strings.A11y_Expanded : Strings.A11y_Collapsed) : null,
        HasUnread ? Loc.Format(Strings.A11y_UnreadCount, ShownUnread) : null);
    public override string ToString() => AccessibleName;

    /// <summary>Is under <paramref name="folder"/>, however deep.</summary>
    public bool IsInside(FolderViewModel folder)
    {
        for (var p = Parent; p is not null; p = p.Parent)
            if (p == folder) return true;
        return false;
    }

    private void SetDescendants(FolderViewModel? parent, IReadOnlyList<FolderViewModel> descendants)
    {
        Parent = parent;
        _descendants = descendants;
        // A closed folder's count follows its subfolders'.
        foreach (var d in descendants)
        {
            d.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(UnreadCount) || IsExpanded) return;
                OnPropertyChanged(nameof(UnreadText));
                OnPropertyChanged(nameof(HasUnread));
                OnPropertyChanged(nameof(AccessibleName));
            };
        }
    }

    /// <summary>Segoe Fluent Icons glyph.</summary>
    public string Glyph => WellKnown switch
    {
        WellKnownFolder.Inbox => "",
        WellKnownFolder.Drafts => "",
        WellKnownFolder.SentItems => "",
        WellKnownFolder.DeletedItems => "",
        WellKnownFolder.JunkEmail => "",
        WellKnownFolder.Outbox => "",
        _ => "",
    };

    /// <summary>The tree as a list, each folder followed by its subfolders.</summary>
    public static List<FolderViewModel> Flatten(IEnumerable<MailFolder> folders) => Flatten(folders, null, 0);

    private static List<FolderViewModel> Flatten(IEnumerable<MailFolder> folders, FolderViewModel? parent, int depth)
    {
        var list = new List<FolderViewModel>();
        foreach (var f in folders)
        {
            var folder = new FolderViewModel(f, depth);
            var below = Flatten(f.Children, folder, depth + 1);
            folder.SetDescendants(parent, below);
            list.Add(folder);
            list.AddRange(below);
        }
        return list;
    }
}

/// <summary>A row of the message list: a single message, or a conversation when <see cref="Conversation"/> is set.</summary>
public sealed partial class MessageItemViewModel(MailSummary summary, bool showRecipients) : ObservableObject
{
    public MailSummary Summary { get; private set; } = summary;

    /// <summary>Current id; the change key is refreshed after updates. For a conversation, its newest item here.</summary>
    public EwsItemId Id { get; set; } = summary.ItemId;

    /// <summary>The conversation this row stands for; null for a plain message.</summary>
    public ConversationSummary? Conversation { get; private set; }

    /// <summary>A conversation's newest message's sender in this folder, when known: whose initials its row shows.</summary>
    public MailboxAddress? LatestSender { get; private set; }

    /// <summary>Every item the row covers in the current folder; actions (delete, move, read) apply to all of them.</summary>
    public IReadOnlyList<EwsItemId> ItemIds => Conversation?.ItemIds ?? [Id];

    /// <summary>
    /// The folder a result of a search in all folders is in (shown on its row); null for rows of the open folder.
    /// </summary>
    public FolderViewModel? ResultFolder { get; init; }

    public bool HasResultFolder => ResultFolder is not null;
    public string ResultFolderName => ResultFolder?.DisplayName ?? "";
    public string ResultFolderGlyph => ResultFolder?.Glyph ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnread), nameof(CountStyle), nameof(CountTextStyle))]
    private bool _isRead = summary.IsRead;

    public bool IsUnread => !IsRead;

    private int _conversationUnread;

    /// <summary>Unread items behind the row (0 or 1 for a message).</summary>
    public int UnreadItems => IsRead ? 0 : Conversation is null ? 1 : Math.Max(1, _conversationUnread);

    /// <summary>Marks the row read or unread; a conversation marked unread counts all of its items as unread.</summary>
    public void SetRead(bool isRead)
    {
        if (!isRead && Conversation is not null) _conversationUnread = ItemIds.Count;
        IsRead = isRead;
    }

    /// <summary>
    /// Messages in the whole conversation (including sent replies, each message once however many folders hold a
    /// copy); for a plain message 1.
    /// </summary>
    public int MessageCount { get; private set; } = 1;

    /// <summary>The conversation's message count, shown when more than one.</summary>
    public string CountText => MessageCount > 1 ? MessageCount.ToString() : "";
    public bool HasCount => CountText.Length > 0;

    /// <summary>The App.xaml styles of the count: in the accent color while the conversation has unread messages.</summary>
    public string CountStyle => IsUnread ? "ConversationCountUnreadStyle" : "ConversationCountStyle";
    public string CountTextStyle => IsUnread ? "ConversationCountUnreadTextStyle" : "ConversationCountTextStyle";

    /// <summary>Conversation rows keep a column for the chevron so their text lines up, opened or not.</summary>
    public bool HasExpanderColumn => Conversation is not null;

    /// <summary>A conversation with several messages can be opened up in the list.</summary>
    public bool CanExpand => Conversation is not null && MessageCount > 1;

    /// <summary>The conversation is open in the list (its chevron turned down, its messages under it).</summary>
    [ObservableProperty] private bool _isExpanded;

    /// <summary>For a message shown under its conversation: that conversation's row.</summary>
    public MessageItemViewModel? Parent { get; private init; }

    public bool IsChild => Parent is not null;
    /// <summary>
    /// Messages under a conversation are indented and repeat neither the subject nor the chevron space: the chevron's
    /// width (so they would line up with the conversation) plus as much again, so they sit visibly inside it.
    /// </summary>
    public double IndentWidth => IsChild ? 48 : 0;
    public bool ShowSubject => !IsChild;

    public bool HasPreview => Preview.Length > 0;

    /// <summary>
    /// A conversation row. <paramref name="newest"/> (the conversation's newest message in this folder, when known)
    /// supplies the preview, the id replies and actions start from, and the sender of a one-person conversation.
    /// <paramref name="messageCount"/> is the deduplicated count; without it the server's count (which counts each
    /// copy) is used.
    /// </summary>
    public static MessageItemViewModel ForConversation(ConversationSummary c, bool showRecipients, MailSummary? newest = null, int? messageCount = null)
    {
        var people = showRecipients ? c.Recipients : c.Senders;
        var from = people.Count > 1 || newest?.From is null
            ? (people.Count > 0 ? new MailboxAddress(string.Join(", ", people), "") : newest?.From)
            : newest.From;
        var summary = new MailSummary(
            newest?.ItemId ?? c.ItemIds.FirstOrDefault() ?? new EwsItemId("", null),
            c.Topic,
            from,
            showRecipients ? string.Join(", ", people) : "",
            c.LastDelivery,
            c.UnreadCount == 0,
            c.HasAttachments,
            c.Importance,
            newest?.Preview ?? "",
            newest?.ItemClass ?? "IPM.Conversation");
        return new MessageItemViewModel(summary, showRecipients)
        {
            Conversation = c,
            LatestSender = newest?.From,
            MessageCount = messageCount ?? c.GlobalMessageCount,
            _conversationUnread = c.UnreadCount,
        };
    }

    /// <summary>
    /// Brings a conversation row up to date with <paramref name="fresh"/> (the same conversation as listed now) in
    /// place, so a selected or opened row stays selected and opened while its count, preview and state change.
    /// </summary>
    public void UpdateConversation(MessageItemViewModel fresh)
    {
        Summary = fresh.Summary;
        Id = fresh.Id;
        Conversation = fresh.Conversation;
        LatestSender = fresh.LatestSender;
        MessageCount = fresh.MessageCount;
        _conversationUnread = fresh._conversationUnread;
        IsRead = fresh.IsRead;
        OnPropertyChanged(string.Empty); // everything the row shows may have changed
    }

    /// <summary>One message of an opened conversation, shown under <paramref name="parent"/>.</summary>
    public static MessageItemViewModel ForThreadMessage(ThreadMessage m, MessageItemViewModel parent) =>
        new(new MailSummary(m.ItemId, m.Subject, m.From, string.Join("; ", m.To.Select(t => t.Display)),
                m.Received ?? DateTimeOffset.MinValue, m.IsRead, false, Importance.Normal, m.Preview, m.ItemClass),
            showRecipients: false)
        { Parent = parent };

    /// <summary>
    /// A faint stand-in row under a conversation opened while its messages are on their way: the conversation opens at
    /// once and the rows take their place when they arrive. It can't be selected.
    /// </summary>
    public static MessageItemViewModel ForPlaceholder(MessageItemViewModel parent) =>
        new(new MailSummary(new EwsItemId("", null), "", null, "", DateTimeOffset.MinValue, true, false, Importance.Normal, "", "IPM.Note"),
            showRecipients: false)
        { Parent = parent, IsPlaceholder = true };

    public bool IsPlaceholder { get; private init; }

    public string Sender => showRecipients
        ? (Summary.DisplayTo.Length > 0 ? Summary.DisplayTo : Strings.Mail_NoRecipient)
        : Summary.From?.Display ?? Strings.Mail_NoSender;

    /// <summary>
    /// The address whose photo the row shows: the sender's; for a conversation of several people (whose row shows
    /// their names joined), its newest message's sender. None in folders that list recipients.
    /// </summary>
    public string? PhotoAddress => showRecipients ? null
        : !string.IsNullOrEmpty(Summary.From?.Address) ? Summary.From.Address
        : string.IsNullOrEmpty(LatestSender?.Address) ? null : LatestSender.Address;

    /// <summary>
    /// The name the row's initials come from: the sender, or a conversation's newest sender; not the joined names,
    /// whose first and last words belong to two people.
    /// </summary>
    public string AvatarName => !showRecipients && !string.IsNullOrWhiteSpace(LatestSender?.Display) ? LatestSender.Display : Sender;

    /// <summary>What picks the initials color: the sender's address, else the name the initials come from.</summary>
    public string AvatarKey => PhotoAddress ?? AvatarName;

    public string Subject => string.IsNullOrWhiteSpace(Summary.Subject) ? Strings.Common_NoSubject : Summary.Subject;
    public string Preview => Summary.Preview.ReplaceLineEndings(" ");
    public string DateText => MailFormat.ListDate(Summary.Received, underOwnDay: !IsChild);
    public bool HasAttachments => Summary.HasAttachments;
    public bool IsHighImportance => Summary.Importance == Importance.High;
    public bool IsMeeting => Summary.ItemClass.StartsWith("IPM.Schedule.Meeting", StringComparison.OrdinalIgnoreCase);
    public bool IsMeetingCancellation => Summary.ItemClass.StartsWith("IPM.Schedule.Meeting.Canceled", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the row shows, in reading order, with the state its icons and accent bar carry.</summary>
    public string AccessibleName => IsPlaceholder ? Strings.Mail_LoadingMessage : AccessibleText.Join(
        IsUnread ? Strings.A11y_Unread : null,
        Sender,
        ShowSubject ? Subject : null,
        DateText,
        HasCount ? Loc.Count(MessageCount, Strings.A11y_MessageCount_One, Strings.A11y_MessageCount) : null,
        IsMeetingCancellation ? Strings.A11y_MeetingCancellation
            : MeetingReply.ResponseOf(Summary.ItemClass) is not null ? Strings.A11y_MeetingResponse
            : IsMeeting ? Strings.A11y_MeetingInvitation : null,
        HasAttachments ? Strings.A11y_HasAttachments : null,
        IsHighImportance ? Strings.A11y_HighImportance : null,
        ResultFolder is { } folder ? Loc.Format(Strings.A11y_InFolder, folder.DisplayName) : null);

    public override string ToString() => AccessibleName;
}

public sealed class AttachmentViewModel(AttachmentInfo info)
{
    public AttachmentInfo Info { get; } = info;
    public string Name => Info.Name;
    public string SizeText => Info.Size > 0 ? MailFormat.FileSize(Info.Size) : "";
    public override string ToString() => AccessibleText.Join(Name, SizeText);

    public FileKind Kind => FileKinds.Of(Info.Name, Info.IsItemAttachment);
}

/// <summary>The message shown in the reading pane.</summary>
public sealed partial class MessageDetailViewModel : ObservableObject
{
    private const long MaxInlineImageBytes = 15 * 1024 * 1024;
    private string _body;

    /// <summary>The conversation's messages (newest first), or null for a single message.</summary>
    private readonly IReadOnlyList<ThreadMessage>? _thread;

    /// <summary>The whole conversation as one document, or null for a single message.</summary>
    private string? _threadHtml;

    /// <summary>Inline pictures loaded into the conversation (cid, data URI), applied again when it is rebuilt.</summary>
    private readonly List<(string ContentId, string Data)> _inlineImages = [];

    /// <param name="thread">The conversation's messages (newest first); with more than one, they are shown instead of
    /// <paramref name="detail"/>'s body. <paramref name="detail"/> stays the message that replies and attachments use.</param>
    public MessageDetailViewModel(MailDetail detail, bool allowRemoteContent = false, IReadOnlyList<ThreadMessage>? thread = null)
    {
        Detail = detail;
        _allowRemoteContent = allowRemoteContent;
        _body = detail.Body;
        ThreadCount = thread?.Count ?? 1;
        if (ThreadCount > 1)
        {
            _thread = thread;
            _threadHtml = MailFormat.BuildThreadHtml(thread!);
        }
        Attachments = detail.Attachments
            .Where(a => !(a.IsInline && MailFormat.ReferencesContentId(detail.Body, a.ContentId)))
            .Select(a => new AttachmentViewModel(a))
            .ToList();
        HasBlockedContent = _threadHtml is not null
            ? MailFormat.HasRemoteContent(_threadHtml)
            : detail.IsHtml && MailFormat.HasRemoteContent(detail.Body);
    }

    public int ThreadCount { get; }
    public bool IsThread => ThreadCount > 1;
    public string ThreadText => IsThread ? Loc.Count(ThreadCount, Strings.Mail_ThreadCount_One, Strings.Mail_ThreadCount) : "";

    /// <summary>The conversation's older read messages are shown folded (see <see cref="MailFormat.BuildThreadHtml"/>).</summary>
    public bool CanExpandThread => _thread is { } thread && !_threadExpanded
        && thread.Where((m, i) => !MailFormat.IsOpenInThread(m, i, expandAll: false)).Any();

    private bool _threadExpanded;

    /// <summary>Opens every message of the conversation.</summary>
    [RelayCommand]
    private void ExpandThread()
    {
        if (_thread is null || _threadExpanded) return;
        _threadExpanded = true;
        var html = MailFormat.BuildThreadHtml(_thread, expandAll: true);
        foreach (var (contentId, data) in _inlineImages) html = MailFormat.ReplaceContentId(html, contentId, data);
        _threadHtml = html;
        OnPropertyChanged(nameof(CanExpandThread));
        OnPropertyChanged(nameof(DisplayHtml));
    }

    /// <summary>The attachments' number and total size, over them when there are several: "2 ek · 353,3 KB".</summary>
    public string AttachmentSummary
    {
        get
        {
            var count = Loc.Count(Attachments.Count, Strings.Mail_AttachmentCount_One, Strings.Mail_AttachmentCount);
            var size = Attachments.Sum(a => Math.Max(0, a.Info.Size));
            return size > 0 ? $"{count} · {MailFormat.FileSize(size)}" : count;
        }
    }

    public bool HasSeveralAttachments => Attachments.Count > 1;

    public MailDetail Detail { get; }
    public string Subject => string.IsNullOrWhiteSpace(Detail.Subject) ? Strings.Common_NoSubject : Detail.Subject;

    /// <summary>The title over the reading pane: a conversation's topic as the list shows it (no "RE:" or "FW:").</summary>
    public string HeaderSubject => IsThread ? MailFormat.ConversationTopic(Subject) : Subject;
    public string FromName => Detail.From?.Display ?? "";
    public string FromAddress => Detail.From?.Address ?? "";
    public string AvatarKey => string.IsNullOrEmpty(Detail.From?.Address) ? FromName : Detail.From.Address;
    public string ToText => string.Join("; ", Detail.To.Select(m => m.Display));
    public string CcText => string.Join("; ", Detail.Cc.Select(m => m.Display));
    public bool HasCc => Detail.Cc.Count > 0;
    public string DateText => MailFormat.LongDate(Detail.Received ?? Detail.Sent);
    public string HeaderDateText => MailFormat.HeaderDate(Detail.Received ?? Detail.Sent);
    public bool IsHighImportance => Detail.Importance == Importance.High;
    public IReadOnlyList<AttachmentViewModel> Attachments { get; }
    public bool HasAttachments => Attachments.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayHtml), nameof(ShowRemoteContentBanner))]
    private bool _allowRemoteContent;

    public bool HasBlockedContent { get; }
    public bool ShowRemoteContentBanner => HasBlockedContent && !AllowRemoteContent;

    /// <summary>The body for the reading pane, with a header that only printing shows (subject, from, to, date).</summary>
    public string DisplayHtml => MailFormat.AddPrintHeader(
        _threadHtml is { } thread
            ? MailFormat.PrepareForDisplay(thread, true, AllowRemoteContent)
            : MailFormat.PrepareForDisplay(_body, Detail.IsHtml, AllowRemoteContent),
        PrintHeader);

    /// <summary>
    /// What a printout starts with: the subject; for a single message also who sent it, to whom and when (a
    /// conversation's messages each print their own).
    /// </summary>
    private string PrintHeader => MailFormat.PrintHeader(HeaderSubject, IsThread ? [] :
    [
        (Strings.Mail_FromLabel, string.IsNullOrEmpty(FromAddress) || FromAddress == FromName ? FromName : $"{FromName} <{FromAddress}>"),
        (Strings.Mail_ToLabel, ToText),
        (Strings.Mail_CcLabel, CcText),
        (Strings.Mail_DateLabel, DateText),
    ]);

    /// <summary>Replaces cid: references with data: URIs so embedded images render.</summary>
    public async Task LoadInlineImagesAsync(EwsClient client, CancellationToken ct)
    {
        if (!Detail.IsHtml) return;
        long loaded = 0;
        foreach (var attachment in Detail.Attachments.Where(a => !a.IsItemAttachment && MailFormat.ReferencesContentId(_body, a.ContentId)))
        {
            if (loaded + attachment.Size > MaxInlineImageBytes) break;
            try
            {
                var content = await client.GetAttachmentAsync(attachment, ct);
                loaded += content.Content.Length;
                var type = content.ContentType ?? attachment.ContentType ?? "image/png";
                AddInlineImage(attachment.ContentId!, $"data:{type};base64,{Convert.ToBase64String(content.Content)}");
            }
            catch (EwsException)
            {
                // A missing inline image should not prevent the message from showing.
            }
        }
        OnPropertyChanged(nameof(DisplayHtml));
    }

    /// <summary>The pictures in the body, loaded: content id and data URI (kept with the message, see <see cref="ReadingCache"/>).</summary>
    public IReadOnlyList<(string ContentId, string Data)> InlineImages => _inlineImages;

    /// <summary>Puts pictures loaded before (<see cref="InlineImages"/> of this message) into the body.</summary>
    public void ApplyInlineImages(IEnumerable<(string ContentId, string Data)> images)
    {
        foreach (var (contentId, data) in images) AddInlineImage(contentId, data);
        OnPropertyChanged(nameof(DisplayHtml));
    }

    private void AddInlineImage(string contentId, string data)
    {
        _body = MailFormat.ReplaceContentId(_body, contentId, data);
        if (_threadHtml is not null) _threadHtml = MailFormat.ReplaceContentId(_threadHtml, contentId, data);
        _inlineImages.Add((contentId, data));
    }
}
