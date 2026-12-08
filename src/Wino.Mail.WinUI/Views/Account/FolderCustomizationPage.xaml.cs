using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Account;

public sealed partial class FolderCustomizationPage : FolderCustomizationPageAbstract
{
    public FolderCustomizationPage()
    {
        InitializeComponent();
    }

    private async void ListView_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        await ViewModel.PersistLayoutAsync();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void PinToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is FolderCustomizationItemViewModel item)
        {
            await ViewModel.TogglePinAsync(item);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is FolderCustomizationItemViewModel item)
        {
            await ViewModel.RenameFolderAsync(item);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderCustomizationItemViewModel item })
        {
            await ViewModel.ChooseFolderColorAsync(item);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void HideToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is FolderCustomizationItemViewModel item)
        {
            await ViewModel.ToggleHiddenAsync(item);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderCustomizationItemViewModel item })
            await MoveAsync(item, -1, null);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderCustomizationItemViewModel item })
            await MoveAsync(item, 1, null);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void EditVirtual_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderCustomizationItemViewModel item })
            ViewModel.EditVirtualFolder(item);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void ShowInAccountList_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderCustomizationItemViewModel item })
            await ViewModel.ShowInAccountListAsync(item);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void MoveBack_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderCustomizationItemViewModel item })
            await ViewModel.MoveBackAsync(item);
    }

    private void NewVirtualFolder_Click(object sender, RoutedEventArgs e)
        => ViewModel.NewVirtualFolder();

    [DynamicWindowsRuntimeCast(typeof(ListViewBase))]
    private async void List_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var offset = ListReorderKeyboard.GetMoveOffset(e);

        if (offset == 0 || sender is not ListViewBase list || ListReorderKeyboard.GetFocusedItem(list) is not FolderCustomizationItemViewModel item)
            return;

        e.Handled = true;
        await MoveAsync(item, offset, list);
    }

    /// <summary>Moves a row; a keyboard move puts focus back on the row, whose container the move recreated.</summary>
    private async Task MoveAsync(FolderCustomizationItemViewModel item, int offset, ListViewBase? focusList)
    {
        var announcement = await ViewModel.MoveItemAsync(item, offset);

        if (announcement == null)
            return;

        if (focusList != null)
            ListReorderKeyboard.FocusItem(focusList, item);

        ListReorderKeyboard.Announce(focusList ?? (UIElement)this, announcement);
    }
}
