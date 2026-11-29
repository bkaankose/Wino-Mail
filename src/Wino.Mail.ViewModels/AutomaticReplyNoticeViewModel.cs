#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AutomaticReplies;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Which accounts' "Automatic replies are on" notices the user closed, and the state each was closed at. A notice comes
/// back when that state changes; the list lasts until the app closes.
/// </summary>
public sealed class AutomaticReplyNoticeDismissals
{
    private readonly Dictionary<Guid, AutomaticReplySettings> _dismissed = [];
    private readonly Lock _gate = new();

    public void Dismiss(Guid accountId, AutomaticReplySettings settings)
    {
        lock (_gate)
            _dismissed[accountId] = settings;
    }

    public bool IsDismissed(Guid accountId, AutomaticReplySettings settings)
    {
        lock (_gate)
            return _dismissed.TryGetValue(accountId, out var dismissed) && dismissed == settings;
    }
}

/// <summary>
/// The notice above the mail list while an account of the open folder sends automatic replies. It reads only the
/// service's in-memory state, so it appears once that state is known (after a synchronization or a visit to the editor).
/// The owning page forwards the open folder's accounts and registers this object's recipient with its own.
/// </summary>
public sealed partial class AutomaticReplyNoticeViewModel : ObservableObject, IRecipient<AutomaticReplyStateChanged>
{
    private readonly IMessenger _messenger;
    private readonly IAutomaticReplyService _automaticReplies;
    private readonly IAccountService _accountService;
    private readonly IMailDialogService _dialogService;
    private readonly AutomaticReplyNoticeDismissals _dismissals;
    private readonly IAppLockService? _appLockService;
    private readonly Func<Action, Task> _runOnUIThread;

    private IReadOnlyList<Guid> _accountIds = [];
    private Guid? _shownAccountId;
    private AutomaticReplySettings? _shownSettings;
    private int _refreshVersion;

    public AutomaticReplyNoticeViewModel(
        IMessenger messenger,
        IAutomaticReplyService automaticReplies,
        IAccountService accountService,
        IMailDialogService dialogService,
        AutomaticReplyNoticeDismissals dismissals,
        IAppLockService? appLockService,
        Func<Action, Task> runOnUIThread)
    {
        _messenger = messenger;
        _automaticReplies = automaticReplies;
        _accountService = accountService;
        _dialogService = dialogService;
        _dismissals = dismissals;
        _appLockService = appLockService;
        _runOnUIThread = runOnUIThread;
    }

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TurnOffCommand))]
    public partial bool IsTurningOff { get; set; }

    public void RegisterRecipients() => _messenger.Register<AutomaticReplyStateChanged>(this);

    public void UnregisterRecipients() => _messenger.Unregister<AutomaticReplyStateChanged>(this);

    public void Receive(AutomaticReplyStateChanged message)
    {
        if (_accountIds.Contains(message.AccountId))
            _ = RefreshAsync();
    }

    /// <summary>The accounts whose mail the list shows; in a merged view the first account sending replies is shown.</summary>
    public Task SetAccountsAsync(IEnumerable<Guid> accountIds)
    {
        _accountIds = accountIds.Distinct().ToArray();
        return RefreshAsync();
    }

    /// <summary>Called when the user closes the notice. It stays closed for that account until its state changes.</summary>
    public void Dismiss()
    {
        if (_shownAccountId is { } accountId && _shownSettings is { } settings)
            _dismissals.Dismiss(accountId, settings);

        IsOpen = false;
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var version = Interlocked.Increment(ref _refreshVersion);
        var now = DateTimeOffset.UtcNow;

        foreach (var accountId in _accountIds)
        {
            if (!_automaticReplies.TryGetCachedSettings(accountId, out var settings)
                || settings is null
                || !settings.IsActiveAt(now)
                || _dismissals.IsDismissed(accountId, settings))
                continue;

            var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
            if (account == null)
                continue;

            var message = settings.Status == AutomaticReplyStatus.Scheduled && settings.ScheduledEndUtc is { } end
                ? string.Format(Translator.AutomaticReplies_NoticeUntil, account.Address, end.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
                : account.Address ?? string.Empty;

            await _runOnUIThread(() =>
            {
                if (version != Volatile.Read(ref _refreshVersion))
                    return;

                _shownAccountId = accountId;
                _shownSettings = settings;
                Message = message;
                IsOpen = true;
            }).ConfigureAwait(false);
            return;
        }

        await _runOnUIThread(() =>
        {
            if (version != Volatile.Read(ref _refreshVersion))
                return;

            _shownAccountId = null;
            _shownSettings = null;
            IsOpen = false;
        }).ConfigureAwait(false);
    }

    private bool CanTurnOff() => !IsTurningOff;

    [RelayCommand(CanExecute = nameof(CanTurnOff))]
    private async Task TurnOffAsync()
    {
        if (_shownAccountId is not { } accountId)
            return;

        if (_appLockService?.AreActionsRefused == true)
        {
            _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, Translator.AppLock_ActionDenied, InfoBarMessageType.Warning);
            return;
        }

        IsTurningOff = true;

        try
        {
            var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The account no longer exists.");

            await _automaticReplies.TurnOffAsync(account).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _runOnUIThread(() => _dialogService.InfoBarMessage(Translator.AutomaticReplies_TurnOffFailedTitle, ex.Message, InfoBarMessageType.Error)).ConfigureAwait(false);
        }
        finally
        {
            await _runOnUIThread(() => IsTurningOff = false).ConfigureAwait(false);
        }
    }
}
