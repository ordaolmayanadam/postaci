using System.Collections.ObjectModel;
using CommunityToolkit.WinUI.Controls;
using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace ExchangeMail.App.Controls;

/// <summary>
/// Recipients as pills over the To/Cc/Bcc text the message is built from (<see cref="Value"/>, see
/// <see cref="RecipientTokens"/>): the pills and what is still being typed. Suggestions come from
/// <see cref="SuggestAsync"/>; a clicked pill shows the card <see cref="CardFor"/> makes.
/// </summary>
public sealed partial class RecipientBox : UserControl
{
    private readonly ObservableCollection<RecipientPillViewModel> _pills = [];
    private CancellationTokenSource? _suggestions;

    public RecipientBox()
    {
        InitializeComponent();
        Header = null; // no label until one is set (see Header)
        Box.ItemsSource = _pills;
        // The template's text boxes exist once the box has been laid out (a hidden Bcc box only when shown), and new
        // ones as pills change.
        Box.SizeChanged += (_, _) =>
        {
            NameTextInputs();
            MakeRoomForTrailing();
        };
        Box.GotFocus += OnBoxGotFocus;
        _pills.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, NameTextInputs);
        _pills.CollectionChanged += (_, e) =>
        {
            foreach (var pill in e.NewItems?.OfType<RecipientPillViewModel>() ?? [])
            {
                pill.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(RecipientPillViewModel.HasWarning)) Paint(pill);
                };
                if (pill.NeedsName) _ = NamePillAsync(pill);
            }
        };
        // The warning fill is this control's theme's; repaint when that changes.
        ActualThemeChanged += (_, _) =>
        {
            foreach (var pill in _pills) Paint(pill);
        };
    }

    public static readonly DependencyProperty TrailingProperty = DependencyProperty.Register(
        nameof(Trailing), typeof(object), typeof(RecipientBox), new PropertyMetadata(null));

    /// <summary>Shown inside the box's right end, on its first line (see TrailingHost in RecipientBox.xaml).</summary>
    public object? Trailing
    {
        get => GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }

    private double _trailingWidth;
    private ItemsPresenter? _presenter;
    private Thickness _presenterMargin;

    private void OnTrailingSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _trailingWidth = e.NewSize.Width;
        MakeRoomForTrailing();
    }

    /// <summary>
    /// Narrows the pills and the text box by <see cref="Trailing"/>'s width, so nothing runs under it. The template
    /// hands the box's Padding to its ItemsPresenter, which does not narrow the wrap panel by it (measured), so the
    /// presenter's margin grows instead. The presenter exists once the template has been applied (see the constructor).
    /// </summary>
    private void MakeRoomForTrailing()
    {
        if (_presenter is null)
        {
            if (_trailingWidth == 0 || Find<ItemsPresenter>(Box) is not { } presenter) return;
            _presenter = presenter;
            _presenterMargin = presenter.Margin;
        }
        _presenter.Margin = _presenterMargin with { Right = _presenterMargin.Right + _trailingWidth };
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is RecipientPillViewModel pill) Paint(pill, args.ItemContainer);
    }

    /// <summary>
    /// A warned pill in the caution fill of the warnings bar, others in the toolkit's own look. The brushes come from
    /// a style (WarningSwatch), so they are this control's theme's, not Windows'.
    /// </summary>
    private void Paint(RecipientPillViewModel pill, Control? container = null)
    {
        if ((container ?? Box.ContainerFromItem(pill) as Control) is not { } item) return;
        if (pill.HasWarning)
        {
            item.Background = WarningSwatch.Background;
            item.BorderBrush = WarningSwatch.BorderBrush;
        }
        else
        {
            item.ClearValue(BackgroundProperty);
            item.ClearValue(BorderBrushProperty);
        }
    }

    /// <summary>Recipients found for the typed text (directory and recent addresses).</summary>
    public Func<string, CancellationToken, Task<IReadOnlyList<MailboxAddress>>>? SuggestAsync { get; set; }

    /// <summary>
    /// The directory's name for an address, or null: a pill typed as a plain address then shows the person's name
    /// (the address stays in its tooltip and in <see cref="Value"/>).
    /// </summary>
    public Func<string, CancellationToken, Task<string?>>? NameFor { get; set; }

    private async Task NamePillAsync(RecipientPillViewModel pill)
    {
        if (NameFor is null) return;
        var name = await NameFor(pill.Address.Address, CancellationToken.None);
        // The pill may have been removed meanwhile.
        if (name is null || !_pills.Contains(pill)) return;
        pill.SetName(name);
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The person card for a pill, or null for none.</summary>
    public Func<MailboxAddress, FrameworkElement?>? CardFor { get; set; }

    /// <summary>Raised when the pills or the typed text changed; read <see cref="Value"/>.</summary>
    public event EventHandler? ValueChanged;

    /// <summary>What screen readers call the field ("Bilgi").</summary>
    public string FieldName
    {
        get => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Box);
        set
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Box, value);
            // The toolkit's automation peer reads the element's Name before AutomationProperties.Name.
            Box.Name = value;
            if (Box.IsLoaded) NameTextInputs();
        }
    }

    /// <summary>
    /// Gives the text boxes recipients are typed in the field's name too: a screen reader announces it when the cursor
    /// gets there, and without it reads nothing (or the placeholder). They are parts of the toolkit's template, made
    /// as the box loads and as pills come and go, so they are found in the visual tree then (a style through
    /// AutoSuggestBoxTextBoxStyle is refused by the toolkit at run time).
    /// </summary>
    private void NameTextInputs()
    {
        var name = FieldName;
        if (string.IsNullOrEmpty(name)) return;
        foreach (var box in TextBoxesIn(Box)) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, name);
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) return t;
            if (Find<T>(child) is { } found) return found;
        }
        return null;
    }

    private static IEnumerable<TextBox> TextBoxesIn(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox box) yield return box;
            else foreach (var inner in TextBoxesIn(child)) yield return inner;
        }
    }

    /// <summary>A text box getting the cursor is named right away, in case it was made after the last look.</summary>
    private void OnBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox box && !string.IsNullOrEmpty(FieldName))
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, FieldName);
    }

    /// <summary>
    /// A label above the field, laid out as a text box's header (the toolkit's template has the same part). That part
    /// keeps its 8 px bottom margin even when empty, which pushes the field below a label beside it (a new message's
    /// "Kime"); without a header the margin is set to zero through the template's own resource (lightweight styling).
    /// </summary>
    public object? Header
    {
        get => Box.Header;
        set
        {
            Box.Header = value;
            if (value is null) Box.Resources[HeaderMarginKey] = new Thickness(0);
            else Box.Resources.Remove(HeaderMarginKey);
        }
    }

    private const string HeaderMarginKey = "TextBoxTopHeaderMargin";

    public string PlaceholderText
    {
        get => Box.PlaceholderText;
        set => Box.PlaceholderText = value;
    }

    /// <summary>The recipients as text: "Elif Kaya &lt;elif@x&gt;; ali@y; still typing".</summary>
    public string Value => RecipientTokens.Join(_pills.Select(p => p.Address), Box.Text);

    /// <summary>The people added as tokens, with the names they were picked with (an address typed in has none).</summary>
    public IReadOnlyList<MailboxAddress> People => [.. _pills.Select(p => p.Address)];

    /// <summary>Shows the recipients of a text (a reply's, a draft's): addresses as pills, the rest as typed text.</summary>
    public void SetValue(string text)
    {
        var (pills, typing) = RecipientTokens.Split(text);
        _pills.Clear();
        foreach (var address in pills) _pills.Add(new RecipientPillViewModel(address));
        Box.Text = typing;
    }

    /// <summary>Marks the pills by their MailTips (a warning, or outside the organization).</summary>
    public void ApplyMarks(IReadOnlyDictionary<string, RecipientMark> marks)
    {
        foreach (var pill in _pills)
            pill.Mark = marks.TryGetValue(pill.Address.Address, out var mark) ? mark : RecipientMark.None;
    }

    public new bool Focus(FocusState state) => Box.Focus(state);

    // Typed text ended with ";": a pill, an address when it is one (otherwise sending reports it, as before).
    private void OnPillAdding(TokenizingTextBox sender, TokenItemAddingEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.TokenText))
        {
            args.Cancel = true;
            return;
        }
        args.Item = RecipientPillViewModel.FromText(args.TokenText);
    }

    private void OnPillsChanged(TokenizingTextBox sender, object args) => ValueChanged?.Invoke(this, EventArgs.Empty);

    private async void OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        ValueChanged?.Invoke(this, EventArgs.Empty);
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput || SuggestAsync is null) return;

        _suggestions?.Cancel();
        var cts = _suggestions = new CancellationTokenSource();
        try
        {
            await Task.Delay(300, cts.Token); // typing pauses
            var found = await SuggestAsync(sender.Text, cts.Token);
            if (!cts.IsCancellationRequested)
                Box.SuggestedItemsSource = found
                    .Where(f => !_pills.Any(p => string.Equals(p.Address.Address, f.Address, StringComparison.OrdinalIgnoreCase)))
                    .Select(f => new RecipientPillViewModel(f)).ToList();
        }
        catch (OperationCanceledException)
        {
        }
    }

    // Enter on typed text that is an address makes it a pill, as ";" does.
    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is not null || !RecipientTokens.TryParse(args.QueryText, out var address)) return;
        if (!_pills.Any(p => string.Equals(p.Address.Address, address.Address, StringComparison.OrdinalIgnoreCase)))
            _pills.Add(new RecipientPillViewModel(address));
        Box.Text = "";
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnPillClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not RecipientPillViewModel { IsAddress: true } pill || CardFor?.Invoke(pill.Address) is not { } card) return;
        var anchor = Box.ContainerFromItem(pill) as FrameworkElement ?? Box;
        // A flyout is at most 456 wide by default; the person card is wider.
        var wide = new Style(typeof(FlyoutPresenter));
        wide.Setters.Add(new Setter(MaxWidthProperty, double.PositiveInfinity));
        new Flyout { Content = card, Placement = FlyoutPlacementMode.Bottom, FlyoutPresenterStyle = wide }.ShowAt(anchor);
    }
}
