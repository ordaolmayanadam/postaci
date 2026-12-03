using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ExchangeMail.App.Views;

/// <summary>
/// The folder list: a folder's menu (right click, Shift+F10 or the menu key) and showing or hiding its subfolders
/// (the chevron, or → and ←).
/// </summary>
public sealed partial class MailPage
{
    private MenuFlyout? _folderMenu;

    /// <summary>One menu for every folder row (set on the rows' style), filled for the row it opens on.</summary>
    private MenuFlyout FolderMenu
    {
        get
        {
            if (_folderMenu is null)
            {
                _folderMenu = new MenuFlyout();
                _folderMenu.Opening += OnFolderMenuOpening;
            }
            return _folderMenu;
        }
    }

    private void OnFolderMenuOpening(object? sender, object e)
    {
        var menu = FolderMenu;
        menu.Items.Clear();
        if (menu.Target is not ListViewItem { Content: FolderViewModel folder }) return;

        var markRead = Item(Strings.Folder_MarkAllRead, "", async () => await ViewModel.MarkFolderReadAsync(folder));
        markRead.IsEnabled = folder.UnreadCount > 0;
        menu.Items.Add(markRead);

        if (MainViewModel.CanEmpty(folder))
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Item(Strings.Folder_Empty, "", async () =>
            {
                // Asked every time; Enter (the default button) keeps everything.
                if (await Dialogs.ConfirmAsync(XamlRoot, Loc.Format(Strings.Folder_EmptyTitle, folder.DisplayName),
                        Strings.Folder_EmptyQuestion, Strings.Folder_EmptyConfirm))
                    await ViewModel.EmptyFolderAsync(folder);
            }));
        }

        static MenuFlyoutItem Item(string text, string glyph, Action action)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => action();
            return item;
        }
    }

    private void OnToggleFolder(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FolderViewModel folder }) ViewModel.SetFolderExpanded(folder, !folder.IsExpanded);
    }

    /// <summary>→ opens the folder, ← closes it or goes to the folder that holds it, as in File Explorer.</summary>
    private void OnFolderListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Right or VirtualKey.Left)) return;
        if (e.OriginalSource is not ListViewItem { Content: FolderViewModel folder }) return;
        e.Handled = true;
        if (e.Key == VirtualKey.Right)
        {
            ViewModel.SetFolderExpanded(folder, true);
            return;
        }
        var target = folder.HasChildren && folder.IsExpanded ? folder : folder.Parent;
        if (target is null) return;
        if (target == folder) ViewModel.SetFolderExpanded(folder, false);
        else ViewModel.SelectedFolder = target;
        // The row that had the focus may be gone (closed away) or another is now chosen.
        DispatcherQueue.TryEnqueue(() => (FolderList.ContainerFromItem(target) as ListViewItem)?.Focus(FocusState.Keyboard));
    }
}
