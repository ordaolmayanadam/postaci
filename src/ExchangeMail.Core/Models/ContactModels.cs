namespace ExchangeMail.Core.Models;

/// <summary>A personal contact (has an ItemId) or a global address list entry (ItemId is null).</summary>
public sealed record ContactInfo(
    EwsItemId? ItemId,
    string DisplayName,
    string? Email,
    string? Company,
    string? JobTitle,
    string? Department,
    string? BusinessPhone,
    string? MobilePhone,
    bool IsDistributionList = false,
    string? GivenName = null,
    string? Surname = null,
    string? Email2 = null,
    string? Email3 = null)
{
    public bool IsDirectoryEntry => ItemId is null;
}

/// <summary>A company directory (Active Directory) entry with its place in the organization.</summary>
public sealed record DirectoryPerson(
    string DisplayName,
    string? Email,
    string? JobTitle,
    string? Department,
    string? Company,
    string? Office,
    string? BusinessPhone,
    string? MobilePhone,
    string? ManagerName,
    string? ManagerEmail,
    IReadOnlyList<MailboxAddress> DirectReports,
    byte[]? Photo,
    bool IsDistributionList = false);

/// <summary>The automatic reply (out of office) that a message to someone gets now; times are set when it is scheduled.</summary>
public sealed record AutomaticReply(string Message, DateTimeOffset? Start, DateTimeOffset? End);

/// <summary>One member of a distribution list; <see cref="IsGroup"/> for a list nested in it.</summary>
public sealed record DistributionListMember(MailboxAddress Address, bool IsGroup);

/// <summary>A distribution list's members (Exchange may return only the first part of a very large list).</summary>
public sealed record DistributionListMembers(IReadOnlyList<DistributionListMember> Members, int TotalCount);

public sealed record ContactPage(IReadOnlyList<ContactInfo> Items, int TotalCount, int NextOffset, bool IsLastPage);

public sealed class NewContact
{
    public string GivenName { get; init; } = "";
    public string Surname { get; init; } = "";
    public string Email { get; init; } = "";
    public string Company { get; init; } = "";
    public string JobTitle { get; init; } = "";
    public string Department { get; init; } = "";
    public string BusinessPhone { get; init; } = "";
    public string MobilePhone { get; init; } = "";
}

/// <summary>
/// What Exchange tells a sender about one recipient before sending (MailTips, as Outlook shows them). Counts and the
/// size limit are null when Exchange did not say.
/// </summary>
public sealed record RecipientMailTips(
    string Address,
    AutomaticReply? OutOfOffice,
    bool MailboxFull,
    string? CustomTip,
    int? TotalMemberCount,
    int? ExternalMemberCount,
    long? MaxMessageSize,
    bool DeliveryRestricted,
    bool IsModerated,
    bool InvalidRecipient);
