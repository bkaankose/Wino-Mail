#nullable enable
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Mail.WinUI.Helpers;
using WinRT;

namespace Wino.Mail.WinUI.Views;

/// <summary>
/// The shell window's content while a Wino Business organization keeps Wino Mail closed until the app lock is set.
/// Setting the lock or signing out of the Wino Account only changes services; the window watches them and replaces
/// this page with the shell.
/// </summary>
public sealed partial class AppLockRequiredPage : Page
{
    private bool _isLoadedOnce;
    private bool _isBusy;

    public AppLockRequiredPage()
    {
        InitializeComponent();
    }

    /// <summary>Set by the shell window right after it navigates here.</summary>
    public IAppLockService? AppLockService { get; set; }

    /// <summary>Set by the shell window once the requirement is met, so navigation may replace this page.</summary>
    public bool IsReleased { get; set; }

    public string OrganizationName { get; set; } = string.Empty;

    public string SupportContact { get; set; } = string.Empty;

    /// <summary>Signs out of the Wino Account; the organization's policies lift with it.</summary>
    public Func<Task>? SignOutAsync { get; set; }

    private async void PageLoaded(object sender, RoutedEventArgs e)
    {
        if (_isLoadedOnce)
            return;

        _isLoadedOnce = true;
        DescriptionTextBlock.Text = string.Format(Translator.Business_AppLockSetup_Message, OrganizationName);
        SignOutHintTextBlock.Text = string.Format(Translator.Business_AppLockSetup_SignOutHint, OrganizationName);

        if (!string.IsNullOrWhiteSpace(SupportContact))
        {
            SupportTextBlock.Text = string.Format(Translator.Business_AppLockSetup_Support, SupportContact);
            SupportTextBlock.Visibility = Visibility.Visible;
        }

        PinBox.Focus(FocusState.Programmatic);

        if (AppLockService is { } appLockService && await appLockService.IsBiometricAvailableAsync())
            HelloButton.Visibility = Visibility.Visible;
    }

    [DynamicWindowsRuntimeCast(typeof(PasswordBox))]
    private void PinChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox box && AppLockPinInput.KeepDigitsOnly(box))
            return;

        ErrorTextBlock.Visibility = Visibility.Collapsed;
        TurnOnButton.IsEnabled = !_isBusy && AppLockPinRules.IsValid(PinBox.Password) && ConfirmPinBox.Password.Length > 0;
    }

    private void PinBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !TurnOnButton.IsEnabled)
            return;

        e.Handled = true;
        TurnOnWithPin();
    }

    private void TurnOnClicked(object sender, RoutedEventArgs e) => TurnOnWithPin();

    private void TurnOnWithPin()
    {
        if (_isBusy || AppLockService is not { } appLockService)
            return;

        if (!AppLockPinRules.IsValid(PinBox.Password))
        {
            ShowError(Translator.AppLock_PinInvalid);
            return;
        }

        if (PinBox.Password != ConfirmPinBox.Password)
        {
            ShowError(Translator.AppLock_PinMismatch);
            return;
        }

        if (!appLockService.EnableWithPin(PinBox.Password))
            ShowError(Translator.AppLock_StorageFailed);

        PinBox.Password = string.Empty;
        ConfirmPinBox.Password = string.Empty;
    }

    private async void HelloClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy || AppLockService is not { } appLockService)
            return;

        _isBusy = true;
        HelloButton.IsEnabled = false;
        try
        {
            // Proves the prompt works for this user before it becomes the only way in.
            if (!await appLockService.VerifyBiometricAsync())
            {
                ShowError(Translator.AppLock_HelloFailed);
                return;
            }

            if (!appLockService.EnableWithBiometric())
                ShowError(Translator.AppLock_StorageFailed);
        }
        finally
        {
            _isBusy = false;
            HelloButton.IsEnabled = true;
        }
    }

    private async void SignOutClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy || SignOutAsync is null)
            return;

        _isBusy = true;
        SignOutButton.IsEnabled = false;
        try
        {
            await SignOutAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _isBusy = false;
            SignOutButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorTextBlock.Text = message;
        ErrorTextBlock.Visibility = Visibility.Visible;
    }
}
