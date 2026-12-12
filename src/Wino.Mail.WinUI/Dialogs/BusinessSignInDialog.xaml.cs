using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wino.Core.Domain;
using Wino.Mail.ViewModels;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class BusinessSignInDialog : ContentDialog
{
    private readonly bool _openAtJoinStep;

    public BusinessSignInDialog(BusinessSignInViewModel viewModel, bool openAtJoinStep)
    {
        ViewModel = viewModel;
        _openAtJoinStep = openAtJoinStep;
        InitializeComponent();

        ViewModel.Dispatcher = new WinUIDispatcher(DispatcherQueue);
        ViewModel.CloseRequested += ViewModelCloseRequested;
        AutomationProperties.SetName(this, Translator.BusinessSignIn_Title);
    }

    public BusinessSignInViewModel ViewModel { get; }

    private async void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        await ViewModel.StartAsync(_openAtJoinStep);
        if (ViewModel.IsEmailStep)
            EmailTextBox.Focus(FocusState.Programmatic);
    }

    private void DialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        ViewModel.CloseRequested -= ViewModelCloseRequested;
        ViewModel.Dispose();
    }

    private void ViewModelCloseRequested(object? sender, EventArgs e) => Hide();

    private void EmailTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;

        e.Handled = true;
        if (ViewModel.SendCodeCommand.CanExecute(null))
            ViewModel.SendCodeCommand.Execute(null);
    }

    private void CodeTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;

        e.Handled = true;
        if (ViewModel.VerifyCommand.CanExecute(null))
            ViewModel.VerifyCommand.Execute(null);
    }

    private void InviteJoinButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: BusinessInviteItem invite } && ViewModel.AcceptInviteCommand.CanExecute(invite))
            ViewModel.AcceptInviteCommand.Execute(invite);
    }
}
