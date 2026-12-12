#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Mail;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.ViewModels;

public enum BusinessSignInStep
{
    Email,
    ConfirmReplace,
    Code,
    Loading,
    Join,
}

/// <summary>
/// "Sign in with a work email": the address, the emailed code, then what the organization state offers (contract §3.2):
/// the dashboard when already a member, a disabled notice, the domain's organization to join or ask to join, the pending
/// invitations, or the B16 text. Every action waits for the server; a failure shows the API's message and nothing is
/// queued or retried. The app holds one Wino Account, so another one signed in is replaced only after the user agrees.
/// </summary>
public partial class BusinessSignInViewModel : CoreBaseViewModel, IDisposable
{
    private readonly IWinoAccountProfileService _profileService;
    private readonly IWinoAccountApiClient _apiClient;
    private readonly IWinoOrganizationService _organizationService;
    private readonly IExternalLauncher _externalLauncher;
    private readonly IMailDialogService _dialogService;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _countdown;
    private DateTimeOffset _resendAvailableUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _blockedUntilUtc = DateTimeOffset.MinValue;
    private string _codeEmail = string.Empty;
    private bool _isReplaceConfirmed;
    private bool _isDisposed;

    public BusinessSignInViewModel(IMessenger messenger,
                                   IWinoAccountProfileService profileService,
                                   IWinoAccountApiClient apiClient,
                                   IWinoOrganizationService organizationService,
                                   IExternalLauncher externalLauncher,
                                   IMailDialogService dialogService,
                                   IPlatformCapabilities? capabilities = null) : base(messenger)
    {
        ShowsWebPurchaseLinks = capabilities?.AppleAppStore != true;
        _profileService = profileService;
        _apiClient = apiClient;
        _organizationService = organizationService;
        _externalLauncher = externalLauncher;
        _dialogService = dialogService;
    }

    /// <summary>"Start a team" opens the website's checkout; App Store builds hide it.</summary>
    public bool ShowsWebPurchaseLinks { get; }

    /// <summary>Raised when the dialog should close: the user is a member now, or the work is done.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The Wino Account this dialog signed in; null when it signed nobody in.</summary>
    public WinoAccount? SignedInAccount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmailStep), nameof(IsReplaceStep), nameof(IsCodeStep), nameof(IsLoadingStep), nameof(IsJoinStep), nameof(CloseButtonText))]
    public partial BusinessSignInStep Step { get; set; } = BusinessSignInStep.Email;

    /// <summary>Cancel until the code is accepted; afterwards the user is signed in, so the dialog only closes.</summary>
    public string CloseButtonText => IsJoinStep || IsLoadingStep ? Translator.Buttons_Close : Translator.Buttons_Cancel;

    public bool IsEmailStep => Step == BusinessSignInStep.Email;

    public bool IsReplaceStep => Step == BusinessSignInStep.ConfirmReplace;

    public bool IsCodeStep => Step == BusinessSignInStep.Code;

    public bool IsLoadingStep => Step == BusinessSignInStep.Loading;

    public bool IsJoinStep => Step == BusinessSignInStep.Join;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCodeCommand), nameof(ConfirmReplaceCommand), nameof(VerifyCommand), nameof(ResendCommand),
        nameof(JoinCommand), nameof(CancelRequestCommand), nameof(AcceptInviteCommand), nameof(RetryLoadCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; } = string.Empty;

    public bool HasError => ErrorText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInfo))]
    public partial string InfoText { get; set; } = string.Empty;

    public bool HasInfo => InfoText.Length > 0;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    partial void OnEmailChanged(string value)
    {
        _isReplaceConfirmed = false;
        ErrorText = string.Empty;
    }

    [ObservableProperty]
    public partial string Code { get; set; } = string.Empty;

    partial void OnCodeChanged(string value) => ErrorText = string.Empty;

    [ObservableProperty]
    public partial string ReplaceMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CodeDescription { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ResendText { get; set; } = Translator.BusinessSignIn_Resend;

    // Join step

    [ObservableProperty]
    public partial string SignedInText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLoadFailed { get; set; }

    [ObservableProperty]
    public partial bool HasDisabledNotice { get; set; }

    [ObservableProperty]
    public partial string DisabledText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasJoinOffer { get; set; }

    [ObservableProperty]
    public partial string JoinTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string JoinDescription { get; set; } = string.Empty;

    /// <summary>The anonymous banner address; empty without a banner.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner))]
    public partial string BannerUrl { get; set; } = string.Empty;

    public bool HasBanner => BannerUrl.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogo))]
    public partial string LogoUrl { get; set; } = string.Empty;

    public bool HasLogo => LogoUrl.Length > 0;

    [ObservableProperty]
    public partial string LogoName { get; set; } = string.Empty;

    /// <summary>The domain's organization is full: the B13 text shows and there is no button.</summary>
    [ObservableProperty]
    public partial bool IsJoinFull { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(JoinCommand))]
    public partial bool CanJoin { get; set; }

    [ObservableProperty]
    public partial string JoinButtonText { get; set; } = Translator.BusinessSignIn_Join;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelRequestCommand))]
    public partial bool IsJoinPending { get; set; }

    [ObservableProperty]
    public partial string PendingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasInvites { get; set; }

    [ObservableProperty]
    public partial List<BusinessInviteItem> Invites { get; set; } = [];

    /// <summary>Nothing to join and no invitation: the B16 text and "Start a team".</summary>
    [ObservableProperty]
    public partial bool HasNothingToJoin { get; set; }

    public string FullText => Translator.BusinessSignIn_Full;

    public string NothingToJoinText => Translator.BusinessSignIn_None;

    /// <summary>Opens the dialog on its first step, or straight on the join step for the signed-in Wino Account.</summary>
    public async Task StartAsync(bool openAtJoinStep)
    {
        if (!openAtJoinStep)
        {
            Step = BusinessSignInStep.Email;
            return;
        }

        var account = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);
        await ExecuteUIThread(() =>
        {
            if (account is null)
            {
                Step = BusinessSignInStep.Email;
                return;
            }

            SignedInText = string.Format(Translator.BusinessSignIn_SignedInAs, account.Email);
            ShowState(_organizationService.Current, joinedHere: false);
        });
    }

    private bool CanSendCode() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSendCode))]
    private async Task SendCodeAsync()
    {
        var email = Email.Trim();
        if (!IsValidEmail(email))
        {
            ErrorText = Translator.BusinessSignIn_InvalidEmail;
            return;
        }

        if (!_isReplaceConfirmed)
        {
            var replaced = await GetReplacedAccountAsync(email).ConfigureAwait(false);
            if (replaced is not null)
            {
                await ExecuteUIThread(() =>
                {
                    ReplaceMessage = string.Format(Translator.BusinessSignIn_ReplaceMessage, replaced.Email, email);
                    ErrorText = string.Empty;
                    Step = BusinessSignInStep.ConfirmReplace;
                });
                return;
            }
        }

        await RequestCodeAsync(email, isResend: false).ConfigureAwait(false);
    }

    [RelayCommand(CanExecute = nameof(CanSendCode))]
    private Task ConfirmReplaceAsync()
    {
        _isReplaceConfirmed = true;
        return RequestCodeAsync(Email.Trim(), isResend: false);
    }

    [RelayCommand]
    private void BackToEmail()
    {
        StopCountdown();
        _isReplaceConfirmed = false;
        Code = string.Empty;
        ErrorText = InfoText = string.Empty;
        Step = BusinessSignInStep.Email;
    }

    private bool CanResend() => !IsBusy && DateTimeOffset.UtcNow >= _resendAvailableUtc && DateTimeOffset.UtcNow >= _blockedUntilUtc;

    [RelayCommand(CanExecute = nameof(CanResend))]
    private Task ResendAsync() => RequestCodeAsync(_codeEmail, isResend: true);

    private async Task RequestCodeAsync(string email, bool isResend)
    {
        await ExecuteUIThread(() =>
        {
            IsBusy = true;
            ErrorText = InfoText = string.Empty;
        });

        try
        {
            var result = await _apiClient.RequestBusinessSignInCodeAsync(email, _lifetime.Token).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                if (result.IsSuccess)
                {
                    _codeEmail = email;
                    var minutes = Math.Max(1, (int)Math.Ceiling(result.ExpiresInSeconds / 60d));
                    CodeDescription = string.Format(Translator.BusinessSignIn_CodeDescription, email, result.ExpiresInSeconds > 0 ? minutes : 10);
                    InfoText = isResend ? string.Format(Translator.BusinessSignIn_ResendSent, email) : string.Empty;
                    Code = string.Empty;
                    Step = BusinessSignInStep.Code;
                    StartCountdown(TimeSpan.FromSeconds(Math.Max(result.ResendAfterSeconds, 0)));
                    return;
                }

                switch (result.ErrorCode)
                {
                    case BusinessApiErrorCodes.SignInBlocked:
                        ShowBlocked(result.BlockedUntilUtc ?? (result.RetryAfter is { } wait ? DateTimeOffset.UtcNow + wait : null));
                        break;
                    case BusinessApiErrorCodes.RateLimited:
                        // A code sent a moment ago is still good: the user can type it while the resend waits.
                        _codeEmail = email;
                        if (string.IsNullOrEmpty(CodeDescription) || !isResend)
                            CodeDescription = string.Format(Translator.BusinessSignIn_CodeDescription, email, 10);
                        Step = BusinessSignInStep.Code;
                        StartCountdown(result.RetryAfter ?? TimeSpan.FromSeconds(60));
                        ErrorText = ErrorFor(result.ErrorCode, result.ErrorMessage);
                        break;
                    default:
                        ErrorText = ErrorFor(result.ErrorCode, result.ErrorMessage);
                        break;
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    private bool CanVerify() => !IsBusy && DateTimeOffset.UtcNow >= _blockedUntilUtc;

    [RelayCommand(CanExecute = nameof(CanVerify))]
    private async Task VerifyAsync()
    {
        var code = new string(Code.Where(character => !char.IsWhiteSpace(character)).ToArray());
        if (code.Length == 0)
        {
            ErrorText = Translator.BusinessSignIn_CodeRequired;
            return;
        }

        IsBusy = true;
        ErrorText = InfoText = string.Empty;
        try
        {
            var result = await _profileService.SignInWithBusinessCodeAsync(_codeEmail, code, _lifetime.Token).ConfigureAwait(false);
            if (!result.IsSuccess || result.Account is null)
            {
                await ExecuteUIThread(() => ShowVerifyFailure(result.ErrorCode, result.ErrorMessage, result.ErrorDetails));
                return;
            }

            SignedInAccount = result.Account;
            var account = result.Account;
            await ExecuteUIThread(() =>
            {
                StopCountdown();
                SignedInText = string.Format(Translator.BusinessSignIn_SignedInAs, account.Email);
                Step = BusinessSignInStep.Loading;
            });

            await LoadStateAsync(account.Id).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    private bool CanRetryLoad() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRetryLoad))]
    private async Task RetryLoadAsync()
    {
        var account = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);
        if (account is null)
        {
            await ExecuteUIThread(BackToEmail);
            return;
        }

        await ExecuteUIThread(() =>
        {
            IsBusy = true;
            Step = BusinessSignInStep.Loading;
        });

        try
        {
            await LoadStateAsync(account.Id).ConfigureAwait(false);
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    /// <summary>Reads the state of the account just signed in; a failed read offers Try again instead of guessing.</summary>
    private async Task LoadStateAsync(Guid accountId)
    {
        var state = await _organizationService.RefreshAsync(force: true, _lifetime.Token).ConfigureAwait(false);
        var failed = _organizationService.LastRefreshFailed || state.WinoAccountId != accountId;
        await ExecuteUIThread(() =>
        {
            if (failed)
            {
                ClearJoinStep();
                IsLoadFailed = true;
                Step = BusinessSignInStep.Join;
                return;
            }

            ShowState(state, joinedHere: false);
        });
    }

    private bool CanJoinOrganization() => CanJoin && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanJoinOrganization))]
    private Task JoinAsync() => RunJoinActionAsync(token => _organizationService.JoinAsync(token));

    private bool CanCancelRequest() => IsJoinPending && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCancelRequest))]
    private Task CancelRequestAsync() => RunJoinActionAsync(token => _organizationService.CancelJoinRequestAsync(token));

    private bool CanAcceptInvite(BusinessInviteItem? invite) => invite is { CanJoin: true } && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanAcceptInvite))]
    private Task AcceptInviteAsync(BusinessInviteItem? invite)
        => invite is null ? Task.CompletedTask : RunJoinActionAsync(token => _organizationService.AcceptInviteAsync(invite.Id, token));

    private async Task RunJoinActionAsync(Func<CancellationToken, Task<OrganizationJoinResult>> action)
    {
        IsBusy = true;
        ErrorText = string.Empty;
        try
        {
            var result = await action(_lifetime.Token).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                if (!result.IsSuccess)
                {
                    ErrorText = ErrorFor(result.ErrorCode, result.ErrorMessage);
                    return;
                }

                ShowState(result.State, joinedHere: true);
            });
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    [RelayCommand]
    private Task StartTeamAsync() => _externalLauncher.LaunchUriAsync(_organizationService.TeamStartUri);

    /// <summary>Contract §3.2, from the state the server last confirmed.</summary>
    private void ShowState(OrganizationState state, bool joinedHere)
    {
        ClearJoinStep();

        if (state.IsAccessDisabled)
        {
            HasDisabledNotice = true;
            DisabledText = string.Format(Translator.Business_AccessDisabled, state.OrganizationName);
            Step = BusinessSignInStep.Join;
            return;
        }

        if (state.IsMember)
        {
            if (joinedHere)
            {
                _dialogService.InfoBarMessage(string.Format(Translator.BusinessSignIn_JoinedTitle, state.OrganizationName),
                    Translator.BusinessSignIn_JoinedMessage, InfoBarMessageType.Success);
            }

            Messenger.Send(new SettingsRootNavigationRequested(WinoPage.BusinessPage));
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var apiBase = _apiClient.ApiBaseUri;
        if (state.Joinable is { } joinable && !string.IsNullOrWhiteSpace(joinable.OrganizationName))
        {
            var name = joinable.OrganizationName.Trim();
            HasJoinOffer = true;
            JoinTitle = string.Format(Translator.BusinessSignIn_JoinTitle, name);
            BannerUrl = OrganizationState.BrandingImageUri(apiBase, joinable.OrganizationId, OrganizationBrandingKinds.Banner, joinable.BannerRevision)?.AbsoluteUri ?? string.Empty;
            LogoUrl = OrganizationState.BrandingImageUri(apiBase, joinable.OrganizationId, OrganizationBrandingKinds.Logo, joinable.LogoRevision)?.AbsoluteUri ?? string.Empty;
            LogoName = string.Format(Translator.BusinessSignIn_LogoName, name);
            IsJoinPending = joinable.RequestStatus == OrganizationJoinRequestStatuses.Pending;
            IsJoinFull = !IsJoinPending && joinable.IsFull;
            CanJoin = !IsJoinPending && !joinable.IsFull;
            PendingText = IsJoinPending ? string.Format(Translator.BusinessSignIn_Pending, name) : string.Empty;
            JoinDescription = IsJoinPending ? string.Empty
                : joinable.Mode == OrganizationJoinModes.Auto ? string.Format(Translator.BusinessSignIn_JoinAutoDescription, joinable.Domain)
                : string.Format(Translator.BusinessSignIn_JoinRequestDescription, joinable.Domain);
            JoinButtonText = joinable.Mode == OrganizationJoinModes.Auto ? Translator.BusinessSignIn_Join : Translator.BusinessSignIn_AskToJoin;
        }

        Invites = state.PendingInvites
            .Select(invite => invite is { OrganizationName: { } name } && invite.Id != Guid.Empty && !string.IsNullOrWhiteSpace(name)
                ? new BusinessInviteItem(
                    invite.Id,
                    name.Trim(),
                    invite.InvitedByEmail,
                    OrganizationState.BrandingImageUri(apiBase, invite.OrganizationId, OrganizationBrandingKinds.Logo, invite.LogoRevision),
                    invite.IsFull)
                : null)
            .OfType<BusinessInviteItem>()
            .ToList();
        HasInvites = Invites.Count > 0;
        HasNothingToJoin = !HasJoinOffer && !HasInvites;
        Step = BusinessSignInStep.Join;
    }

    private void ClearJoinStep()
    {
        IsLoadFailed = HasDisabledNotice = HasJoinOffer = IsJoinFull = CanJoin = IsJoinPending = HasInvites = HasNothingToJoin = false;
        DisabledText = JoinTitle = JoinDescription = BannerUrl = LogoUrl = LogoName = PendingText = string.Empty;
        Invites = [];
    }

    private void ShowVerifyFailure(string? errorCode, string? errorMessage, JsonElement? details)
    {
        switch (errorCode)
        {
            case BusinessApiErrorCodes.SignInCodeInvalid:
                ErrorText = ReadIntDetail(details, "attemptsLeft") switch
                {
                    1 => Translator.BusinessSignIn_AttemptsLeftOne,
                    > 1 and var left => string.Format(Translator.BusinessSignIn_AttemptsLeft, left),
                    _ => Translator.BusinessSignIn_CodeInvalid,
                };
                break;
            case BusinessApiErrorCodes.SignInBlocked:
                ShowBlocked(ReadDateDetail(details, "blockedUntilUtc"));
                break;
            default:
                ErrorText = ErrorFor(errorCode, errorMessage);
                break;
        }
    }

    private void ShowBlocked(DateTimeOffset? blockedUntilUtc)
    {
        _blockedUntilUtc = blockedUntilUtc ?? DateTimeOffset.UtcNow.AddMinutes(15);
        ErrorText = blockedUntilUtc is { } until
            ? string.Format(Translator.BusinessSignIn_Blocked, until.ToLocalTime().ToString("t", CultureInfo.CurrentCulture))
            : Translator.BusinessSignIn_BlockedNoTime;
        StartCountdown(TimeSpan.Zero);
    }

    /// <summary>The API's own message; a translated text only when it sent none.</summary>
    private static string ErrorFor(string? errorCode, string? errorMessage)
    {
        if (!string.IsNullOrWhiteSpace(errorMessage))
            return errorMessage.Trim();

        return errorCode == BusinessApiErrorCodes.OrganizationFull
            ? Translator.BusinessSignIn_Full
            : WinoAccountAuthErrorTranslator.Translate(errorCode);
    }

    /// <summary>
    /// The Wino Account this sign-in would replace: any account stored on this PC, except the same work email identity
    /// signing in again.
    /// </summary>
    private async Task<WinoAccount?> GetReplacedAccountAsync(string email)
    {
        var account = await _profileService.GetActiveAccountAsync().ConfigureAwait(false);
        if (account is null)
            return null;

        var state = _organizationService.Current;
        var isSameIdentity = state.WinoAccountId == account.Id
                             && state.IsBusinessIdentity
                             && string.Equals(account.Email?.Trim(), email, StringComparison.OrdinalIgnoreCase);
        return isSameIdentity ? null : account;
    }

    /// <summary>Counts down the resend wait and a sign-in block once a second; memory only.</summary>
    private void StartCountdown(TimeSpan resendAfter)
    {
        StopCountdown();
        if (resendAfter > TimeSpan.Zero)
            _resendAvailableUtc = DateTimeOffset.UtcNow + resendAfter;

        var countdown = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _countdown = countdown;
        UpdateCountdown();
        _ = RunCountdownAsync(countdown.Token);
    }

    private async Task RunCountdownAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var now = DateTimeOffset.UtcNow;
                if (now >= _resendAvailableUtc && now >= _blockedUntilUtc)
                {
                    await ExecuteUIThread(UpdateCountdown).ConfigureAwait(false);
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                await ExecuteUIThread(UpdateCountdown).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void UpdateCountdown()
    {
        var seconds = (int)Math.Ceiling((_resendAvailableUtc - DateTimeOffset.UtcNow).TotalSeconds);
        ResendText = seconds > 0 ? string.Format(Translator.BusinessSignIn_ResendIn, seconds) : Translator.BusinessSignIn_Resend;
        if (DateTimeOffset.UtcNow >= _blockedUntilUtc && ErrorText.Length > 0 && _blockedUntilUtc != DateTimeOffset.MinValue)
        {
            _blockedUntilUtc = DateTimeOffset.MinValue;
            ErrorText = string.Empty;
        }

        ResendCommand.NotifyCanExecuteChanged();
        VerifyCommand.NotifyCanExecuteChanged();
    }

    private void StopCountdown()
    {
        _countdown?.Cancel();
        _countdown?.Dispose();
        _countdown = null;
    }

    private static bool IsValidEmail(string email)
        => email.Length is > 2 and <= 320
           && email.IndexOf('@') is > 0 and var at
           && at < email.Length - 1
           && MailAddress.TryCreate(email, out var parsed)
           && string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase);

    private static int? ReadIntDetail(JsonElement? details, string name)
        => details is { ValueKind: JsonValueKind.Object } element
           && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetInt32(out var number)
            ? number
            : null;

    private static DateTimeOffset? ReadDateDetail(JsonElement? details, string name)
        => details is { ValueKind: JsonValueKind.Object } element
           && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String
           && value.TryGetDateTimeOffset(out var date)
            ? date
            : null;

    /// <summary>Stops the countdown and any request still running; called when the dialog closes.</summary>
    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        StopCountdown();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
