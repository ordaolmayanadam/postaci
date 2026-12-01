using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>How a recipient pill is drawn: plain, marked by a warning, or as outside the organization.</summary>
public enum RecipientMark { None, Warning, External }

/// <summary>
/// Recipient pills in a new message and the To/Cc/Bcc text behind them ("Elif Kaya &lt;elif@x&gt;; ali@y"), which
/// stays what the message is built from. Text that is no address yet stays text.
/// </summary>
public static class RecipientTokens
{
    /// <summary>The addresses in the text as pills, and what is not (yet) an address.</summary>
    public static (IReadOnlyList<MailboxAddress> Pills, string Typing) Split(string? text)
    {
        var pills = new List<MailboxAddress>();
        var rest = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return (pills, "");
        foreach (var raw in RecipientParser.SplitTokens(text))
        {
            var token = raw.Trim();
            if (token.Length == 0) continue;
            if (TryParse(token, out var address))
            {
                if (!pills.Any(p => string.Equals(p.Address, address.Address, StringComparison.OrdinalIgnoreCase))) pills.Add(address);
            }
            else rest.Add(token);
        }
        return (pills, string.Join("; ", rest));
    }

    /// <summary>Typed text as one address ("ali@x" or "Ali &lt;ali@x&gt;"), or false.</summary>
    public static bool TryParse(string text, out MailboxAddress address)
    {
        var found = RecipientParser.ParseNamed(text);
        address = found.Count == 1 ? found[0] : new MailboxAddress(null, "");
        return found.Count == 1;
    }

    /// <summary>The text for the pills and the text still being typed.</summary>
    public static string Join(IEnumerable<MailboxAddress> pills, string? rest)
    {
        var parts = pills.Select(Format).ToList();
        if (!string.IsNullOrWhiteSpace(rest)) parts.Add(rest.Trim());
        return string.Join("; ", parts);
    }

    /// <summary>Whether two recipient texts name the same addresses, whatever their order, names or case.</summary>
    public static bool SameAddresses(string? first, string? second)
    {
        var a = RecipientParser.Parse(first, out var invalidA).Concat(invalidA).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var b = RecipientParser.Parse(second, out var invalidB).Concat(invalidB).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return a.SetEquals(b);
    }

    /// <summary>
    /// People for the name being typed last in a recipient field ("Elif Kaya; me" looks up "me"), from the
    /// directory; nothing for fewer than two letters, a typed address or when the server cannot answer.
    /// </summary>
    /// <summary>
    /// The directory's name for an address (a recipient typed as a plain address), or null when it has none or the
    /// lookup fails: the pill then keeps showing the address.
    /// </summary>
    public static async Task<string?> FindNameAsync(Core.Ews.EwsClient client, string address, CancellationToken ct)
    {
        try
        {
            var found = await client.ResolveNamesAsync(address, ct);
            var name = found.FirstOrDefault(f => string.Equals(f.Address, address, StringComparison.OrdinalIgnoreCase))?.Name?.Trim();
            return string.IsNullOrEmpty(name) || string.Equals(name, address, StringComparison.OrdinalIgnoreCase) ? null : name;
        }
        catch (Exception ex) when (ex is Core.Ews.EwsException or HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public static async Task<IReadOnlyList<MailboxAddress>> SuggestAsync(Core.Ews.EwsClient client, string fieldText, CancellationToken ct)
    {
        var token = RecipientParser.LastToken(fieldText);
        if (token.Length < 2 || token.Contains('@')) return [];
        try
        {
            return await client.ResolveNamesAsync(token, ct);
        }
        catch (Core.Ews.EwsException)
        {
            return [];
        }
    }

    private static string Format(MailboxAddress a)
    {
        if (string.IsNullOrWhiteSpace(a.Name) || a.Name == a.Address) return a.Address;
        var name = a.Name.IndexOfAny([',', ';', '"', '<', '>']) >= 0 ? $"\"{a.Name.Replace("\"", "", StringComparison.Ordinal)}\"" : a.Name;
        return $"{name} <{a.Address}>";
    }

    /// <summary>The pills Exchange's MailTips mark: any warning, or only being outside the organization.</summary>
    public static IReadOnlyDictionary<string, RecipientMark> Marks(IEnumerable<RecipientMailTips> tips, long messageBytes)
    {
        var marks = new Dictionary<string, RecipientMark>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tips)
        {
            var warning = t.InvalidRecipient || t.DeliveryRestricted || t.MailboxFull || t.OutOfOffice is not null || t.IsModerated
                || t.CustomTip is not null || t.TotalMemberCount >= MailTipsText.LargeAudience
                || (t.MaxMessageSize is > 0 and var max && messageBytes > max)
                || (t.ExternalMemberCount > 0 && t.TotalMemberCount > 1);
            if (warning) marks[t.Address] = RecipientMark.Warning;
            else if (t.ExternalMemberCount > 0) marks[t.Address] = RecipientMark.External;
        }
        return marks;
    }
}

/// <summary>
/// One recipient pill. <see cref="IsAddress"/> is false for typed text that is no address (sending then reports it,
/// as before pills); <see cref="Mark"/> follows the MailTips.
/// </summary>
public sealed partial class RecipientPillViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public RecipientPillViewModel(MailboxAddress address) => Address = address;

    /// <summary>Typed text as a pill: an address when it is one.</summary>
    public static RecipientPillViewModel FromText(string text) =>
        RecipientTokens.TryParse(text, out var address) ? new(address) : new(new MailboxAddress(null, text.Trim())) { IsAddress = false };

    public MailboxAddress Address { get; private set; }
    public bool IsAddress { get; private init; } = true;

    /// <summary>Whether the pill shows only an address, so the directory's name can be looked up for it.</summary>
    public bool NeedsName => IsAddress && (string.IsNullOrWhiteSpace(Address.Name) || string.Equals(Address.Name, Address.Address, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gives a pill typed as an address the person's name ("emma@x" becomes "Emma Clarke"); the address stays.</summary>
    public void SetName(string name)
    {
        if (!NeedsName || string.IsNullOrWhiteSpace(name)) return;
        Address = Address with { Name = name.Trim() };
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(Display));
    }
    public string Display => Address.Display;
    public string Tooltip => Address.Address;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    [CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(HasWarning), nameof(IsExternal), nameof(ShowInitials))]
    private RecipientMark _mark;

    /// <summary>Marked by a warning (also a typed text that is no address).</summary>
    public bool HasWarning => Mark == RecipientMark.Warning || !IsAddress;
    public bool IsExternal => Mark == RecipientMark.External && IsAddress;

    /// <summary>The person's initials on their color (as in the lists); outside the organization the globe instead.</summary>
    public bool ShowInitials => IsAddress && !IsExternal;
}
