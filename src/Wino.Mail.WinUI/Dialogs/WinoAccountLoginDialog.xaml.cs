using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Api.Contracts.Auth;
using Wino.Mail.WinUI.Services;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class WinoAccountLoginDialog : ContentDialog
{
    private readonly IWinoAccountProfileService _profileService;
    private readonly IWinoAccountExternalSignInService? _externalSignIn;
    private CancellationTokenSource? _externalSignInCancellation;
    private bool _isForgotPasswordMode;

    public WinoAccountLoginDialog(IWinoAccountProfileService profileService, IWinoAccountExternalSignInService? externalSignIn = null)
    {
        _profileService = profileService;
        _externalSignIn = externalSignIn;
        InitializeComponent();

        AppleSignInButton.Visibility = externalSignIn is { IsAppleAvailable: true } ? Visibility.Visible : Visibility.Collapsed;
        GoogleSignInButton.Visibility = externalSignIn is { IsGoogleAvailable: true } ? Visibility.Visible : Visibility.Collapsed;
        MicrosoftSignInButton.Visibility = externalSignIn is { IsMicrosoftAvailable: true } ? Visibility.Visible : Visibility.Collapsed;
        UpdateMode();
    }

    public WinoAccount? Result { get; private set; }
    public string? PendingConfirmationEmailAddress { get; private set; }
    public EmailConfirmationRequiredDetailsDto? EmailConfirmationRequiredDetails { get; private set; }
    public string? PasswordResetEmailAddress { get; private set; }

    /// <summary>The user chose "Sign in with a work email"; the dialog service opens that dialog after this one closes.</summary>
    public bool IsBusinessSignInRequested { get; private set; }

    private void WorkEmailSignInButton_Click(object sender, RoutedEventArgs e)
    {
        if (_externalSignInCancellation is not null)
            return;

        IsBusinessSignInRequested = true;
        Hide();
    }

    private async void LoginClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;

        var validationError = ValidateInput();
        if (!string.IsNullOrWhiteSpace(validationError))
        {
            ShowError(validationError);
            return;
        }

        var deferral = args.GetDeferral();

        try
        {
            await PerformPrimaryActionAsync();
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void AppleSignInButton_Click(object sender, RoutedEventArgs e)
        => await SignInExternallyAsync(token => _externalSignIn!.SignInWithAppleAsync(token));

    private async void GoogleSignInButton_Click(object sender, RoutedEventArgs e)
        => await SignInExternallyAsync(token => _externalSignIn!.SignInWithGoogleAsync(token));

    private async void MicrosoftSignInButton_Click(object sender, RoutedEventArgs e)
        => await SignInExternallyAsync(token => _externalSignIn!.SignInWithMicrosoftAsync(token));

    /// <summary>
    /// The API browser flow: the default browser opens the provider's page and the wino://auth-complete redirect
    /// comes back through protocol activation. Cancel stays enabled so the user can abandon the wait; a dismissed or
    /// cancelled flow shows nothing.
    /// </summary>
    private async Task SignInExternallyAsync(Func<CancellationToken, Task<WinoAccountOperationResult>> signIn)
    {
        if (_externalSignIn is null || _externalSignInCancellation is not null) return;

        var cancellation = new CancellationTokenSource();
        _externalSignInCancellation = cancellation;

        try
        {
            SetExternalSignInBusyState(true);
            HideError();

            var result = await signIn(cancellation.Token);

            if (result.IsSuccess && result.Account is not null)
            {
                Result = result.Account;
                Hide();
                return;
            }

            if (!cancellation.IsCancellationRequested && !WinoAccountClientErrorCodes.IsCancelled(result.ErrorCode))
            {
                ShowError(WinoAccountAuthErrorTranslator.Format(result.ErrorCode, result.ErrorMessage));
            }
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed while the browser flow was waiting.
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _externalSignInCancellation = null;
            cancellation.Dispose();
            SetExternalSignInBusyState(false);
        }
    }

    private void DialogClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
        => _externalSignInCancellation?.Cancel();

    private async Task PerformPrimaryActionAsync()
    {
        var validationError = ValidateInput();
        if (!string.IsNullOrWhiteSpace(validationError))
        {
            ShowError(validationError);
            return;
        }

        try
        {
            SetBusyState(true);
            HideError();

            if (_isForgotPasswordMode)
            {
                var forgotPasswordResponse = await _profileService.ForgotPasswordAsync(EmailTextBox.Text.Trim());
                if (!forgotPasswordResponse.IsSuccess)
                {
                    ShowError(WinoAccountAuthErrorTranslator.Translate(forgotPasswordResponse.ErrorCode));
                    return;
                }

                PasswordResetEmailAddress = EmailTextBox.Text.Trim();
                Hide();
                return;
            }

            var result = await _profileService.LoginAsync(EmailTextBox.Text.Trim(), PasswordBox.Password);

            if (!result.IsSuccess || result.Account == null)
            {
                var confirmationDetails = WinoAccountEmailConfirmationHelper.Parse(result.ErrorDetails);
                if (WinoAccountEmailConfirmationHelper.IsEmailConfirmationRequiredError(result.ErrorCode) && confirmationDetails != null)
                {
                    PendingConfirmationEmailAddress = EmailTextBox.Text.Trim();
                    EmailConfirmationRequiredDetails = confirmationDetails;
                    Hide();
                    return;
                }

                ShowError(WinoAccountAuthErrorTranslator.Format(result.ErrorCode, result.ErrorMessage));
                return;
            }

            Result = result.Account;
            Hide();
        }
        finally
        {
            SetBusyState(false);
        }
    }

    private string ValidateInput()
    {
        if (string.IsNullOrWhiteSpace(EmailTextBox.Text))
        {
            return Translator.WinoAccount_Validation_EmailRequired;
        }

        if (_isForgotPasswordMode)
        {
            return string.Empty;
        }

        if (string.IsNullOrWhiteSpace(PasswordBox.Password))
        {
            return Translator.WinoAccount_Validation_PasswordRequired;
        }

        return string.Empty;
    }

    private async void EmailTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            if (_isForgotPasswordMode)
            {
                e.Handled = true;
                await PerformPrimaryActionAsync();
                return;
            }

            PasswordBox.Focus(FocusState.Programmatic);
            e.Handled = true;
        }
    }

    private async void PasswordBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await PerformPrimaryActionAsync();
        }
    }

    private void ModeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isForgotPasswordMode = !_isForgotPasswordMode;
        PasswordBox.Password = string.Empty;
        HideError();
        UpdateMode();
    }

    private void InputChanged(TextBox sender, TextBoxTextChangingEventArgs args) => HideError();

    private void InputChanged(object sender, RoutedEventArgs e) => HideError();

    private void SetBusyState(bool isBusy)
    {
        IsPrimaryButtonEnabled = !isBusy;
        IsSecondaryButtonEnabled = !isBusy;
        AppleSignInButton.IsEnabled = !isBusy;
        GoogleSignInButton.IsEnabled = !isBusy;
        MicrosoftSignInButton.IsEnabled = !isBusy;
        WorkEmailSignInButton.IsEnabled = !isBusy;
        BusyRing.IsActive = isBusy;
        BusyRing.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetExternalSignInBusyState(bool isBusy)
    {
        IsPrimaryButtonEnabled = !isBusy;
        AppleSignInButton.IsEnabled = !isBusy;
        GoogleSignInButton.IsEnabled = !isBusy;
        MicrosoftSignInButton.IsEnabled = !isBusy;
        WorkEmailSignInButton.IsEnabled = !isBusy;
        ModeToggleButton.IsEnabled = !isBusy;
        BusyRing.IsActive = isBusy;
        BusyRing.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowError(string message)
    {
        ErrorTextBlock.Text = message;
        ErrorTextBlock.Visibility = Visibility.Visible;
        FrameworkElementAutomationPeer.FromElement(ErrorTextBlock)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void HideError()
    {
        ErrorTextBlock.Text = string.Empty;
        ErrorTextBlock.Visibility = Visibility.Collapsed;
    }

    private void UpdateMode()
    {
        // The title lives in the content header under the logo, so the dialog keeps its accessible name in sync by hand.
        var title = _isForgotPasswordMode
            ? Translator.WinoAccount_ForgotPasswordDialog_Title
            : Translator.WinoAccount_LoginDialog_Title;

        HeaderTitleTextBlock.Text = title;
        AutomationProperties.SetName(this, title);

        PrimaryButtonText = _isForgotPasswordMode
            ? Translator.WinoAccount_ForgotPasswordDialog_PrimaryButton
            : Translator.Buttons_SignIn;

        SignInDescriptionTextBlock.Visibility = _isForgotPasswordMode ? Visibility.Collapsed : Visibility.Visible;
        PasswordPanel.Visibility = _isForgotPasswordMode ? Visibility.Collapsed : Visibility.Visible;
        ForgotPasswordInfoPanel.Visibility = _isForgotPasswordMode ? Visibility.Visible : Visibility.Collapsed;
        ExternalSignInPanel.Visibility = _isForgotPasswordMode ? Visibility.Collapsed : Visibility.Visible;
        ModeToggleButton.Content = _isForgotPasswordMode
            ? Translator.WinoAccount_ForgotPasswordDialog_BackToSignIn
            : Translator.WinoAccount_LoginDialog_ForgotPasswordLink;
    }
}
