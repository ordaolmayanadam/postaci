using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ExchangeMail.App.Controls;

/// <summary>
/// Picks the folder to move mail to (see <see cref="MoveTargets"/>): typing narrows the list, Enter takes the first
/// folder shown, Down goes into the list. <see cref="Chosen"/> tells which folder was picked.
/// </summary>
public sealed partial class MoveFolderPicker : UserControl
{
    private readonly IReadOnlyList<FolderViewModel> _targets;
    private readonly IReadOnlyList<string> _recent;

    public MoveFolderPicker(IReadOnlyList<FolderViewModel> targets, IReadOnlyList<string> recentIds)
    {
        _targets = targets;
        _recent = recentIds;
        InitializeComponent();
        Show("");
    }

    public event EventHandler<FolderViewModel>? Chosen;

    /// <summary>Puts the cursor in the search box (when the flyout opens).</summary>
    public void FocusFilter() => Filter.Focus(FocusState.Programmatic);

    private void Show(string filter) => List.ItemsSource = MoveTargets.Entries(_targets, _recent, filter);

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Show(Filter.Text);

    private void OnFilterKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var first = (List.ItemsSource as IReadOnlyList<MoveEntry>)?.FirstOrDefault(entry => entry.IsFolder);
        if (e.Key == VirtualKey.Enter && first?.Folder is { } folder)
        {
            e.Handled = true;
            Chosen?.Invoke(this, folder);
        }
        else if (e.Key == VirtualKey.Down && first is not null && List.ContainerFromItem(first) is ListViewItem row)
        {
            e.Handled = true;
            row.Focus(FocusState.Keyboard);
        }
    }

    /// <summary>
    /// Headings and separators can be neither clicked nor focused. Not disabled: that would draw the heading fainter
    /// than its secondary text color.
    /// </summary>
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is MoveEntry entry)
        {
            args.ItemContainer.IsHitTestVisible = entry.IsFolder;
            args.ItemContainer.IsTabStop = entry.IsFolder;
        }
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is MoveEntry { Folder: { } folder }) Chosen?.Invoke(this, folder);
    }
}
