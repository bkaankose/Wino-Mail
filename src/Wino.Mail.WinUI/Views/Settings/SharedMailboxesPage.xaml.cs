using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class SharedMailboxesPage : SharedMailboxesPageAbstract
{
    public SharedMailboxesPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        ViewModel.AddressFocusRequested -= AddressFocusRequested;
        ViewModel.AddressFocusRequested += AddressFocusRequested;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.AddressFocusRequested -= AddressFocusRequested;

        base.OnNavigatedFrom(e);
    }

    // The form is disabled while the server is asked, which drops keyboard focus; it returns to the address field.
    private void AddressFocusRequested(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(() => AddressTextBox.Focus(FocusState.Programmatic));

    private void FormTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !ViewModel.AddCommand.CanExecute(null))
            return;

        e.Handled = true;
        ViewModel.AddCommand.Execute(null);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RenameMailbox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SharedMailboxItem item } && ViewModel.RenameCommand.CanExecute(item))
            ViewModel.RenameCommand.Execute(item);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RemoveMailbox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SharedMailboxItem item } && ViewModel.RemoveCommand.CanExecute(item))
            ViewModel.RemoveCommand.Execute(item);
    }
}
