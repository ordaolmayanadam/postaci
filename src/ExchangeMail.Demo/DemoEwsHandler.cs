using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace ExchangeMail.Demo;

/// <summary>
/// Answers the EWS operations Postacı sends from a <see cref="DemoMailbox"/>, in memory. Reading, marking read,
/// moving, deleting, marking or emptying a whole folder, creating events (also recurring ones) and changing them (subject, location, times; also of a
/// whole series) and saving drafts (with their files) change the mailbox; everything else (sending, responding)
/// succeeds without effect.
/// </summary>
public sealed class DemoEwsHandler(DemoMailbox mailbox) : HttpMessageHandler
{
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace TNs = "http://schemas.microsoft.com/exchange/services/2006/types";
    private static readonly XNamespace MNs = "http://schemas.microsoft.com/exchange/services/2006/messages";

    private readonly Lock _lock = new();

    public DemoMailbox Mailbox { get; } = mailbox;

    /// <summary>A server address for the client; requests never leave the process.</summary>
    public static Uri EwsUrl { get; } = new("https://mail.demo.example/EWS/Exchange.asmx");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var envelope = XDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        var operation = envelope.Root!.Element(Soap + "Body")!.Elements().First();

        // The streaming connection stays open and reports only mail that arrives (see Arrive), like a quiet mailbox.
        if (operation.Name.LocalName == "GetStreamingEvents")
        {
            var stream = new EventStream(closed => { lock (_lock) _streams.Remove(closed); });
            lock (_lock) _streams.Add(stream);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        }

        XElement body;
        lock (_lock) body = Answer(operation);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Envelope(body), Encoding.UTF8, "text/xml") };
    }

    private static string Envelope(XElement body) =>
        new XDocument(new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "s", Soap), new XAttribute(XNamespace.Xmlns + "t", TNs), new XAttribute(XNamespace.Xmlns + "m", MNs),
            new XElement(Soap + "Body", body))).ToString(SaveOptions.DisableFormatting);

    #region Arriving mail

    private readonly List<EventStream> _streams = [];
    private readonly Queue<string> _arrived = new();
    private int _arrivals;

    /// <summary>
    /// A new unread message reaches the inbox (--demo-incoming), and the open streaming connections report it as a
    /// server does. Only the last <paramref name="keep"/> arrivals stay, so a run of hours keeps the mailbox the same
    /// size.
    /// </summary>
    public void Arrive(int keep)
    {
        var events = new List<XElement>();
        List<EventStream> streams;
        lock (_lock)
        {
            var message = Mailbox.NewArrival(++_arrivals);
            Mailbox.Messages.Add(message);
            _arrived.Enqueue(message.Id);
            events.Add(MailEvent("NewMailEvent", message.Id, message.FolderId));
            while (_arrived.Count > keep)
            {
                // Gone already when the user deleted it for good; elsewhere (moved, deleted) it goes from there.
                if (Mailbox.Messages.FirstOrDefault(m => m.Id == _arrived.Peek()) is { } old)
                {
                    Mailbox.Messages.Remove(old);
                    events.Add(MailEvent("DeletedEvent", old.Id, old.FolderId));
                }
                _arrived.Dequeue();
            }
            streams = [.. _streams];
        }

        var data = Encoding.UTF8.GetBytes(Envelope(Response(M("GetStreamingEvents"),
            [Success("GetStreamingEvents", M("Notifications", M("Notification", T("SubscriptionId", "demo-subscription"), events)))])));
        foreach (var stream in streams) stream.Write(data);

        static XElement MailEvent(string kind, string id, string folderId) =>
            T(kind, T("TimeStamp", Utc(DateTimeOffset.Now)), ItemId(id), T("ParentFolderId", new XAttribute("Id", folderId)));
    }

    #endregion

    private XElement Answer(XElement op) => op.Name.LocalName switch
    {
        "GetFolder" => Response(op, op.Element(MNs + "FolderIds")!.Elements().Select(GetFolder)),
        "FindFolder" => Response(op, [Success(op, M("RootFolder", new XAttribute("IncludesLastItemInRange", true),
            T("Folders", Mailbox.Folders.Where(f => f.ParentId is not null).Select(FolderElement))))]),
        "FindItem" => Response(op, [FindItem(op)]),
        "GetItem" => Response(op, op.Element(MNs + "ItemIds")!.Elements().Select(id => GetItem(op, ItemKey(id)))),
        "FindConversation" => FindConversation(op),
        "GetConversationItems" => Response(op, op.Element(MNs + "Conversations")!.Elements().Select(c => GetConversation(op, Id(c.Element(TNs + "ConversationId")!)))),
        "UpdateItem" => Response(op, op.Descendants(TNs + "ItemChange").Select(c => UpdateItem(op, c))),
        "DeleteItem" => Response(op, op.Element(MNs + "ItemIds")!.Elements().Select(id => DeleteItem(op, ItemKey(id)))),
        "MoveItem" => Response(op, op.Element(MNs + "ItemIds")!.Elements()
            .Select(id => MoveItem(op, Id(id), Id(op.Element(MNs + "ToFolderId")!.Elements().First())))),
        "CreateItem" => Response(op, [op.Element(MNs + "Items")?.Elements().FirstOrDefault() is { Name.LocalName: "AcceptItem" or "TentativelyAcceptItem" or "DeclineItem" or "RemoveItem" } answer
            ? Respond(op, answer)
            : op.Element(MNs + "Items")?.Element(TNs + "CalendarItem") is { } calendarItem
                ? Success(op, M("Items", T("CalendarItem", ItemId(CreateEvents(calendarItem)))))
            : op.Element(MNs + "Items")?.Element(TNs + "Contact") is { } contactItem
                ? Success(op, M("Items", T("Contact", ItemId(CreateContact(contactItem)))))
                : CreateDraft(op)]),
        "MarkAllItemsAsRead" => Response(op, op.Element(MNs + "FolderIds")!.Elements().Select(id => MarkAllRead(op, Id(id)))),
        "EmptyFolder" => Response(op, op.Element(MNs + "FolderIds")!.Elements().Select(id => EmptyFolder(op, Id(id)))),
        "SendItem" =>Response(op, op.Element(MNs + "ItemIds")!.Elements().Select(id => SendDraft(op, Id(id)))),
        "DeleteAttachment" => Response(op, op.Element(MNs + "AttachmentIds")!.Elements().Select(a => DeleteAttachment(op, Id(a)))),
        "CreateAttachment" => Response(op, CreateAttachments(op)),
        "GetAttachment" => Response(op, op.Element(MNs + "AttachmentIds")!.Elements().Select(a => GetAttachment(op, Id(a)))),
        "ResolveNames" => Response(op, [ResolveNames(op)]),
        "GetUserAvailabilityRequest" => Availability(op),
        "GetMailTips" => MailTips(op),
        "ExpandDL" => ExpandDL(op),
        "GetUserOofSettingsRequest" => M("GetUserOofSettingsResponse", ResponseMessage("ResponseMessage"),
            T("OofSettings", T("OofState", "Disabled"), T("ExternalAudience", "Known"),
                T("Duration", T("StartTime", Utc(Mailbox.Now)), T("EndTime", Utc(Mailbox.Now.AddDays(1)))),
                T("InternalReply", T("Message", "")), T("ExternalReply", T("Message", "")))),
        "SetUserOofSettingsRequest" => M("SetUserOofSettingsResponse", ResponseMessage("ResponseMessage")),
        "Subscribe" => Response(op, [Success(op, M("SubscriptionId", "demo-subscription"))]),
        "GetReminders" => GetReminders(op),
        "PerformReminderAction" => PerformReminderAction(op),
        _ => Response(op, [Error(op, "ErrorInvalidOperation", "The demo mailbox does not support " + op.Name.LocalName + ".")]),
    };

    #region Folders

    private XElement GetFolder(XElement id)
    {
        var key = Id(id) == "msgfolderroot" ? "root" : Id(id);
        var folder = Mailbox.Folders.FirstOrDefault(f => f.Id == key);
        return folder is null
            ? Error("GetFolder", "ErrorFolderNotFound", "The folder does not exist.")
            : Success("GetFolder", M("Folders", FolderElement(folder)));
    }

    private XElement FolderElement(DemoFolder folder)
    {
        var messages = Mailbox.Messages.Where(m => m.FolderId == folder.Id).ToList();
        return T("Folder",
            T("FolderId", new XAttribute("Id", folder.Id)),
            folder.ParentId is null ? null : T("ParentFolderId", new XAttribute("Id", folder.ParentId)),
            T("FolderClass", "IPF.Note"),
            T("DisplayName", folder.Name),
            T("TotalCount", messages.Count),
            T("UnreadCount", messages.Count(m => !m.IsRead)));
    }

    #endregion

    #region Items

    private XElement FindItem(XElement op)
    {
        var parent = op.Element(MNs + "ParentFolderIds")!.Elements().First();
        if (op.Element(MNs + "CalendarView") is { } view)
        {
            var start = DateTimeOffset.Parse((string)view.Attribute("StartDate")!, CultureInfo.InvariantCulture);
            var end = DateTimeOffset.Parse((string)view.Attribute("EndDate")!, CultureInfo.InvariantCulture);
            var events = Mailbox.Events.Where(e => e.Start < end && e.End > start).Select(EventElement);
            return Success(op, M("RootFolder", new XAttribute("TotalItemsInView", events.Count()), new XAttribute("IncludesLastItemInRange", true),
                T("Items", events)));
        }

        var query = ((string?)op.Element(MNs + "QueryString"))?.Trim();
        var (offset, size) = Paging(op);
        if (Id(parent) == "contacts")
        {
            var contacts = Mailbox.Contacts.Where(c => Matches(query, c.Person.Name, c.Person.Address, c.Company)).ToList();
            return Page(contacts.Skip(offset).Take(size).Select(ContactElement), contacts.Count, offset);
        }

        var messages = Mailbox.Messages.Where(m => m.FolderId == Id(parent) && MessageMatches(query, m))
            .OrderByDescending(m => m.Received).ToList();
        return Page(messages.Skip(offset).Take(size).Select(m => MessageElement(m, withBody: false)), messages.Count, offset);

        XElement Page(IEnumerable<XElement> items, int total, int from)
        {
            var list = items.ToList();
            return Success(op, M("RootFolder",
                new XAttribute("TotalItemsInView", total),
                new XAttribute("IndexedPagingOffset", from + list.Count),
                new XAttribute("IncludesLastItemInRange", from + list.Count >= total),
                T("Items", list)));
        }
    }

    private XElement GetItem(XElement op, string id)
    {
        if (Mailbox.Messages.FirstOrDefault(m => m.Id == id) is { } message)
            return Success(op, M("Items", MessageElement(message, withBody: true)));
        if (Mailbox.Events.FirstOrDefault(e => e.Id == id) is { } calendarItem)
            return Success(op, M("Items", EventElement(calendarItem)));
        if (SeriesMaster(id) is { } master)
            return Success(op, M("Items", EventElement(master)));
        if (Mailbox.Contacts.FirstOrDefault(c => c.Id == id) is { } contact)
            return Success(op, M("Items", ContactElement(contact)));
        return Error(op, "ErrorItemNotFound", "The item does not exist.");
    }

    private XElement UpdateItem(XElement op, XElement change)
    {
        var id = Id(change.Element(TNs + "ItemId")!);
        if (Mailbox.Messages.FirstOrDefault(m => m.Id == id) is { } message)
        {
            if (change.Descendants(TNs + "IsRead").FirstOrDefault() is { } isRead) message.IsRead = (bool)isRead;
            if (message.FolderId == "drafts") UpdateDraft(message, change);
        }

        var index = Mailbox.Events.FindIndex(e => e.Id == id);
        if (index >= 0) Mailbox.Events[index] = Changed(Mailbox.Events[index], change);
        else if (SeriesMaster(id) is { } master)
        {
            // The series' new start and end move every occurrence by the same time and give it the new duration.
            var updated = Changed(master, change);
            var shift = updated.Start - master.Start;
            for (var i = 0; i < Mailbox.Events.Count; i++)
            {
                var e = Mailbox.Events[i];
                if (e.SeriesId != master.SeriesId) continue;
                Mailbox.Events[i] = e with
                {
                    Subject = updated.Subject, Location = updated.Location,
                    Start = e.Start + shift, End = e.Start + shift + (updated.End - updated.Start),
                };
            }
        }
        return Success(op, M("Items", T("Message", ItemId(id))));
    }

    /// <summary>The event with the subject, location and times an UpdateItem change sets.</summary>
    private static DemoEvent Changed(DemoEvent e, XElement change)
    {
        string? Value(string name) => (string?)change.Descendants(TNs + name).FirstOrDefault();
        DateTimeOffset Time(string name, DateTimeOffset current) =>
            Value(name) is { } v ? DateTimeOffset.Parse(v, CultureInfo.InvariantCulture).ToOffset(current.Offset) : current;
        return e with
        {
            Subject = Value("Subject") ?? e.Subject,
            Location = Value("Location") ?? e.Location,
            Start = Time("Start", e.Start),
            End = Time("End", e.End),
        };
    }

    private const string SeriesPrefix = "series:";

    /// <summary>
    /// The id an element names: an item's own id, or for a RecurringMasterItemId the series of the occurrence, whose
    /// first occurrence stands for the series (as Exchange's recurring master does).
    /// </summary>
    private string ItemKey(XElement element)
    {
        if (element.Name.LocalName != "RecurringMasterItemId") return Id(element);
        var occurrenceId = (string?)element.Attribute("OccurrenceId");
        var series = Mailbox.Events.FirstOrDefault(e => e.Id == occurrenceId)?.SeriesId;
        return series is null ? "" : SeriesPrefix + series;
    }

    private DemoEvent? SeriesMaster(string id) =>
        id.StartsWith(SeriesPrefix, StringComparison.Ordinal)
            ? Mailbox.Events.Where(e => e.SeriesId == id[SeriesPrefix.Length..]).OrderBy(e => e.Start).FirstOrDefault() is { } first
                ? first with { Id = id }
                : null
            : null;

    private XElement DeleteItem(XElement op, string id)
    {
        if (Mailbox.Messages.FirstOrDefault(m => m.Id == id) is { } message)
        {
            if (message.FolderId == "deleteditems" || (string?)op.Attribute("DeleteType") == "HardDelete") Mailbox.Messages.Remove(message);
            else message.FolderId = "deleteditems";
        }
        Mailbox.Events.RemoveAll(e => e.Id == id || SeriesPrefix + e.SeriesId == id);
        return Success(op);
    }

    private XElement MarkAllRead(XElement op, string folderId)
    {
        foreach (var message in Mailbox.Messages.Where(m => m.FolderId == folderId)) message.IsRead = true;
        return Success(op);
    }

    /// <summary>The folder's messages are gone (the demo's Deleted Items and Junk Email have no subfolders).</summary>
    private XElement EmptyFolder(XElement op, string folderId)
    {
        Mailbox.Messages.RemoveAll(m => m.FolderId == folderId);
        return Success(op);
    }

    private XElement MoveItem(XElement op, string id, string folderId)
    {
        if (Mailbox.Messages.FirstOrDefault(m => m.Id == id) is { } message) message.FolderId = folderId;
        // A contact or a single event deleted to Deleted Items, and back to its own folder (Undo).
        else if (folderId == "deleteditems" && Mailbox.Contacts.FirstOrDefault(c => c.Id == id) is { } contact)
        {
            Mailbox.Contacts.Remove(contact);
            Mailbox.DeletedItems[id] = contact;
            return Success(op, M("Items", T("Contact", ItemId(id))));
        }
        else if (folderId == "deleteditems" && Mailbox.Events.FirstOrDefault(e => e.Id == id) is { } e)
        {
            Mailbox.Events.Remove(e);
            Mailbox.DeletedItems[id] = e;
            return Success(op, M("Items", T("CalendarItem", ItemId(id))));
        }
        else if (Mailbox.DeletedItems.Remove(id, out var deleted))
        {
            switch (deleted)
            {
                case DemoContact c when folderId == "contacts":
                    InsertContact(c);
                    return Success(op, M("Items", T("Contact", ItemId(id))));
                case DemoEvent ev when folderId == "calendar":
                    Mailbox.Events.Add(ev);
                    return Success(op, M("Items", T("CalendarItem", ItemId(id))));
                default:
                    Mailbox.DeletedItems[id] = deleted;
                    break;
            }
        }
        return Success(op, M("Items", T("Message", ItemId(id))));
    }

    private string CreateContact(XElement item)
    {
        string Value(string name) => (string?)item.Element(TNs + name) ?? "";
        string Entry(string list, string key) =>
            (string?)item.Element(TNs + list)?.Elements().FirstOrDefault(e => (string?)e.Attribute("Key") == key) ?? "";
        var contact = new DemoContact(Mailbox.NewId("contact"),
            new DemoPerson(Value("DisplayName"), Entry("EmailAddresses", "EmailAddress1"), Value("JobTitle"), Value("Department"),
                Entry("PhoneNumbers", "BusinessPhone"), Entry("PhoneNumbers", "MobilePhone"), ""), Value("CompanyName"));
        InsertContact(contact);
        return contact.Id;
    }

    /// <summary>Contacts are listed by name.</summary>
    private void InsertContact(DemoContact contact)
    {
        var at = Mailbox.Contacts.FindIndex(o => string.Compare(o.Person.Name, contact.Person.Name, StringComparison.CurrentCulture) > 0);
        Mailbox.Contacts.Insert(at < 0 ? Mailbox.Contacts.Count : at, contact);
    }

    private XElement GetAttachment(XElement op, string id)
    {
        var attachment = Mailbox.Messages.SelectMany(m => m.Attachments).FirstOrDefault(a => a.Id == id);
        if (attachment is null) return Error(op, "ErrorAttachmentNotFound", "The attachment does not exist.");
        return Success(op, M("Attachments", T("FileAttachment",
            T("AttachmentId", new XAttribute("Id", attachment.Id)),
            T("Name", attachment.Name),
            T("ContentType", attachment.ContentType),
            T("Content", Convert.ToBase64String(Encoding.UTF8.GetBytes("Postacı demo attachment"))))));
    }

    #region Drafts

    /// <summary>
    /// A draft in the Drafts folder: a new message as written, or a reply or forward as Exchange makes it, with the
    /// default recipients, the subject prefix and the original quoted under the new text (a forward keeps the files).
    /// </summary>
    private XElement CreateDraft(XElement op)
    {
        var item = op.Element(MNs + "Items")!.Elements().First();
        var newText = (string?)item.Element(TNs + "NewBodyContent") ?? "";
        var original = item.Element(TNs + "ReferenceItemId") is { } reference ? Mailbox.Messages.FirstOrDefault(m => m.Id == Id(reference)) : null;
        if (item.Name.LocalName != "Message" && original is null) return Error(op, "ErrorItemNotFound", "The item does not exist.");

        var draft = item.Name.LocalName switch
        {
            "ReplyToItem" => Draft(Prefixed("RE: ", original!.Subject), [original.From], [], Quoted(newText, original)),
            "ReplyAllToItem" => Draft(Prefixed("RE: ", original!.Subject),
                [original.From, .. original.To.Where(p => p != Mailbox.Me && p != original.From)],
                original.Cc.Where(p => p != Mailbox.Me).ToList(), Quoted(newText, original)),
            "ForwardItem" => Draft(Prefixed("FW: ", original!.Subject), [], [], Quoted(newText, original), original.Attachments),
            _ => Draft((string?)item.Element(TNs + "Subject") ?? "", People(item.Element(TNs + "ToRecipients")), People(item.Element(TNs + "CcRecipients")),
                (string?)item.Element(TNs + "Body") ?? ""),
        };
        Mailbox.Messages.Add(draft);
        return Success(op, M("Items", T("Message", ItemId(draft.Id))));

        DemoMessage Draft(string subject, IReadOnlyList<DemoPerson> to, IReadOnlyList<DemoPerson> cc, string body, IReadOnlyList<DemoAttachment>? files = null) => new()
        {
            Id = Mailbox.NewId("draft"),
            FolderId = "drafts",
            // Replies and forwards stay in the original's conversation, as in Exchange.
            ConversationId = original?.ConversationId ?? Mailbox.NewId("conversation"),
            Subject = subject,
            From = Mailbox.Me,
            To = to,
            Cc = cc,
            Received = DateTimeOffset.Now,
            BodyHtml = body,
            Attachments = files ?? [],
        };

        static string Prefixed(string prefix, string subject) =>
            subject.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? subject : prefix + subject;
    }

    /// <summary>A reply's or forward's body: the new text, then the original introduced as Outlook does, in one document.</summary>
    private static string Quoted(string newText, DemoMessage original)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        return "<html><body>" + Inner(newText) + "<hr><p><b>From:</b> " + E(original.From.Name) + "<br><b>Sent:</b> "
               + E(original.Received.ToString("f", CultureInfo.CurrentCulture)) + "<br><b>To:</b> "
               + E(string.Join("; ", original.To.Select(p => p.Name))) + "<br><b>Subject:</b> " + E(original.Subject) + "</p>"
               + Inner(original.BodyHtml) + "</body></html>";

        // What is inside <body>, for HTML given as a whole document.
        static string Inner(string html) =>
            System.Text.RegularExpressions.Regex.Match(html, "<body[^>]*>(.*)</body>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                is { Success: true } m ? m.Groups[1].Value : html;
    }

    /// <summary>A draft's subject, importance, body and recipients from an UpdateItem change (set or deleted fields).</summary>
    private void UpdateDraft(DemoMessage draft, XElement change)
    {
        foreach (var set in change.Descendants(TNs + "SetItemField"))
        {
            var value = set.Element(TNs + "Message")?.Elements().FirstOrDefault();
            switch (value?.Name.LocalName)
            {
                case "Subject": draft.Subject = (string)value; break;
                case "Importance": draft.Importance = (string)value; break;
                case "Body": draft.BodyHtml = (string)value; break;
                case "ToRecipients": draft.To = People(value); break;
                case "CcRecipients": draft.Cc = People(value); break;
            }
        }
        foreach (var field in change.Descendants(TNs + "DeleteItemField").Select(d => (string?)d.Element(TNs + "FieldURI")?.Attribute("FieldURI")))
        {
            if (field == "message:ToRecipients") draft.To = [];
            if (field == "message:CcRecipients") draft.Cc = [];
        }
    }

    /// <summary>The people in a recipients element: known ones as themselves, others by their address.</summary>
    private List<DemoPerson> People(XElement? recipients) => recipients?.Elements(TNs + "Mailbox").Select(m =>
    {
        var address = (string?)m.Element(TNs + "EmailAddress") ?? "";
        return Mailbox.People.FirstOrDefault(p => string.Equals(p.Address, address, StringComparison.OrdinalIgnoreCase))
               ?? new DemoPerson((string?)m.Element(TNs + "Name") ?? address, address, "", "", "", "", "");
    }).ToList() ?? [];

    private IEnumerable<XElement> CreateAttachments(XElement op)
    {
        var parentId = Id(op.Element(MNs + "ParentItemId")!);
        var draft = Mailbox.Messages.FirstOrDefault(m => m.Id == parentId);
        foreach (var file in op.Element(MNs + "Attachments")!.Elements(TNs + "FileAttachment"))
        {
            if (draft is null)
            {
                yield return Error(op, "ErrorItemNotFound", "The item does not exist.");
                continue;
            }
            var attachment = new DemoAttachment(Mailbox.NewId("attachment"), (string?)file.Element(TNs + "Name") ?? "",
                (string?)file.Element(TNs + "ContentType") ?? "application/octet-stream", Convert.FromBase64String((string?)file.Element(TNs + "Content") ?? "").Length);
            draft.Attachments = [.. draft.Attachments, attachment];
            yield return Success(op, M("Attachments", T("FileAttachment",
                T("AttachmentId", new XAttribute("Id", attachment.Id), new XAttribute("RootItemId", draft.Id), new XAttribute("RootItemChangeKey", "demo")))));
        }
    }

    /// <summary>A sent draft goes to Sent Items, as Exchange's SendAndSaveCopy does.</summary>
    private XElement SendDraft(XElement op, string id)
    {
        if (Mailbox.Messages.FirstOrDefault(m => m.Id == id && m.FolderId == "drafts") is { } draft) draft.FolderId = "sentitems";
        return Success(op);
    }

    private XElement DeleteAttachment(XElement op, string id)
    {
        foreach (var message in Mailbox.Messages.Where(m => m.Attachments.Any(a => a.Id == id)))
            message.Attachments = message.Attachments.Where(a => a.Id != id).ToList();
        return Success(op);
    }

    #endregion

    /// <summary>
    /// Answers an invitation: its meeting takes the answer (a declined one leaves the calendar) and, as Exchange does,
    /// the invitation moves to Deleted Items. A cancellation's RemoveItem takes its meeting off the calendar.
    /// </summary>
    private XElement Respond(XElement op, XElement answer)
    {
        var id = Id(answer.Element(TNs + "ReferenceItemId")!);
        if (Mailbox.Messages.FirstOrDefault(m => m.Id == id) is not { } invitation) return Error(op, "ErrorItemNotFound", "The item does not exist.");
        var index = Mailbox.Events.FindIndex(e => e.Id == invitation.MeetingEventId);
        if (index >= 0)
        {
            var kind = answer.Name.LocalName;
            if (kind is "DeclineItem" or "RemoveItem") Mailbox.Events.RemoveAt(index);
            else
                Mailbox.Events[index] = Mailbox.Events[index] with
                {
                    MyResponse = kind == "AcceptItem" ? "Accept" : "Tentative",
                    FreeBusy = kind == "AcceptItem" ? "Busy" : "Tentative",
                };
        }
        invitation.FolderId = "deleteditems";
        return Success(op, M("Items"));
    }

    private XElement MessageElement(DemoMessage m, bool withBody) => T("Message",
        ItemId(m.Id),
        T("ParentFolderId", new XAttribute("Id", m.FolderId)),
        T("ItemClass", m.ItemClass),
        T("Subject", m.Subject),
        withBody ? T("Body", new XAttribute("BodyType", "HTML"), m.BodyHtml) : null,
        withBody ? T("UniqueBody", new XAttribute("BodyType", "HTML"), m.BodyHtml) : null,
        withBody && m.Attachments.Count > 0
            ? T("Attachments", m.Attachments.Select(a => T("FileAttachment",
                T("AttachmentId", new XAttribute("Id", a.Id)), T("Name", a.Name), T("ContentType", a.ContentType),
                T("Size", a.Size), T("IsInline", false))))
            : null,
        T("DateTimeReceived", Utc(m.Received)),
        T("DateTimeSent", Utc(m.Received)),
        T("HasAttachments", m.Attachments.Count > 0),
        T("Importance", m.Importance),
        T("DisplayTo", string.Join("; ", m.To.Select(p => p.Name))),
        T("Preview", m.Preview),
        T("From", MailboxElement(m.From)),
        T("ToRecipients", m.To.Select(MailboxElement)),
        m.Cc.Count > 0 ? T("CcRecipients", m.Cc.Select(MailboxElement)) : null,
        T("IsRead", m.IsRead),
        InvitationFields(m));

    /// <summary>An invitation's meeting, as Exchange gives it on the invitation: when, where, and its calendar item.</summary>
    private object[]? InvitationFields(DemoMessage m) =>
        Mailbox.Events.FirstOrDefault(e => e.Id == m.MeetingEventId) is not { } e ? null :
        [
            T("AssociatedCalendarItemId", new XAttribute("Id", e.Id), new XAttribute("ChangeKey", "demo")),
            T("Start", Utc(e.Start)),
            T("End", Utc(e.End)),
            T("IsAllDayEvent", e.IsAllDay),
            T("Location", e.Location),
            T("Organizer", MailboxElement(e.Organizer)),
        ];

    #endregion

    #region Conversations

    private XElement FindConversation(XElement op)
    {
        var folderId = Id(op.Element(MNs + "ParentFolderId")!.Elements().First());
        var (offset, size) = Paging(op);
        var conversations = Mailbox.Messages.Where(m => m.FolderId == folderId)
            .GroupBy(m => m.ConversationId)
            .Select(g => (Id: g.Key, InFolder: g.OrderByDescending(m => m.Received).ToList(), All: Thread(g.Key)))
            .OrderByDescending(c => c.All.Max(m => m.Received))
            .ToList();

        var page = conversations.Skip(offset).Take(size).Select(c => T("Conversation",
            T("ConversationId", new XAttribute("Id", c.Id)),
            T("ConversationTopic", Topic(c.All[0].Subject)),
            T("UniqueSenders", c.All.Select(m => m.From.Name).Distinct().Select(n => T("String", n))),
            T("UniqueRecipients", c.All.SelectMany(m => m.To).Select(p => p.Name).Distinct().Select(n => T("String", n))),
            T("LastDeliveryTime", Utc(c.All.Max(m => m.Received))),
            T("MessageCount", c.InFolder.Count),
            T("GlobalMessageCount", c.All.Count),
            T("UnreadCount", c.InFolder.Count(m => !m.IsRead)),
            T("HasAttachments", c.All.Any(m => m.Attachments.Count > 0)),
            T("Importance", c.InFolder.Any(m => m.Importance == "High") ? "High" : "Normal"),
            T("ItemIds", c.InFolder.Select(m => ItemId(m.Id)))));

        return M("FindConversationResponse", new XAttribute("ResponseClass", "Success"), M("ResponseCode", "NoError"),
            M("Conversations", page),
            M("TotalConversationsInView", conversations.Count),
            M("IndexedOffset", Math.Min(offset + size, conversations.Count)));
    }

    private XElement GetConversation(XElement op, string conversationId) => Success(op, M("Conversation",
        T("ConversationId", new XAttribute("Id", conversationId)),
        T("ConversationNodes", Thread(conversationId).Select(m => T("ConversationNode",
            T("Items", MessageElement(m, withBody: true)))))));

    /// <summary>The conversation's messages outside Deleted Items and Drafts, newest first.</summary>
    private List<DemoMessage> Thread(string conversationId) =>
        Mailbox.Messages.Where(m => m.ConversationId == conversationId && m.FolderId is not ("deleteditems" or "drafts"))
            .OrderByDescending(m => m.Received).ToList();

    private static string Topic(string subject)
    {
        foreach (var prefix in new[] { "YNT: ", "RE: ", "İLT: ", "FW: " })
            if (subject.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return subject[prefix.Length..];
        return subject;
    }

    #endregion

    #region Calendar

    private XElement EventElement(DemoEvent e) => T("CalendarItem",
        ItemId(e.Id),
        T("Subject", e.Subject),
        T("Body", new XAttribute("BodyType", "HTML"), e.BodyHtml),
        T("ReminderIsSet", !e.IsAllDay),
        T("ReminderMinutesBeforeStart", 15),
        T("Start", Utc(e.Start)),
        T("End", Utc(e.End)),
        T("IsAllDayEvent", e.IsAllDay),
        T("LegacyFreeBusyStatus", e.FreeBusy),
        T("Location", e.Location),
        T("IsMeeting", e.Attendees.Count > 0),
        T("IsCancelled", e.IsCancelled),
        T("IsRecurring", e.IsRecurring),
        T("MyResponseType", e.MyResponse),
        T("Organizer", MailboxElement(e.Organizer)),
        e.Attendees.Count > 0
            // Your own row carries your answer; the others' vary a little.
            ? T("RequiredAttendees", e.Attendees.Select((p, i) => T("Attendee", MailboxElement(p),
                T("ResponseType", p == Mailbox.Me ? e.MyResponse : i % 3 == 2 ? "Tentative" : "Accept"))))
            : null);

    /// <summary>
    /// Adds a new appointment to the calendar; a recurring one as its occurrences (up to 100, in the next 90 days
    /// when it has no end), which share a series. Returns the id of the first.
    /// </summary>
    private string CreateEvents(XElement item)
    {
        string? Value(string name) => (string?)item.Element(TNs + name);
        DateTimeOffset Time(string name) => DateTimeOffset.Parse(Value(name)!, CultureInfo.InvariantCulture).ToOffset(Mailbox.Now.Offset);
        var start = Time("Start");
        var duration = Time("End") - start;
        var attendees = item.Descendants(TNs + "EmailAddress")
            .Select(a => Mailbox.People.FirstOrDefault(p => p.Address.Equals(a.Value, StringComparison.OrdinalIgnoreCase)))
            .OfType<DemoPerson>().ToList();

        var days = new List<DateTime> { start.Date };
        string? series = null;
        if (item.Element(TNs + "Recurrence") is { } recurrence)
        {
            series = Mailbox.NewId("series");
            var rule = recurrence.Elements().First();
            var until = (DateTime?)recurrence.Descendants(TNs + "EndDate").FirstOrDefault() ?? start.Date.AddDays(90);
            var weekdays = ((string?)rule.Element(TNs + "DaysOfWeek"))?.Split(' ') ?? [];
            var dayOfMonth = (int?)rule.Element(TNs + "DayOfMonth");
            var month = (string?)rule.Element(TNs + "Month");
            bool Repeats(DateTime d) => rule.Name.LocalName switch
            {
                "DailyRecurrence" => true,
                "WeeklyRecurrence" => weekdays.Contains(d.DayOfWeek.ToString()),
                "AbsoluteMonthlyRecurrence" => d.Day == dayOfMonth,
                _ => d.Day == dayOfMonth && CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(d.Month) == month,
            };
            days = [];
            for (var d = start.Date; d <= until && days.Count < 100; d = d.AddDays(1))
                if (Repeats(d)) days.Add(d);
        }

        var ids = days.Select(day =>
        {
            var occurrenceStart = start + (day - start.Date);
            var e = new DemoEvent(Mailbox.NewId("event"), Value("Subject") ?? "", occurrenceStart, occurrenceStart + duration,
                Value("Location") ?? "", Mailbox.Me, attendees, IsAllDay: Value("IsAllDayEvent") == "true",
                FreeBusy: Value("LegacyFreeBusyStatus") ?? "Busy", MyResponse: "Organizer",
                BodyHtml: Value("Body") ?? "", SeriesId: series);
            Mailbox.Events.Add(e);
            return e.Id;
        }).ToList();
        return ids.FirstOrDefault() ?? Mailbox.NewId("event");
    }

    /// <summary>Reminders dismissed, and the new reminder times of snoozed ones, by event id.</summary>
    private readonly HashSet<string> _dismissed = [];
    private readonly Dictionary<string, DateTimeOffset> _snoozed = [];

    /// <summary>Every timed event reminds 15 minutes before it starts (as EventElement says), until dismissed.</summary>
    private XElement GetReminders(XElement op)
    {
        var begin = DateTimeOffset.Parse((string)op.Element(MNs + "BeginTime")!, CultureInfo.InvariantCulture);
        var end = DateTimeOffset.Parse((string)op.Element(MNs + "EndTime")!, CultureInfo.InvariantCulture);
        var reminders = Mailbox.Events
            .Where(e => !e.IsAllDay && !_dismissed.Contains(e.Id))
            .Select(e => (Event: e, Time: _snoozed.TryGetValue(e.Id, out var snoozed) ? snoozed : e.Start.AddMinutes(-15)))
            .Where(r => r.Time >= begin && r.Time <= end)
            .Select(r => T("Reminder",
                T("Subject", r.Event.Subject),
                T("Location", r.Event.Location),
                T("ReminderTime", Utc(r.Time)),
                T("StartDate", Utc(r.Event.Start)),
                T("EndDate", Utc(r.Event.End)),
                ItemId(r.Event.Id),
                T("ReminderGroup", "Calendar"),
                T("UID", r.Event.Id)));
        return M("GetRemindersResponse", new XAttribute("ResponseClass", "Success"), M("ResponseCode", "NoError"), M("Reminders", reminders));
    }

    private XElement PerformReminderAction(XElement op)
    {
        foreach (var action in op.Descendants(TNs + "ReminderItemAction"))
        {
            var id = Id(action.Element(TNs + "ItemId")!);
            if ((string?)action.Element(TNs + "ActionType") == "Dismiss") _dismissed.Add(id);
            else _snoozed[id] = DateTimeOffset.Parse((string)action.Element(TNs + "NewReminderTime")!, CultureInfo.InvariantCulture);
        }
        return M("PerformReminderActionResponse", new XAttribute("ResponseClass", "Success"), M("ResponseCode", "NoError"), M("UpdatedItemIds"));
    }

    private XElement Availability(XElement op)
    {
        var start = DateTimeOffset.Parse((string)op.Descendants(TNs + "StartTime").First(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var end = DateTimeOffset.Parse((string)op.Descendants(TNs + "EndTime").First(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var responses = op.Descendants(TNs + "MailboxData").Select(data =>
        {
            var address = (string)data.Element(TNs + "Email")!.Element(TNs + "Address")!;
            var person = Mailbox.People.FirstOrDefault(p => p.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
            var busy = Mailbox.Events
                .Where(e => !e.IsAllDay && e.Start < end && e.End > start && person is not null && (e.Organizer == person || e.Attendees.Contains(person)))
                .Select(e => T("CalendarEvent",
                    T("StartTime", e.Start.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
                    T("EndTime", e.End.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
                    T("BusyType", e.FreeBusy)));
            return M("FreeBusyResponse", ResponseMessage("ResponseMessage"), M("FreeBusyView", T("CalendarEventArray", busy)));
        });
        return M("GetUserAvailabilityResponse", M("FreeBusyResponseArray", responses));
    }

    #endregion

    #region Directory

    /// <summary>
    /// MailTips: each recipient's automatic reply (empty when none is on), the member counts of the demo's lists, and
    /// addresses outside the demo company as outside members.
    /// </summary>
    private XElement MailTips(XElement op)
    {
        var domain = Mailbox.Me.Address[(Mailbox.Me.Address.IndexOf('@') + 1)..];
        var tips = op.Element(MNs + "Recipients")!.Descendants(TNs + "EmailAddress").Select(e =>
        {
            var address = (string)e;
            var group = Mailbox.Groups.FirstOrDefault(g => g.Key.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
            var outside = !address.EndsWith("@" + domain, StringComparison.OrdinalIgnoreCase);
            var counts = new[]
            {
                T("TotalMemberCount", group.Key is null ? 1 : group.Value.Count),
                T("ExternalMemberCount", outside ? 1 : 0),
            };
            var reply = Mailbox.AutoReplies.FirstOrDefault(r => r.Key.Address.Equals((string)e, StringComparison.OrdinalIgnoreCase));
            var outOfOffice = reply.Key is null
                ? T("OutOfOffice", T("ReplyBody", T("Message")))
                : T("OutOfOffice", T("ReplyBody", T("Message", reply.Value.Html)),
                    T("Duration", T("StartTime", Utc(Mailbox.Now.AddDays(-1))), T("EndTime", Utc(reply.Value.End))));
            return new XElement(MNs + "MailTipsResponseMessageType", new XAttribute("ResponseClass", "Success"), M("ResponseCode", "NoError"),
                M("MailTips", T("RecipientAddress", T("EmailAddress", (string)e), T("RoutingType", "SMTP")), outOfOffice, counts));
        });
        return M("GetMailTipsResponse", new XAttribute("ResponseClass", "Success"), M("ResponseCode", "NoError"), M("ResponseMessages", tips));
    }

    private XElement ExpandDL(XElement op)
    {
        var address = (string)op.Descendants(TNs + "EmailAddress").First();
        var group = Mailbox.Groups.FirstOrDefault(g => g.Key.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
        if (group.Key is null) return Response(op, [Error(op, "ErrorNameResolutionNoResults", "No results were found.")]);
        return Response(op, [Success(op, M("DLExpansion", new XAttribute("TotalItemsInView", group.Value.Count),
            new XAttribute("IncludesLastItemInRange", true), group.Value.Select(MailboxElement)))]);
    }

    private XElement ResolveNames(XElement op)
    {
        var entry = ((string)op.Element(MNs + "UnresolvedEntry")!).Trim();
        if (entry.StartsWith("smtp:", StringComparison.OrdinalIgnoreCase)) entry = entry[5..];
        var exact = entry.Contains('@');
        var matches = Mailbox.People.Concat(Mailbox.Groups.Keys)
            .Where(p => exact ? p.Address.Equals(entry, StringComparison.OrdinalIgnoreCase) : Matches(entry, p.Name, p.Address))
            .ToList();
        if (matches.Count == 0) return Error(op, "ErrorNameResolutionNoResults", "No results were found.");

        return Success(op, M("ResolutionSet",
            new XAttribute("TotalItemsInView", matches.Count), new XAttribute("IncludesLastItemInRange", true),
            matches.Select(p => T("Resolution",
                MailboxElement(p),
                T("Contact",
                    T("DisplayName", p.Name),
                    T("CompanyName", Mailbox.Company),
                    T("PhoneNumbers", T("Entry", new XAttribute("Key", "BusinessPhone"), p.Phone), T("Entry", new XAttribute("Key", "MobilePhone"), p.Mobile)),
                    T("Department", p.Department),
                    T("JobTitle", p.JobTitle),
                    T("OfficeLocation", p.Office),
                    Mailbox.Managers.TryGetValue(p, out var manager) ? T("ManagerMailbox", MailboxElement(manager)) : null,
                    T("DirectReports", Mailbox.Managers.Where(kv => kv.Value == p).Select(kv => MailboxElement(kv.Key))),
                    DemoPhoto.For(p.Address) is { } photo ? T("Photo", Convert.ToBase64String(photo)) : null)))));
    }

    private XElement ContactElement(DemoContact c) => T("Contact",
        ItemId(c.Id),
        T("DisplayName", c.Person.Name),
        T("GivenName", c.Person.Name.Split(' ')[0]),
        T("CompanyName", c.Company),
        T("EmailAddresses", T("Entry", new XAttribute("Key", "EmailAddress1"), c.Person.Address)),
        T("PhoneNumbers", T("Entry", new XAttribute("Key", "BusinessPhone"), c.Person.Phone), T("Entry", new XAttribute("Key", "MobilePhone"), c.Person.Mobile)),
        T("Department", c.Person.Department),
        T("JobTitle", c.Person.JobTitle),
        T("Surname", string.Join(' ', c.Person.Name.Split(' ').Skip(1))));

    #endregion

    #region SOAP helpers

    private static XElement T(string name, params object?[] content) => new(TNs + name, content);
    private static XElement M(string name, params object?[] content) => new(MNs + name, content);

    private static XElement ItemId(string id) => T("ItemId", new XAttribute("Id", id), new XAttribute("ChangeKey", "demo"));

    private XElement MailboxElement(DemoPerson p) =>
        T("Mailbox", T("Name", p.Name), T("EmailAddress", p.Address), T("RoutingType", "SMTP"),
            T("MailboxType", Mailbox.Groups.ContainsKey(p) ? "PublicDL" : "Mailbox"));

    private static string Id(XElement element) => (string)element.Attribute("Id")!;

    private static string Utc(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static (int Offset, int Size) Paging(XElement op)
    {
        var view = op.Element(MNs + "IndexedPageItemView");
        return ((int?)view?.Attribute("Offset") ?? 0, (int?)view?.Attribute("MaxEntriesReturned") ?? 100);
    }

    private static bool Matches(string? query, params string[] fields) =>
        string.IsNullOrEmpty(query) || fields.Any(f => f.Contains(query, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>
    /// A small part of AQS, enough for the demo: every word must be in the subject, sender or text, and the property
    /// terms Postacı's quick filters send (isread, hasattachment, importance) must hold.
    /// </summary>
    private static bool MessageMatches(string? query, DemoMessage m)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (var term in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var ok = term.ToLowerInvariant() switch
            {
                "isread:false" => !m.IsRead,
                "isread:true" => m.IsRead,
                "hasattachment:true" or "hasattachment:yes" => m.Attachments.Count > 0,
                "importance:high" => m.Importance == "High",
                var from when from.StartsWith("from:", StringComparison.Ordinal) => Matches(from[5..], m.From.Name, m.From.Address),
                _ => Matches(term.Trim('"'), m.Subject, m.From.Name, m.Preview),
            };
            if (!ok) return false;
        }
        return true;
    }

    private static XElement Response(XElement op, IEnumerable<XElement> messages) =>
        M(op.Name.LocalName + "Response", M("ResponseMessages", messages));

    private static XElement Success(XElement op, params object?[] content) => Success(op.Name.LocalName, content);

    private static XElement Success(string operation, params object?[] content) =>
        M(operation + "ResponseMessage", new XAttribute("ResponseClass", "Success"), M("ResponseCode", "NoError"), content);

    private static XElement Error(XElement op, string code, string text) => Error(op.Name.LocalName, code, text);

    private static XElement Error(string operation, string code, string text) =>
        M(operation + "ResponseMessage", new XAttribute("ResponseClass", "Error"), M("MessageText", text), M("ResponseCode", code));

    private static XElement ResponseMessage(string name) =>
        new(MNs + name, new XAttribute("ResponseClass", "Success"), new XElement(MNs + "ResponseCode", "NoError"));

    /// <summary>
    /// A streaming response body: it delivers what <see cref="Write"/> is given and otherwise waits until the request
    /// is cancelled. Disposing it (the client closed the connection) tells <paramref name="closed"/>.
    /// </summary>
    private sealed class EventStream(Action<EventStream> closed) : Stream
    {
        private readonly System.Threading.Channels.Channel<byte[]> _pending = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        private ReadOnlyMemory<byte> _current;

        public void Write(byte[] data) => _pending.Writer.TryWrite(data);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_current.IsEmpty) _current = await _pending.Reader.ReadAsync(ct);
            var count = Math.Min(buffer.Length, _current.Length);
            _current[..count].CopyTo(buffer);
            _current = _current[count..];
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        protected override void Dispose(bool disposing)
        {
            if (disposing) closed(this);
            base.Dispose(disposing);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    #endregion
}
