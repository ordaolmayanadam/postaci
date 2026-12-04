using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace ExchangeMail.App.Controls;

/// <summary>
/// A segment of the toolkit's Segmented that tells screen readers whether it is the chosen one. The toolkit's segments
/// (8.2) show up as plain list items: no "selected", and they cannot be chosen through UI Automation. This one is a
/// selectable item, like a radio button, and says so when it becomes chosen. It keeps the toolkit's look (the default
/// style is still the one of SegmentedItem).
/// </summary>
public partial class AccessibleSegmentedItem : SegmentedItem
{
    public AccessibleSegmentedItem() =>
        RegisterPropertyChangedCallback(IsSelectedProperty, (_, _) =>
            (FrameworkElementAutomationPeer.FromElement(this) as Peer)?.SelectionChanged(IsSelected));

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private Selector? Owner => ItemsControl.ItemsControlFromItemContainer(this) as Selector;

    private sealed partial class Peer(AccessibleSegmentedItem item) : ListViewItemAutomationPeer(item), ISelectionItemProvider
    {
        public bool IsSelected => item.IsSelected;

        public IRawElementProviderSimple? SelectionContainer =>
            item.Owner is { } owner && FrameworkElementAutomationPeer.FromElement(owner) is { } peer ? ProviderFromPeer(peer) : null;

        public void Select()
        {
            if (item.Owner is { } owner) owner.SelectedIndex = owner.IndexFromContainer(item);
        }

        // One segment is always chosen: adding chooses this one, removing has nothing to leave chosen instead.
        public void AddToSelection() => Select();

        public void RemoveFromSelection() { }

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.SelectionItem ? this : base.GetPatternCore(patternInterface);

        public void SelectionChanged(bool selected)
        {
            RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !selected, selected);
            if (selected) RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
    }
}
