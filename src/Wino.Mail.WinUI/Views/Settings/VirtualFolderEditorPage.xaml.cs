using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class VirtualFolderEditorPage : VirtualFolderEditorPageAbstract
{
    public VirtualFolderEditorPage()
    {
        InitializeComponent();
    }

    private void PresetClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is VirtualFolderPresetOption preset)
            ViewModel.ApplyPreset(preset);
    }

    private async void ChangeAppearanceClicked(object sender, RoutedEventArgs e)
        => await ViewModel.ChooseIconAndColorsAsync();

    private async void MatchingFoldersFlyoutOpening(object sender, object e)
        => await ViewModel.LoadMatchingFoldersAsync();

    private async void ChooseFoldersClicked(object sender, RoutedEventArgs e)
        => await ViewModel.PickFoldersAsync();

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RemovePickedFolderClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VirtualFolderPickedFolderItem item })
            ViewModel.RemovePickedFolder(item);
    }

    private void AddConditionClicked(object sender, RoutedEventArgs e)
        => ViewModel.AddCondition();

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RemoveConditionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MailFilterConditionEditorItem item })
            ViewModel.RemoveCondition(item);
    }

    private async void DeleteClicked(object sender, RoutedEventArgs e)
        => await ViewModel.DeleteAsync();

    private void CancelClicked(object sender, RoutedEventArgs e)
        => ViewModel.Cancel();

    private async void SaveClicked(object sender, RoutedEventArgs e)
        => await ViewModel.SaveAsync();
}
