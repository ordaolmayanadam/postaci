using System.ComponentModel;
using ExchangeMail.App.Helpers;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;

namespace ExchangeMail.App.Controls;

/// <summary>
/// Card shown in a flyout for a sender or recipient: directory details, the manager chain above the person (top first,
/// each level indented) and direct reports. Names in the chain open their own card in place. Embedded in the Contacts
/// page it leaves out what the page shows itself (photo, name, addresses, buttons) and names open there.
/// </summary>
public sealed partial class PersonCard : UserControl
{
    private const double IndentStep = 14;
    private const double LinkPadding = 4;

    private readonly PersonCardViewModel _vm;
    private readonly Action<MailboxAddress>? _compose;
    private readonly StackPanel _root = new() { Spacing = 12 };
    private readonly bool _embedded;
    private readonly Action<MailboxAddress>? _open;
    private readonly Action<MailboxAddress>? _sendFile;
    private readonly Action<MailboxAddress>? _schedule;

    /// <param name="theme">The theme of the page it opens from (a flyout is outside the page and doesn't inherit it).</param>
    /// <param name="embedded">Part of a page (Contacts): no header or contact lines, no own scrolling.</param>
    /// <param name="open">Where a name in the chain or the members opens; null opens it in this card.</param>
    /// <param name="sendFile">"Send file" (files picked, then a new message); null shows no button.</param>
    /// <param name="schedule">"Schedule meeting" (the new event dialog with the person invited); null shows no button.</param>
    public PersonCard(PersonCardViewModel vm, ElementTheme theme, Action<MailboxAddress>? compose, bool embedded = false, Action<MailboxAddress>? open = null,
        Action<MailboxAddress>? sendFile = null, Action<MailboxAddress>? schedule = null)
    {
        _sendFile = sendFile;
        _schedule = schedule;
        _vm = vm;
        RequestedTheme = theme;
        _compose = compose;
        _embedded = embedded;
        _open = open;
        if (embedded)
        {
            // The Contacts page spaces its card's parts by 16.
            _root.Spacing = 16;
            Content = _root;
        }
        else
        {
            // Wide enough for its four buttons on one line, at any interface text size.
            _root.Width = 520 * Ui.TextScale;
            Content = new ScrollViewer { Content = _root, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) };
        }
        _vm.PropertyChanged += OnChanged;
        Unloaded += (_, _) => _vm.PropertyChanged -= OnChanged;
        Render();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => Render();

    private void Render()
    {
        _root.Children.Clear();
        var person = _vm.Person;
        var address = _vm.Address;

        // The Contacts page shows the photo, name and contact details itself.
        if (!_embedded) AddHeader(person, address);

        if (_vm.IsLoading)
        {
            _root.Children.Add(new ProgressRing { IsActive = true, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left });
            return;
        }
        if (_vm.ErrorMessage is { } error)
        {
            _root.Children.Add(Text(error, 12 * Ui.TextScale, FontWeights.Normal, wrap: true));
            return;
        }

        if (_embedded) AddPillLine(_root, "\uE787", _vm.TodayPill);
        else AddContactLines(person, address);

        if (person is null)
        {
            // Outside the company there is nothing to add to what the page shows.
            if (!_embedded) _root.Children.Add(Secondary(Strings.Person_NotInDirectory));
            return;
        }

        if (_vm.AutomaticReply is not null)
        {
            _root.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Informational,
                Title = _vm.AutomaticReplyTitle,
                Message = _vm.AutomaticReplyText,
            });
        }

        if (person.IsDistributionList)
        {
            AddMembers();
            return;
        }

        // Organization: managers from the top down, then the person, each one level further in.
        if (_vm.Managers.Count > 0 || _vm.IsLoadingManagers)
        {
            _root.Children.Add(Section(Strings.Person_Organization));
            var chain = new StackPanel { Spacing = 2 };
            for (var i = 0; i < _vm.Managers.Count; i++)
                chain.Children.Add(PersonRow(_vm.Managers[i], i, isSelf: false));
            if (_vm.IsLoadingManagers)
                chain.Children.Add(new ProgressRing { IsActive = true, Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(_vm.Managers.Count * IndentStep, 4, 0, 4) });
            chain.Children.Add(PersonRow(person, _vm.Managers.Count, isSelf: true));
            _root.Children.Add(chain);
        }

        if (person.DirectReports.Count > 0)
        {
            _root.Children.Add(Section(Loc.Format(Strings.Person_DirectReports, person.DirectReports.Count)));
            var reports = new StackPanel { Spacing = 0 };
            foreach (var report in person.DirectReports.OrderBy(r => r.Display, StringComparer.CurrentCultureIgnoreCase))
                reports.Children.Add(Link(report.Display, report, 0));
            _root.Children.Add(reports);
        }
    }

    private void AddHeader(DirectoryPerson? person, MailboxAddress? address)
    {
        var picture = new PersonPicture
        {
            Width = 56,
            Height = 56,
            DisplayName = person?.DisplayName ?? address?.Display ?? "",
            Style = Ui.AvatarStyle(person?.Email ?? address?.Address ?? address?.Display),
        };
        if (person?.Photo is { } photo) _ = SetPhotoAsync(picture, photo);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        names.Children.Add(Text(person?.DisplayName ?? address?.Display ?? "", 16 * Ui.TextScale, FontWeights.SemiBold, selectable: true));
        // As the Contacts card: the title, then department and company together on one line.
        if (_vm.Title.Length > 0) names.Children.Add(Text(_vm.Title, 14 * Ui.TextScale, FontWeights.Normal, wrap: true));
        if (_vm.Organization.Length > 0) names.Children.Add(Secondary(_vm.Organization));
        var header = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        header.Children.Add(picture);
        Grid.SetColumn(names, 1);
        header.Children.Add(names);
        _root.Children.Add(header);
    }

    /// <summary>Today's status, the address, office and phones, and the Send email and Copy address buttons.</summary>
    private void AddContactLines(DirectoryPerson? person, MailboxAddress? address)
    {
        var email = person?.Email ?? address?.Address;
        var lines = new StackPanel { Spacing = 6 };
        AddPillLine(lines, "\uE787", _vm.TodayPill);
        AddLine(lines, "\uE715", email);
        AddLine(lines, "\uE821", person?.Office);
        AddLine(lines, "\uE717", person?.BusinessPhone);
        AddLine(lines, "\uE8EA", person?.MobilePhone);
        if (lines.Children.Count > 0) _root.Children.Add(lines);

        if (string.IsNullOrEmpty(email) || !email.Contains('@')) return;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (_compose is not null)
        {
            var send = new Button { Content = Strings.Contacts_SendEmail, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            send.Click += (_, _) => _compose(new MailboxAddress(person?.DisplayName ?? address?.Name, email));
            actions.Children.Add(send);
        }
        var target = new MailboxAddress(person?.DisplayName ?? address?.Name, email);
        if (_sendFile is not null)
        {
            var file = new Button { Content = Strings.Person_SendFile };
            file.Click += (_, _) => _sendFile(target);
            actions.Children.Add(file);
        }
        if (_schedule is not null)
        {
            var meeting = new Button { Content = Strings.Person_ScheduleMeeting };
            meeting.Click += (_, _) => _schedule(target);
            actions.Children.Add(meeting);
        }
        var copy = new Button { Content = Strings.Person_CopyAddress };
        copy.Click += (_, _) =>
        {
            var package = new DataPackage();
            package.SetText(email);
            Clipboard.SetContent(package);
        };
        actions.Children.Add(copy);
        _root.Children.Add(actions);
    }
    /// <summary>A distribution list's members; each opens its card in place (a nested list shows its own members).</summary>
    private void AddMembers()
    {
        if (_vm.IsLoadingMembers)
        {
            _root.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left });
            return;
        }
        if (_vm.Members is not { } list) return;
        const int Shown = 100;
        _root.Children.Add(Section(Loc.Format(Strings.Person_Members, list.TotalCount)));
        var members = new StackPanel { Spacing = 0 };
        foreach (var member in list.Members.OrderBy(m => !m.IsGroup).ThenBy(m => m.Address.Display, StringComparer.CurrentCultureIgnoreCase).Take(Shown))
            members.Children.Add(Link(member.Address.Display, member.Address, 0, member.IsGroup));
        _root.Children.Add(members);
        var hidden = list.TotalCount - Math.Min(Shown, list.Members.Count);
        if (hidden > 0) _root.Children.Add(Secondary(Loc.Format(Strings.Person_MoreMembers, hidden)));
    }

    private FrameworkElement PersonRow(DirectoryPerson p, int level, bool isSelf)
    {
        var indent = level * IndentStep;
        if (isSelf)
        {
            var self = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(indent, 4, 0, 4), Style = Ui.AppStyle("PersonCardSelfStyle"),
            };
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(Text(p.DisplayName, 14 * Ui.TextScale, FontWeights.SemiBold));
            if (p.JobTitle is { } title) lines.Children.Add(Secondary(title));
            self.Children.Add(SmallPicture(p.DisplayName, p.Email, group: false));
            self.Children.Add(lines);
            return self;
        }
        return Link(p.DisplayName + (p.JobTitle is { } t ? " · " + t : ""), new MailboxAddress(p.DisplayName, p.Email ?? ""), indent);
    }

    /// <summary>
    /// A name that opens that person's card in place, after their initials in their color (as in the recipient boxes),
    /// or the group picture for a distribution list.
    /// </summary>
    private HyperlinkButton Link(string text, MailboxAddress target, double indent, bool group = false)
    {
        // A grid, so a long name ends in "…" instead of running past the card's edge.
        var content = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        content.Children.Add(SmallPicture(target.Display, target.Address, group));
        var name = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 1);
        content.Children.Add(name);
        // The picture starts at the indent, level with the section heading; the padding (the hover area) reaches past it.
        var link = new HyperlinkButton
        {
            Content = content,
            Padding = new Thickness(LinkPadding, 2, LinkPadding, 2),
            Margin = new Thickness(indent - LinkPadding, 0, 0, 0),
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        link.Click += (_, _) =>
        {
            if (_open is not null) _open(target);
            else _ = _vm.LoadAsync(target);
        };
        return link;
    }

    /// <summary>20 px initials (or group picture) beside a name; the name itself is what screen readers hear.</summary>
    private static PersonPicture SmallPicture(string name, string? address, bool group)
    {
        var picture = new PersonPicture
        {
            Width = 20, Height = 20, DisplayName = name, IsGroup = group, VerticalAlignment = VerticalAlignment.Center,
            Style = Ui.AvatarStyle(string.IsNullOrWhiteSpace(address) ? name : address),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(picture, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return picture;
    }

    private static void AddLine(Panel lines, string glyph, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        // A grid, so a value longer than the card ends in "…" instead of running past its edge.
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16 * Ui.TextScale, Style = Ui.AppStyle("SecondaryIconStyle") });
        var text = Text(value, 14 * Ui.TextScale, FontWeights.Normal, selectable: true);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        lines.Children.Add(row);
    }

    /// <summary>Today's free/busy as a pill in the colors of a meeting's attendance pills, beside the calendar icon.</summary>
    private static void AddPillLine(Panel lines, string glyph, AttendancePill? pill)
    {
        if (pill is null) return;
        var row = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16 * Ui.TextScale, VerticalAlignment = VerticalAlignment.Center, Style = Ui.AppStyle("SecondaryIconStyle") });
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        content.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { VerticalAlignment = VerticalAlignment.Center, Style = Ui.AppStyle(pill.DotStyle) });
        content.Children.Add(new TextBlock { Text = pill.Text, FontSize = 12 * Ui.TextScale, TextWrapping = TextWrapping.Wrap });
        var badge = new Border { Child = content, HorizontalAlignment = HorizontalAlignment.Left, Style = Ui.AppStyle(pill.PillStyle) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(badge, pill.Text);
        Grid.SetColumn(badge, 1);
        row.Children.Add(badge);
        lines.Children.Add(row);
    }

    private static TextBlock Section(string text) =>
        new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 14 * Ui.TextScale, Margin = new Thickness(0, 4, 0, 0) };

    private static TextBlock Secondary(string text)
    {
        var block = Text(text, 12 * Ui.TextScale, FontWeights.Normal, wrap: true);
        block.Style = Ui.AppStyle("SecondaryTextStyle");
        return block;
    }

    private static TextBlock Text(string text, double size, Windows.UI.Text.FontWeight weight, bool selectable = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        IsTextSelectionEnabled = selectable,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static async Task SetPhotoAsync(PersonPicture picture, byte[] photo)
    {
        try
        {
            using var stream = new MemoryStream(photo);
            var image = new BitmapImage();
            await image.SetSourceAsync(stream.AsRandomAccessStream());
            picture.ProfilePicture = image;
        }
        catch (Exception)
        {
            // An unreadable photo leaves the initials.
        }
    }
}