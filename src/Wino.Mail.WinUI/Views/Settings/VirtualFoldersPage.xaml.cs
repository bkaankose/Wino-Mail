using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class VirtualFoldersPage : VirtualFoldersPageAbstract
{
    public VirtualFoldersPage()
    {
        InitializeComponent();
    }

    private void NewClicked(object sender, RoutedEventArgs e)
        => ViewModel.Create();

    private async void FoldersDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
        => await ViewModel.PersistOrderAsync();

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void EditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VirtualFolderListItemViewModel item })
            ViewModel.Edit(item);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void DeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VirtualFolderListItemViewModel item })
            await ViewModel.DeleteAsync(item);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void MoveUpClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VirtualFolderListItemViewModel item })
            await MoveAsync(item, -1, restoreFocus: false);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void MoveDownClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VirtualFolderListItemViewModel item })
            await MoveAsync(item, 1, restoreFocus: false);
    }

    private async void FoldersPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var offset = ListReorderKeyboard.GetMoveOffset(e);

        if (offset == 0 || ListReorderKeyboard.GetFocusedItem(FoldersList) is not VirtualFolderListItemViewModel item)
            return;

        e.Handled = true;
        await MoveAsync(item, offset, restoreFocus: true);
    }

    private async System.Threading.Tasks.Task MoveAsync(VirtualFolderListItemViewModel item, int offset, bool restoreFocus)
    {
        var index = ViewModel.Folders.IndexOf(item);
        var target = index + offset;

        if (index < 0 || target < 0 || target >= ViewModel.Folders.Count)
            return;

        await ViewModel.MoveAsync(item, offset);

        if (restoreFocus)
            ListReorderKeyboard.FocusItem(FoldersList, item);

        ListReorderKeyboard.Announce(FoldersList, string.Format(Translator.FolderCustomization_MovedAnnouncement, item.Name, target + 1, ViewModel.Folders.Count));
    }
}
