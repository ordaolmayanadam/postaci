using System.Collections.Concurrent;
using System.Xml.Linq;
using ExchangeMail.Core.Models;
using static ExchangeMail.Core.Ews.Xml;

namespace ExchangeMail.Core.Ews;

public sealed partial class EwsClient
{
    /// <summary>Lists the personal Contacts folder, sorted by name. <paramref name="query"/> is an AQS string.</summary>
    public async Task<ContactPage> FindContactsAsync(int offset = 0, int pageSize = 100, string? query = null, CancellationToken ct = default)
    {
        var request = M("FindItem", new XAttribute("Traversal", "Shallow"),
            M("ItemShape",
                T("BaseShape", "IdOnly"),
                T("AdditionalProperties",
                    Field("contacts:DisplayName"),
                    Field("contacts:GivenName"),
                    Field("contacts:Surname"),
                    Field("contacts:CompanyName"),
                    Field("contacts:JobTitle"),
                    Field("contacts:Department"),
                    IndexedField("contacts:EmailAddress", "EmailAddress1"),
                    Email1SmtpField(),
                    IndexedField("contacts:EmailAddress", "EmailAddress2"),
                    IndexedField("contacts:EmailAddress", "EmailAddress3"),
                    IndexedField("contacts:PhoneNumber", "BusinessPhone"),
                    IndexedField("contacts:PhoneNumber", "MobilePhone"))),
            M("IndexedPageItemView",
                new XAttribute("MaxEntriesReturned", pageSize),
                new XAttribute("Offset", offset),
                new XAttribute("BasePoint", "Beginning")),
            M("SortOrder", T("FieldOrder", new XAttribute("Order", "Ascending"), Field("contacts:DisplayName"))),
            M("ParentFolderIds", DistinguishedFolder("contacts")),
            string.IsNullOrWhiteSpace(query) ? null : M("QueryString", query.Trim()));

        var root = Single(await ExecuteAsync(request, ct)).Element(MNs + "RootFolder")
                   ?? throw new EwsException(Strings.Ews_RootFolderMissing);

        var items = root.Element(TNs + "Items")?.Elements().Select(ParseContact).ToList() ?? [];
        await ResolveLegacyAddressesAsync(items, ct);
        return new ContactPage(
            items,
            (int?)root.Attribute("TotalItemsInView") ?? items.Count,
            (int?)root.Attribute("IndexedPagingOffset") ?? offset + items.Count,
            (bool?)root.Attribute("IncludesLastItemInRange") ?? true);
    }

    /// <summary>Your personal contact with this address (any of its three), or null.</summary>
    public async Task<ContactInfo?> FindContactByAddressAsync(string address, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        // The search also finds similar addresses and names: only the same address counts.
        var page = await FindContactsAsync(0, 25, address, ct);
        return page.Items.FirstOrDefault(c => new[] { c.Email, c.Email2, c.Email3 }.Contains(address.Trim(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Searches the global address list (company directory). Exchange returns at most 100 matches.</summary>
    public async Task<IReadOnlyList<ContactInfo>> SearchDirectoryAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var request = M("ResolveNames",
            new XAttribute("ReturnFullContactData", "true"),
            new XAttribute("SearchScope", "ActiveDirectory"),
            M("UnresolvedEntry", text.Trim()));

        var message = ResponseMessages(await ExecuteAsync(request, ct)).FirstOrDefault();
        if (message is null || (string?)message.Element(MNs + "ResponseCode") == "ErrorNameResolutionNoResults")
            return [];
        if ((string?)message.Attribute("ResponseClass") == "Error") Ok(message);

        return message.Element(MNs + "ResolutionSet")?.Elements(TNs + "Resolution").Select(r =>
        {
            var mailbox = ParseMailbox(r.Element(TNs + "Mailbox"));
            var contact = r.Element(TNs + "Contact");
            return new ContactInfo(
                null,
                (string?)contact?.Element(TNs + "DisplayName") ?? mailbox?.Display ?? "",
                mailbox?.Address,
                (string?)contact?.Element(TNs + "CompanyName"),
                (string?)contact?.Element(TNs + "JobTitle"),
                (string?)contact?.Element(TNs + "Department"),
                Entry(contact?.Element(TNs + "PhoneNumbers"), "BusinessPhone"),
                Entry(contact?.Element(TNs + "PhoneNumbers"), "MobilePhone"),
                (string?)r.Element(TNs + "Mailbox")?.Element(TNs + "MailboxType") is "PublicDL" or "PrivateDL");
        }).ToList() ?? [];
    }

    public async Task<EwsItemId> CreateContactAsync(NewContact contact, CancellationToken ct = default)
    {
        var displayName = $"{contact.GivenName} {contact.Surname}".Trim();
        if (displayName.Length == 0) throw new ArgumentException(Strings.Contacts_NameRequired, nameof(contact));

        var phones = new[] { ("BusinessPhone", contact.BusinessPhone), ("MobilePhone", contact.MobilePhone) }
            .Where(p => !string.IsNullOrWhiteSpace(p.Item2)).ToList();

        // Element order follows the EWS schema for ContactItemType (ExtendedProperty is an item field, before them all).
        var item = T("Contact",
            string.IsNullOrWhiteSpace(contact.Email) ? null : Email1SmtpProperty(contact.Email.Trim()),
            T("DisplayName", displayName),
            Optional("GivenName", contact.GivenName),
            Optional("CompanyName", contact.Company),
            string.IsNullOrWhiteSpace(contact.Email) ? null
                : T("EmailAddresses", T("Entry", new XAttribute("Key", "EmailAddress1"), contact.Email.Trim())),
            phones.Count == 0 ? null
                : T("PhoneNumbers", phones.Select(p => T("Entry", new XAttribute("Key", p.Item1), p.Item2.Trim()))),
            Optional("Department", contact.Department),
            Optional("JobTitle", contact.JobTitle),
            Optional("Surname", contact.Surname));

        var request = M("CreateItem",
            M("SavedItemFolderId", DistinguishedFolder("contacts")),
            M("Items", item));
        var message = Single(await ExecuteAsync(request, ct));
        return ParseItemId(message.Element(MNs + "Items")?.Elements().FirstOrDefault()?.Element(TNs + "ItemId"));

        static XElement? Optional(string name, string value) => string.IsNullOrWhiteSpace(value) ? null : T(name, value.Trim());
    }

    /// <summary>Overwrites the editable fields of a personal contact; empty values clear the field.</summary>
    public async Task UpdateContactAsync(EwsItemId id, NewContact contact, CancellationToken ct = default)
    {
        var displayName = $"{contact.GivenName} {contact.Surname}".Trim();
        if (displayName.Length == 0) throw new ArgumentException(Strings.Contacts_NameRequired, nameof(contact));

        var updates = new List<XElement> { SetContactField(Field("contacts:DisplayName"), T("DisplayName", displayName)) };
        foreach (var (uri, name, value) in new[]
                 {
                     ("contacts:GivenName", "GivenName", contact.GivenName),
                     ("contacts:Surname", "Surname", contact.Surname),
                     ("contacts:CompanyName", "CompanyName", contact.Company),
                     ("contacts:JobTitle", "JobTitle", contact.JobTitle),
                     ("contacts:Department", "Department", contact.Department),
                 })
        {
            updates.Add(string.IsNullOrWhiteSpace(value)
                ? T("DeleteItemField", Field(uri))
                : SetContactField(Field(uri), T(name, value.Trim())));
        }

        foreach (var (uri, dictionary, key, value) in new[]
                 {
                     ("contacts:EmailAddress", "EmailAddresses", "EmailAddress1", contact.Email),
                     ("contacts:PhoneNumber", "PhoneNumbers", "BusinessPhone", contact.BusinessPhone),
                     ("contacts:PhoneNumber", "PhoneNumbers", "MobilePhone", contact.MobilePhone),
                 })
        {
            updates.Add(string.IsNullOrWhiteSpace(value)
                ? T("DeleteItemField", IndexedField(uri, key))
                : SetContactField(IndexedField(uri, key), T(dictionary, T("Entry", new XAttribute("Key", key), value.Trim()))));
        }
        updates.Add(string.IsNullOrWhiteSpace(contact.Email)
            ? T("DeleteItemField", Email1SmtpField())
            : SetContactField(Email1SmtpField(), Email1SmtpProperty(contact.Email.Trim())));

        var request = M("UpdateItem",
            new XAttribute("ConflictResolution", "AlwaysOverwrite"),
            M("ItemChanges", T("ItemChange", ItemIdElement(id with { ChangeKey = null }), T("Updates", updates))));
        foreach (var m in ResponseMessages(await ExecuteAsync(request, ct))) Ok(m);

        static XElement SetContactField(XElement fieldUri, XElement value) => T("SetItemField", fieldUri, T("Contact", value));
    }

    private static XElement IndexedField(string uri, string index) =>
        T("IndexedFieldURI", new XAttribute("FieldURI", uri), new XAttribute("FieldIndex", index));

    /// <summary>
    /// Looks up one person in the company directory by e-mail address (or name), with manager, direct reports and
    /// photo. Null when the address is not in the directory (external senders).
    /// </summary>
    public async Task<DirectoryPerson?> GetDirectoryPersonAsync(string addressOrName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(addressOrName)) return null;
        var entry = addressOrName.Trim();
        // "smtp:" makes Exchange match the address exactly instead of doing an ambiguous name search.
        if (entry.Contains('@') && !entry.StartsWith("smtp:", StringComparison.OrdinalIgnoreCase)) entry = "smtp:" + entry;

        // ContactDataShape AllProperties (Exchange 2010 SP2+) adds ManagerMailbox, DirectReports and the photo.
        var request = M("ResolveNames",
            new XAttribute("ReturnFullContactData", "true"),
            new XAttribute("SearchScope", "ActiveDirectory"),
            new XAttribute("ContactDataShape", "AllProperties"),
            M("UnresolvedEntry", entry));

        var message = ResponseMessages(await ExecuteAsync(request, ct)).FirstOrDefault();
        if (message is null || (string?)message.Element(MNs + "ResponseCode") == "ErrorNameResolutionNoResults") return null;
        // Several matches still come back (with a warning class); the first is the best one.
        if ((string?)message.Attribute("ResponseClass") == "Error") Ok(message);

        var resolution = message.Element(MNs + "ResolutionSet")?.Elements(TNs + "Resolution").FirstOrDefault();
        if (resolution is null) return null;
        var mailbox = ParseMailbox(resolution.Element(TNs + "Mailbox"));
        var contact = resolution.Element(TNs + "Contact");
        var phones = contact?.Element(TNs + "PhoneNumbers");
        var manager = ParseMailbox(contact?.Element(TNs + "ManagerMailbox")?.Element(TNs + "Mailbox"));
        var photo = (string?)contact?.Element(TNs + "Photo");

        return new DirectoryPerson(
            (string?)contact?.Element(TNs + "DisplayName") ?? mailbox?.Display ?? addressOrName,
            mailbox?.Address,
            NullIfEmpty((string?)contact?.Element(TNs + "JobTitle")),
            NullIfEmpty((string?)contact?.Element(TNs + "Department")),
            NullIfEmpty((string?)contact?.Element(TNs + "CompanyName")),
            NullIfEmpty((string?)contact?.Element(TNs + "OfficeLocation")),
            Entry(phones, "BusinessPhone"),
            Entry(phones, "MobilePhone"),
            manager?.Name ?? NullIfEmpty((string?)contact?.Element(TNs + "Manager")),
            manager?.Address,
            ParseMailboxList(contact?.Element(TNs + "DirectReports")),
            string.IsNullOrEmpty(photo) ? null : TryBase64(photo),
            IsGroup(resolution.Element(TNs + "Mailbox")));
    }

    private static bool IsGroup(XElement? mailbox) => (string?)mailbox?.Element(TNs + "MailboxType") is "PublicDL" or "PrivateDL";

    /// <summary>
    /// The automatic reply (out of office) that a message from <paramref name="sendingAs"/> to <paramref name="address"/>
    /// would get now (Exchange's MailTips, as Outlook shows them), or null when none is on.
    /// </summary>
    public async Task<AutomaticReply?> GetAutomaticReplyAsync(string sendingAs, string address, CancellationToken ct = default)
    {
        var request = M("GetMailTips",
            M("SendingAs", T("EmailAddress", sendingAs)),
            M("Recipients", T("Mailbox", T("EmailAddress", address))),
            M("MailTipsRequested", "OutOfOfficeMessage"));

        var message = Single(await ExecuteAsync(request, ct));
        // MailTips' children are in the types namespace; match by local name so either prefix parses.
        var oof = message.Descendants().FirstOrDefault(e => e.Name.LocalName == "OutOfOffice");
        var text = (string?)oof?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Message");
        if (string.IsNullOrWhiteSpace(text)) return null;
        var duration = oof!.Descendants().FirstOrDefault(e => e.Name.LocalName == "Duration");
        return new AutomaticReply(text,
            (DateTimeOffset?)duration?.Elements().FirstOrDefault(e => e.Name.LocalName == "StartTime"),
            (DateTimeOffset?)duration?.Elements().FirstOrDefault(e => e.Name.LocalName == "EndTime"));
    }

    /// <summary>
    /// What Exchange tells <paramref name="sendingAs"/> about each recipient before sending (MailTips): automatic
    /// replies, full mailboxes, list sizes, outside members, size limits, restrictions and unknown addresses.
    /// </summary>
    public async Task<IReadOnlyList<RecipientMailTips>> GetMailTipsAsync(string sendingAs, IReadOnlyList<string> recipients, CancellationToken ct = default)
    {
        if (recipients.Count == 0) return [];
        var request = M("GetMailTips",
            M("SendingAs", T("EmailAddress", sendingAs)),
            M("Recipients", recipients.Select(r => T("Mailbox", T("EmailAddress", r)))),
            M("MailTipsRequested", "OutOfOfficeMessage MailboxFullStatus CustomMailTip ExternalMemberCount TotalMemberCount MaxMessageSize DeliveryRestriction ModerationStatus InvalidRecipient"));

        var response = await ExecuteAsync(request, ct);
        var tips = new List<RecipientMailTips>();
        foreach (var message in ResponseMessages(response))
        {
            // MailTips' children are in the types namespace; match by local name so either prefix parses.
            if ((string?)message.Attribute("ResponseClass") == "Error" || message.Elements().FirstOrDefault(e => e.Name.LocalName == "MailTips") is not { } mailTips) continue;
            XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);
            var address = (string?)Child(mailTips, "RecipientAddress")?.Elements().FirstOrDefault(e => e.Name.LocalName == "EmailAddress");
            if (string.IsNullOrEmpty(address)) continue;
            bool Flag(string name) => (bool?)Child(mailTips, name) ?? false;
            int? Count(string name) => (int?)Child(mailTips, name);
            var oof = Child(mailTips, "OutOfOffice");
            var text = (string?)oof?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Message");
            var duration = oof?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Duration");
            var reply = string.IsNullOrWhiteSpace(text) ? null : new AutomaticReply(text,
                (DateTimeOffset?)duration?.Elements().FirstOrDefault(e => e.Name.LocalName == "StartTime"),
                (DateTimeOffset?)duration?.Elements().FirstOrDefault(e => e.Name.LocalName == "EndTime"));
            var custom = (string?)Child(mailTips, "CustomMailTip");
            tips.Add(new RecipientMailTips(address, reply, Flag("MailboxFull"), string.IsNullOrWhiteSpace(custom) ? null : custom.Trim(),
                Count("TotalMemberCount"), Count("ExternalMemberCount"), (long?)Child(mailTips, "MaxMessageSize"),
                Flag("DeliveryRestricted"), Flag("IsModerated"), Flag("InvalidRecipient")));
        }
        return tips;
    }

    /// <summary>The members of a distribution list from the company directory; nested lists are not expanded.</summary>
    public async Task<DistributionListMembers> ExpandDistributionListAsync(string address, CancellationToken ct = default)
    {
        var request = M("ExpandDL", M("Mailbox", T("EmailAddress", address)));
        var expansion = Single(await ExecuteAsync(request, ct)).Element(MNs + "DLExpansion");
        var members = expansion?.Elements(TNs + "Mailbox")
            .Select(m => ParseMailbox(m) is { } a ? new DistributionListMember(a, IsGroup(m)) : null)
            .OfType<DistributionListMember>().ToList() ?? [];
        return new DistributionListMembers(members, (int?)expansion?.Attribute("TotalItemsInView") ?? members.Count);
    }

    // Exchange-internal address → SMTP address (null when the directory no longer knows it), for the session.
    private readonly ConcurrentDictionary<string, string?> _legacyAddresses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// For contacts whose e-mail 1 is still the Exchange-internal address after <see cref="ContactEmail"/> (saved
    /// elsewhere without the SMTP address alongside, see <see cref="Email1SmtpField"/>): each such address is looked
    /// up in the directory once per session and replaced with its SMTP address; one the directory does not know is
    /// dropped, as it is no address to write to.
    /// </summary>
    private async Task ResolveLegacyAddressesAsync(List<ContactInfo> items, CancellationToken ct)
    {
        var pending = items.Select(i => i.Email).OfType<string>().Where(IsLegacyAddress)
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(dn => !_legacyAddresses.ContainsKey(dn)).ToList();
        await Parallel.ForEachAsync(pending, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (dn, token) => _legacyAddresses[dn] = await FindSmtpAddressAsync(dn, token));

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Email is { } email && IsLegacyAddress(email))
                items[i] = items[i] with { Email = _legacyAddresses.GetValueOrDefault(email) };
        }
    }

    private static bool IsLegacyAddress(string address) =>
        address.StartsWith("/o=", StringComparison.OrdinalIgnoreCase) || address.StartsWith("EX:", StringComparison.OrdinalIgnoreCase);

    private async Task<string?> FindSmtpAddressAsync(string legacyAddress, CancellationToken ct)
    {
        var dn = legacyAddress.StartsWith("EX:", StringComparison.OrdinalIgnoreCase) ? legacyAddress[3..] : legacyAddress;
        // The current legacyExchangeDN matches as EX:; a mailbox moved between organizations keeps its old one as X500.
        foreach (var entry in new[] { "EX:" + dn, "X500:" + dn })
        {
            var request = M("ResolveNames",
                new XAttribute("ReturnFullContactData", "false"),
                new XAttribute("SearchScope", "ActiveDirectory"),
                M("UnresolvedEntry", entry));
            try
            {
                var message = ResponseMessages(await ExecuteAsync(request, ct)).FirstOrDefault();
                var address = ParseMailbox(message?.Element(MNs + "ResolutionSet")?.Element(TNs + "Resolution")?.Element(TNs + "Mailbox"))?.Address;
                if (!string.IsNullOrEmpty(address) && address.Contains('@')) return address;
            }
            catch (EwsException)
            {
                // Not resolvable this way; try the next form.
            }
        }
        return null;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[]? TryBase64(string value)
    {
        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? Entry(XElement? dictionary, string key)
    {
        var value = (string?)dictionary?.Elements(TNs + "Entry").FirstOrDefault(e => (string?)e.Attribute("Key") == key);
        if (string.IsNullOrWhiteSpace(value)) return null;
        // Directory entries come back as "SMTP:user@domain".
        return value.StartsWith("SMTP:", StringComparison.OrdinalIgnoreCase) ? value[5..] : value;
    }

    /// <summary>
    /// PidLidEmail1OriginalDisplayName (MS-OXOCNTC): the SMTP address behind e-mail 1. When the address belongs to a
    /// mailbox of the organization, Exchange stores e-mail 1 in its internal form (legacyExchangeDN) and EWS returns
    /// that; this property keeps the address the contact was saved with.
    /// </summary>
    private static XElement Email1SmtpField() => T("ExtendedFieldURI",
        new XAttribute("DistinguishedPropertySetId", "Address"),
        new XAttribute("PropertyId", "32900"),
        new XAttribute("PropertyType", "String"));

    private static XElement Email1SmtpProperty(string address) => T("ExtendedProperty", Email1SmtpField(), T("Value", address));

    private static string? ContactEmail(XElement item)
    {
        var email = Entry(item.Element(TNs + "EmailAddresses"), "EmailAddress1");
        if (email is null || !IsLegacyAddress(email)) return email;
        var smtp = item.Elements(TNs + "ExtendedProperty")
            .Where(p => (string?)p.Element(TNs + "ExtendedFieldURI")?.Attribute("PropertyId") == "32900")
            .Select(p => (string?)p.Element(TNs + "Value")).FirstOrDefault();
        return smtp?.Contains('@') == true ? smtp.Trim() : email;
    }

    private static ContactInfo ParseContact(XElement item) => new(
        ParseItemId(item.Element(TNs + "ItemId")),
        (string?)item.Element(TNs + "DisplayName") ?? "",
        ContactEmail(item),
        (string?)item.Element(TNs + "CompanyName"),
        (string?)item.Element(TNs + "JobTitle"),
        (string?)item.Element(TNs + "Department"),
        Entry(item.Element(TNs + "PhoneNumbers"), "BusinessPhone"),
        Entry(item.Element(TNs + "PhoneNumbers"), "MobilePhone"),
        item.Name.LocalName == "DistributionList",
        (string?)item.Element(TNs + "GivenName"),
        (string?)item.Element(TNs + "Surname"),
        Entry(item.Element(TNs + "EmailAddresses"), "EmailAddress2"),
        Entry(item.Element(TNs + "EmailAddresses"), "EmailAddress3"));
}
