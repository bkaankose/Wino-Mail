using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class MailingListsPage : MailingListsPageAbstract
{
    public MailingListsPage()
    {
        InitializeComponent();
    }

    private void TabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
        => ViewModel.IsUnsubscribedTab = ReferenceEquals(sender.SelectedItem, UnsubscribedTab);

    private void SelectAllClicked(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleSelectAll();

        // The click already changed the box; the binding only pushes when the ViewModel's value differs.
        SelectAllCheckBox.IsChecked = ViewModel.AllSelected;
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void PrimaryClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MailingListRowViewModel row })
            await ViewModel.ExecuteAsync(row, row.PrimaryAction);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void SecondaryClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MailingListRowViewModel row })
            await ViewModel.ExecuteAsync(row, row.SecondaryAction);
    }
}
