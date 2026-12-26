using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class CustomNotificationSoundsPage : CustomNotificationSoundsPageAbstract
{
    public CustomNotificationSoundsPage()
    {
        InitializeComponent();
    }

    private async void RulesDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
        => await ViewModel.SaveOrderAsync();

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void EditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CustomNotificationSoundRuleViewModel item })
            await ViewModel.EditRuleAsync(item);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void DeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: CustomNotificationSoundRuleViewModel item })
            await ViewModel.DeleteRuleAsync(item);
    }

    private async void RulesPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var offset = ListReorderKeyboard.GetMoveOffset(e);

        if (offset == 0 || ListReorderKeyboard.GetFocusedItem(RulesList) is not CustomNotificationSoundRuleViewModel item)
            return;

        e.Handled = true;

        var target = ViewModel.Rules.IndexOf(item) + offset;

        if (target < 0 || target >= ViewModel.Rules.Count)
            return;

        await ViewModel.MoveRuleAsync(item, offset);

        ListReorderKeyboard.FocusItem(RulesList, item);
        ListReorderKeyboard.Announce(RulesList, string.Format(Translator.FolderCustomization_MovedAnnouncement, item.ConditionText, target + 1, ViewModel.Rules.Count));
    }
}
