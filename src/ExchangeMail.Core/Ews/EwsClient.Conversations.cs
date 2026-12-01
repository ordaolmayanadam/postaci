using System.Xml.Linq;
using ExchangeMail.Core.Models;
using static ExchangeMail.Core.Ews.Xml;

namespace ExchangeMail.Core.Ews;

public sealed partial class EwsClient
{
    /// <summary>Lists the conversations that have messages in a folder, most recently active first.</summary>
    public async Task<ConversationPage> FindConversationsAsync(string folderId, int offset = 0, int pageSize = 50, CancellationToken ct = default)
    {
        var request = M("FindConversation",
            M("IndexedPageItemView",
                new XAttribute("MaxEntriesReturned", pageSize),
                new XAttribute("Offset", offset),
                new XAttribute("BasePoint", "Beginning")),
            M("SortOrder", T("FieldOrder", new XAttribute("Order", "Descending"), Field("conversation:LastDeliveryTime"))),
            M("ParentFolderId", FolderIdElement(folderId)));

        // Unlike most operations, FindConversation answers with a single response message, not a list.
        var response = Ok(await ExecuteAsync(request, ct));
        var items = response.Element(MNs + "Conversations")?.Elements(TNs + "Conversation").Select(ParseConversation).ToList() ?? [];
        var total = (int?)response.Element(MNs + "TotalConversationsInView") ?? offset + items.Count;
        var next = (int?)response.Element(MNs + "IndexedOffset") ?? offset + items.Count;
        return new ConversationPage(items, total, next, next >= total || items.Count < pageSize);
    }

    /// <summary>
    /// Returns the messages of a conversation from every folder except Deleted Items and Drafts, newest first.
    /// Each message carries only the text it added (UniqueBody), so the thread reads without repeated quotes.
    /// A message with copies in several folders (one sent to oneself sits in Sent Items and the Inbox) is returned
    /// once: the copy in <paramref name="preferredFolderId"/> when there is one there.
    /// </summary>
    /// <param name="withBodies">False lists the messages without their text (sender, time, preview: what a list row
    /// shows), a far smaller answer for a long conversation; their <see cref="ThreadMessage.Body"/> is then empty.</param>
    public async Task<IReadOnlyList<ThreadMessage>> GetConversationItemsAsync(string conversationId, string? preferredFolderId = null,
        CancellationToken ct = default, bool withBodies = true)
    {
        var message = Single(await ExecuteAsync(ConversationItemsRequest(ThreadShape(withBodies), [conversationId]), ct));
        return ThreadMessages(message, preferredFolderId);
    }

    /// <summary>
    /// The messages of several conversations at once, listed as <see cref="GetConversationItemsAsync"/> lists them
    /// without their text (sender, time, preview: what a list row shows): copies of one message once, Deleted Items and
    /// Drafts not at all. A list of conversations asks for them all together once its rows are shown, so opening one
    /// needs no wait. Conversations the server could not read are left out.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<ThreadMessage>>> GetConversationsMessagesAsync(
        IReadOnlyCollection<string> conversationIds, string? preferredFolderId = null, CancellationToken ct = default)
    {
        var result = new Dictionary<string, IReadOnlyList<ThreadMessage>>();
        foreach (var chunk in conversationIds.Chunk(50))
        {
            var request = ConversationItemsRequest(ThreadShape(withBodies: false), chunk);
            foreach (var message in ResponseMessages(await ExecuteAsync(request, ct)))
            {
                if ((string?)message.Attribute("ResponseClass") == "Error") continue;
                if ((string?)message.Element(MNs + "Conversation")?.Element(TNs + "ConversationId")?.Attribute("Id") is not { } id) continue;
                result[id] = ThreadMessages(message, preferredFolderId);
            }
        }
        return result;
    }

    /// <summary>
    /// How many messages each conversation has, counted as <see cref="GetConversationItemsAsync"/> lists them: copies
    /// of one message count once, Deleted Items and Drafts not at all. Only ids come back, so it is quick enough for a
    /// list to wait for. Conversations the server could not read are left out.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> CountConversationMessagesAsync(IReadOnlyCollection<string> conversationIds, CancellationToken ct = default)
    {
        var result = new Dictionary<string, int>();
        foreach (var chunk in conversationIds.Chunk(50))
        {
            var request = ConversationItemsRequest(M("ItemShape", T("BaseShape", "IdOnly")), chunk);
            foreach (var message in ResponseMessages(await ExecuteAsync(request, ct)))
            {
                if ((string?)message.Attribute("ResponseClass") == "Error") continue;
                var conversation = message.Element(MNs + "Conversation");
                if ((string?)conversation?.Element(TNs + "ConversationId")?.Attribute("Id") is not { } id) continue;
                result[id] = conversation.Descendants(TNs + "ConversationNode").Count(n => n.Element(TNs + "Items")?.HasElements == true);
            }
        }
        return result;
    }

    /// <param name="withBodies">False leaves out each message's text: what a list row shows, a far smaller answer.</param>
    private static XElement ThreadShape(bool withBodies) => M("ItemShape",
        T("BaseShape", "IdOnly"),
        withBodies ? T("BodyType", "HTML") : null,
        withBodies ? T("FilterHtmlContent", "true") : null,
        T("AdditionalProperties",
            Field("item:Subject"),
            Field("message:From"),
            Field("message:ToRecipients"),
            Field("item:DateTimeReceived"),
            withBodies ? Field("item:UniqueBody") : null,
            Field("item:Preview"),
            Field("item:ItemClass"),
            Field("message:IsRead"),
            Field("item:ParentFolderId")));

    /// <summary>A conversation's messages from its response, one copy each, newest first.</summary>
    private static List<ThreadMessage> ThreadMessages(XElement responseMessage, string? preferredFolderId) =>
        responseMessage.Descendants(TNs + "ConversationNode")
            .Select(node => PreferredCopy(node, preferredFolderId))
            .OfType<XElement>()
            .Select(ParseThreadMessage)
            .OrderByDescending(m => m.Received)
            .ToList();

    private static XElement ConversationItemsRequest(XElement itemShape, IEnumerable<string> conversationIds) =>
        // Schema order: ItemShape, FoldersToIgnore, MaxItemsToReturn, SortOrder, MailboxScope, Conversations.
        M("GetConversationItems",
            itemShape,
            M("FoldersToIgnore", DistinguishedFolder("deleteditems"), DistinguishedFolder("drafts")),
            M("MaxItemsToReturn", 100),
            M("SortOrder", "DateOrderDescending"),
            M("Conversations", conversationIds.Select(id => T("Conversation", T("ConversationId", new XAttribute("Id", id))))));

    /// <summary>A conversation node is one message; its items are that message's copies in different folders.</summary>
    private static XElement? PreferredCopy(XElement node, string? folderId)
    {
        var copies = node.Element(TNs + "Items")?.Elements().ToList() ?? [];
        return copies.FirstOrDefault(c => folderId is not null && (string?)c.Element(TNs + "ParentFolderId")?.Attribute("Id") == folderId)
            ?? copies.FirstOrDefault();
    }

    private static ConversationSummary ParseConversation(XElement c) => new(
        (string?)c.Element(TNs + "ConversationId")?.Attribute("Id") ?? "",
        (string?)c.Element(TNs + "ConversationTopic") ?? "",
        StringList(c.Element(TNs + "UniqueSenders")),
        StringList(c.Element(TNs + "UniqueRecipients")),
        (DateTimeOffset?)c.Element(TNs + "LastDeliveryTime") ?? DateTimeOffset.MinValue,
        (int?)c.Element(TNs + "MessageCount") ?? 1,
        (int?)c.Element(TNs + "GlobalMessageCount") ?? (int?)c.Element(TNs + "MessageCount") ?? 1,
        (int?)c.Element(TNs + "UnreadCount") ?? 0,
        (bool?)c.Element(TNs + "HasAttachments") ?? false,
        ParseImportance(c.Element(TNs + "Importance")),
        c.Element(TNs + "ItemIds")?.Elements(TNs + "ItemId").Select(ParseItemId).ToList() ?? []);

    private static IReadOnlyList<string> StringList(XElement? list) =>
        list?.Elements(TNs + "String").Select(s => s.Value).Where(s => s.Length > 0).ToList() ?? [];

    private static ThreadMessage ParseThreadMessage(XElement item)
    {
        var body = item.Element(TNs + "UniqueBody");
        return new ThreadMessage(
            ParseItemId(item.Element(TNs + "ItemId")),
            (string?)item.Element(TNs + "Subject") ?? "",
            ParseMailbox(item.Element(TNs + "From")?.Element(TNs + "Mailbox")),
            ParseMailboxList(item.Element(TNs + "ToRecipients")),
            (DateTimeOffset?)item.Element(TNs + "DateTimeReceived"),
            body?.Value ?? "",
            !string.Equals((string?)body?.Attribute("BodyType"), "Text", StringComparison.OrdinalIgnoreCase),
            ((string?)item.Element(TNs + "Preview") ?? "").Trim(),
            (string?)item.Element(TNs + "ItemClass") ?? "IPM.Note",
            (bool?)item.Element(TNs + "IsRead") ?? true);
    }

    /// <summary>
    /// List-row details (sender, date, preview, read state) of many items in one request, e.g. the newest message of
    /// each conversation on a page. Items that no longer exist are skipped.
    /// </summary>
    public async Task<IReadOnlyList<MailSummary>> GetItemSummariesAsync(IReadOnlyCollection<EwsItemId> ids, CancellationToken ct = default)
    {
        var result = new List<MailSummary>();
        foreach (var chunk in ids.Chunk(200))
        {
            var request = M("GetItem",
                M("ItemShape", T("BaseShape", "IdOnly"), T("AdditionalProperties", SummaryFields())),
                M("ItemIds", chunk.Select(id => ItemIdElement(id with { ChangeKey = null }))));
            foreach (var message in ResponseMessages(await ExecuteAsync(request, ct)))
            {
                if ((string?)message.Attribute("ResponseClass") == "Error") continue; // deleted meanwhile
                if (message.Element(MNs + "Items")?.Elements().FirstOrDefault() is { } item) result.Add(ParseSummary(item));
            }
        }
        return result;
    }
}
