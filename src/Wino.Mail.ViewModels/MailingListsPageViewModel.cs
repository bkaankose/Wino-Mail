#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.MimeBackfill;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Interfaces;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Requests;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>Settings › Mailing lists: the senders the user can unsubscribe from, one by one or many at once.</summary>
public partial class MailingListsPageViewModel : MailBaseViewModel,
    IRecipient<MailingListChanged>, IRecipient<MimeBackfillStatusChanged>, IRecipient<AccountUpdatedMessage>
{
    private const int MaxParallelRequests = 4;

    private readonly IMailingListService _mailingLists;
    private readonly IMailingListScanner _scanner;
    private readonly IMimeBackfillService _mimeBackfill;
    private readonly IMailingListUnsubscriber _unsubscriber;
    private readonly IAccountService _accountService;
    private readonly IMailDialogService _dialogService;
    private readonly ILinkBrowserService _linkBrowser;
    private readonly IExternalLauncher _externalLauncher;
    private readonly MailTriageCoordinator _triage;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly SemaphoreSlim _downloadStateLock = new(1, 1);
    private CancellationTokenSource? _scan;
    private bool _isSelectingAll;

    public MailingListsPageViewModel(IMessenger messenger,
                                     IMailingListService mailingLists,
                                     IMailingListScanner scanner,
                                     IMimeBackfillService mimeBackfill,
                                     IMailingListUnsubscriber unsubscriber,
                                     IAccountService accountService,
                                     IMailDialogService dialogService,
                                     ILinkBrowserService linkBrowser,
                                     IExternalLauncher externalLauncher,
                                     MailTriageCoordinator triage) : base(messenger)
    {
        _mailingLists = mailingLists;
        _scanner = scanner;
        _mimeBackfill = mimeBackfill;
        _unsubscriber = unsubscriber;
        _accountService = accountService;
        _dialogService = dialogService;
        _linkBrowser = linkBrowser;
        _externalLauncher = externalLauncher;
        _triage = triage;
    }

    public ObservableCollection<MailingListRowViewModel> Receiving { get; } = [];

    public ObservableCollection<MailingListRowViewModel> Unsubscribed { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReceivingEmpty))]
    [NotifyPropertyChangedFor(nameof(IsUnsubscribedEmpty))]
    [NotifyPropertyChangedFor(nameof(IsReceivingVisible))]
    [NotifyPropertyChangedFor(nameof(IsUnsubscribedVisible))]
    [NotifyPropertyChangedFor(nameof(IsNotScanned))]
    [NotifyPropertyChangedFor(nameof(IsNothingFound))]
    public partial bool IsUnsubscribedTab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReceivingEmpty))]
    [NotifyPropertyChangedFor(nameof(IsUnsubscribedEmpty))]
    [NotifyPropertyChangedFor(nameof(IsReceivingVisible))]
    [NotifyPropertyChangedFor(nameof(IsUnsubscribedVisible))]
    [NotifyPropertyChangedFor(nameof(IsNotScanned))]
    [NotifyPropertyChangedFor(nameof(IsNothingFound))]
    public partial bool IsLoaded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanText))]
    [NotifyPropertyChangedFor(nameof(ScanButtonText))]
    [NotifyPropertyChangedFor(nameof(CanChooseRows))]
    [NotifyCanExecuteChangedFor(nameof(UnsubscribeSelectedCommand))]
    public partial bool IsScanning { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanText))]
    public partial int ScanProgress { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanText))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyDescription))]
    [NotifyPropertyChangedFor(nameof(IsNotScanned))]
    [NotifyPropertyChangedFor(nameof(IsNothingFound))]
    public partial DateTime? LastScanUtc { get; private set; }

    /// <summary>The accounts whose mail is not all on this device; empty when the scan can see everything.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDownloadNotice))]
    public partial string DownloadNotice { get; private set; } = string.Empty;

    public bool HasDownloadNotice => DownloadNotice.Length > 0;

    public string ScanText => IsScanning
        ? string.Format(CultureInfo.CurrentCulture, Translator.MailingLists_ScanRunning, (ScanProgress / 100d).ToString("P0", CultureInfo.CurrentCulture))
        : LastScanUtc is { } last
            ? string.Format(CultureInfo.CurrentCulture, Translator.MailingLists_ScanLast, last.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : Translator.MailingLists_ScanNever;

    public string ScanButtonText => IsScanning ? Translator.MailingLists_ScanStop : Translator.MailingLists_Scan;

    public string EmptyTitle => LastScanUtc is null ? Translator.MailingLists_NotScanned : Translator.MailingLists_Empty;

    public string EmptyDescription => LastScanUtc is null ? Translator.MailingLists_NotScannedDescription : Translator.MailingLists_EmptyDescription;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseRows))]
    [NotifyCanExecuteChangedFor(nameof(UnsubscribeSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleScanCommand))]
    public partial bool IsBulkRunning { get; set; }

    public bool CanChooseRows => !IsBulkRunning && !IsScanning;

    public bool IsReceivingVisible => IsLoaded && !IsUnsubscribedTab && Receiving.Count > 0;

    public bool IsReceivingEmpty => IsLoaded && !IsUnsubscribedTab && Receiving.Count == 0;

    /// <summary>The Receiving tab is empty because no scan ran yet.</summary>
    public bool IsNotScanned => IsReceivingEmpty && LastScanUtc is null;

    public bool IsNothingFound => IsReceivingEmpty && LastScanUtc is not null;

    public bool IsUnsubscribedVisible => IsLoaded && IsUnsubscribedTab && Unsubscribed.Count > 0;

    public bool IsUnsubscribedEmpty => IsLoaded && IsUnsubscribedTab && Unsubscribed.Count == 0;

    public int SelectedCount => Receiving.Count(static row => row.IsSelected);

    /// <summary>Null while only some rows are selected.</summary>
    public bool? AllSelected
    {
        get
        {
            var selected = SelectedCount;
            return selected == 0 ? false : Receiving.All(static row => row.IsSelected || !row.CanSelect) ? true : null;
        }
    }

    public string HeaderText => SelectedCount is > 0 and var count
        ? string.Format(CultureInfo.CurrentCulture, Translator.MailingLists_SelectedCount, count)
        : Translator.MailingLists_SortedByCount;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        LastScanUtc = _scanner.LastScanUtc;
        _ = RefreshDownloadNoticeAsync();
        await LoadAsync();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        _scan?.Cancel();
    }

    private bool CanToggleScan => !IsBulkRunning;

    /// <summary>Starts a scan, or stops the one that runs. A stopped scan leaves the lists as they were.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleScan), AllowConcurrentExecutions = true)]
    private async Task ToggleScanAsync()
    {
        if (_scan is { } running)
        {
            running.Cancel();
            return;
        }

        using var scan = new CancellationTokenSource();
        _scan = scan;
        ScanProgress = 0;
        IsScanning = true;

        try
        {
            await _scanner.ScanAsync(new Progress<int>(percent => _ = ExecuteUIThread(() => ScanProgress = Math.Max(ScanProgress, percent))), scan.Token);
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The mailing list scan failed.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            _scan = null;
            LastScanUtc = _scanner.LastScanUtc;
            IsScanning = false;
            _ = RefreshDownloadNoticeAsync();
        }
    }

    private async Task RefreshDownloadNoticeAsync()
    {
        await _downloadStateLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var statuses = await _mimeBackfill.GetAccountStatusesAsync().ConfigureAwait(false);
            var waiting = statuses
                .Where(static status => status.State is not (AccountDownloadState.Completed or AccountDownloadState.NotApplicable))
                .Select(static status => status.AccountId)
                .ToHashSet();
            var names = waiting.Count == 0
                ? []
                : (await _accountService.GetAccountsAsync().ConfigureAwait(false))
                    .Where(account => waiting.Contains(account.Id))
                    .Select(static account => string.IsNullOrWhiteSpace(account.Name) ? account.Address : account.Name)
                    .ToList();

            var notice = names.Count == 0
                ? string.Empty
                : string.Format(CultureInfo.CurrentCulture, Translator.MailingLists_NotDownloadedMessage, string.Join(", ", names));

            await ExecuteUIThread(() => DownloadNotice = notice);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not read the download state for the mailing lists.");
        }
        finally
        {
            _downloadStateLock.Release();
        }
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<MailingListChanged>(this);
        Messenger.Register<MimeBackfillStatusChanged>(this);
        Messenger.Register<AccountUpdatedMessage>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<MailingListChanged>(this);
        Messenger.Unregister<MimeBackfillStatusChanged>(this);
        Messenger.Unregister<AccountUpdatedMessage>(this);
    }

    void IRecipient<MimeBackfillStatusChanged>.Receive(MimeBackfillStatusChanged message) => _ = RefreshDownloadNoticeAsync();

    void IRecipient<AccountUpdatedMessage>.Receive(AccountUpdatedMessage message) => _ = RefreshDownloadNoticeAsync();

    public async void Receive(MailingListChanged message)
    {
        if (message.Source == EntityUpdateSource.Server)
        {
            // A bulk run loads once at its end.
            if (!IsBulkRunning)
                await LoadAsync();

            return;
        }

        await ExecuteUIThread(() =>
        {
            if (FindRow(message.MailingListId) is { } row)
                SetState(row, message.Source == EntityUpdateSource.ClientReverted ? MailingListRowState.NotAccepted : MailingListRowState.Working);
        });
    }

    public async Task LoadAsync()
    {
        await _loadLock.WaitAsync();
        try
        {
            var lists = await _mailingLists.GetAllAsync().ConfigureAwait(false);
            var accounts = (await _accountService.GetAccountsAsync().ConfigureAwait(false)).ToDictionary(static account => account.Id);

            await ExecuteUIThread(() => Show(lists.Where(list => accounts.ContainsKey(list.Subscription.MailAccountId)).ToList(), accounts));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not load the mailing lists.");
            await ExecuteUIThread(() => _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error));
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private void Show(List<MailingListInfo> lists, Dictionary<Guid, MailAccount> accounts)
    {
        var existing = Receiving.Concat(Unsubscribed).ToDictionary(static row => row.Id);
        var sendersWithSeveralLists = lists
            .GroupBy(static list => (list.Subscription.MailAccountId, list.Subscription.SenderAddress))
            .Where(static group => group.Count() > 1)
            .Select(static group => group.Key)
            .ToHashSet();

        var rows = lists.ToDictionary(static list => list.Subscription.Id, list =>
        {
            var account = accounts[list.Subscription.MailAccountId];
            var route = _unsubscriber.GetRoute(list.Subscription, account.ProviderType);
            var accountName = accounts.Count > 1 ? account.Name ?? account.Address : null;
            var showsListId = sendersWithSeveralLists.Contains((list.Subscription.MailAccountId, list.Subscription.SenderAddress));

            if (!existing.TryGetValue(list.Subscription.Id, out var row))
            {
                row = new MailingListRowViewModel(list, route, accountName, showsListId);
                row.PropertyChanged += RowPropertyChanged;
                return row;
            }

            if (row.Info.Subscription.UnsubscribedAtUtc != list.Subscription.UnsubscribedAtUtc)
                row.State = MailingListRowState.Idle;

            row.Update(list, route, accountName, showsListId);
            return row;
        });

        foreach (var row in existing.Values.Where(row => !rows.ContainsKey(row.Id)))
            row.PropertyChanged -= RowPropertyChanged;

        Arrange(Receiving, lists
            .Where(static list => list.IsReceiving)
            .OrderByDescending(static list => list.RecentMailCount)
            .ThenByDescending(static list => list.Subscription.LastMailDateUtc)
            .Select(list => rows[list.Subscription.Id]));

        Arrange(Unsubscribed, lists
            .Where(static list => !list.IsReceiving)
            .OrderByDescending(static list => list.IsStillSending)
            .ThenByDescending(static list => list.Subscription.UnsubscribedAtUtc)
            .Select(list => rows[list.Subscription.Id]));

        IsLoaded = true;
        OnPropertyChanged(nameof(IsReceivingVisible));
        OnPropertyChanged(nameof(IsReceivingEmpty));
        OnPropertyChanged(nameof(IsNotScanned));
        OnPropertyChanged(nameof(IsNothingFound));
        OnPropertyChanged(nameof(IsUnsubscribedVisible));
        OnPropertyChanged(nameof(IsUnsubscribedEmpty));
        RefreshSelection();
    }

    // Rows that stay keep their place on screen and the keyboard focus.
    private static void Arrange(ObservableCollection<MailingListRowViewModel> target, IEnumerable<MailingListRowViewModel> wanted)
    {
        var rows = wanted.ToList();
        var kept = rows.ToHashSet();

        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!kept.Contains(target[i]))
                target.RemoveAt(i);
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var current = target.IndexOf(rows[i]);

            if (current < 0)
                target.Insert(i, rows[i]);
            else if (current != i)
                target.Move(current, i);
        }
    }

    private void RowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isSelectingAll && e.PropertyName == nameof(MailingListRowViewModel.IsSelected))
            RefreshSelection();
    }

    private void RefreshSelection()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(HeaderText));
        UnsubscribeSelectedCommand.NotifyCanExecuteChanged();
    }

    public void ToggleSelectAll()
    {
        var select = AllSelected != true;

        _isSelectingAll = true;
        foreach (var row in Receiving)
            row.IsSelected = select && row.CanSelect;
        _isSelectingAll = false;

        RefreshSelection();
    }

    private bool CanUnsubscribeSelected => !IsBulkRunning && !IsScanning && Receiving.Any(static row => row.IsSelected);

    [RelayCommand(CanExecute = nameof(CanUnsubscribeSelected))]
    private async Task UnsubscribeSelectedAsync()
    {
        var selected = Receiving.Where(static row => row.IsSelected && row.CanSelect).ToList();
        var oneClick = selected.Where(static row => row.Route == MailingListUnsubscribeRoute.OneClick).ToList();
        var byEmail = selected.Where(static row => row.Route == MailingListUnsubscribeRoute.Email).ToList();
        var needUser = selected.Count - oneClick.Count - byEmail.Count;

        if (oneClick.Count + byEmail.Count == 0)
        {
            _dialogService.InfoBarMessage(Translator.MailingLists_Title, Translator.MailingLists_OnlyWebsites, InfoBarMessageType.Information);
            return;
        }

        var details = new List<string>();
        if (oneClick.Count > 0) details.Add(Count(Translator.MailingLists_ConfirmOneClick, oneClick.Count));
        if (byEmail.Count > 0) details.Add(Count(Translator.MailingLists_ConfirmEmail, byEmail.Count));
        if (needUser > 0) details.Add(Count(Translator.MailingLists_ConfirmWebsite, needUser));

        if (!await _dialogService.ShowConfirmationDialogAsync(string.Join("\n", details), Translator.MailingLists_ConfirmTitle, Translator.Unsubscribe))
            return;

        IsBulkRunning = true;
        int unsubscribed = 0, asked = 0, failed = 0;

        try
        {
            using var slots = new SemaphoreSlim(MaxParallelRequests);
            var results = await Task.WhenAll(oneClick.Concat(byEmail).Select(async row =>
            {
                await slots.WaitAsync();
                try
                {
                    return await RunAsync(row);
                }
                finally
                {
                    slots.Release();
                }
            }));

            unsubscribed = results.Count(static result => result == MailingListUnsubscribeOutcome.Unsubscribed);
            asked = results.Count(static result => result == MailingListUnsubscribeOutcome.EmailQueued);
            failed = results.Length - unsubscribed - asked;
        }
        finally
        {
            IsBulkRunning = false;
            foreach (var row in selected)
                row.IsSelected = false;
            await LoadAsync();
        }

        var summary = new List<string>();
        if (unsubscribed > 0) summary.Add(Count(Translator.MailingLists_ResultUnsubscribed, unsubscribed));
        if (asked > 0) summary.Add(Count(Translator.MailingLists_ResultEmail, asked));
        if (needUser > 0) summary.Add(Count(Translator.MailingLists_ResultWebsite, needUser));
        if (failed > 0) summary.Add(Count(Translator.MailingLists_ResultNotAccepted, failed));

        _dialogService.InfoBarMessage(Translator.MailingLists_Title, string.Join(" ", summary), failed > 0 ? InfoBarMessageType.Warning : InfoBarMessageType.Success);
    }

    public async Task ExecuteAsync(MailingListRowViewModel row, MailingListRowAction action)
    {
        ArgumentNullException.ThrowIfNull(row);

        try
        {
            switch (action)
            {
                case MailingListRowAction.Unsubscribe:
                    var question = row.Route == MailingListUnsubscribeRoute.Email
                        ? string.Format(CultureInfo.CurrentCulture, Translator.DialogMessage_UnsubscribeConfirmationMailtoMessage, row.Name, row.List.MailRecipients)
                        : string.Format(CultureInfo.CurrentCulture, Translator.DialogMessage_UnsubscribeConfirmationOneClickMessage, row.Name);

                    if (await _dialogService.ShowConfirmationDialogAsync(question, Translator.DialogMessage_UnsubscribeConfirmationTitle, Translator.Unsubscribe))
                        await RunAsync(row);
                    break;

                case MailingListRowAction.OpenWebsite when Uri.TryCreate(row.List.WebUrl, UriKind.Absolute, out var website):
                    (await _linkBrowser.OpenLinkAsync(website, row.List.MailAccountId)).ThrowIfNotSucceeded();
                    SetState(row, MailingListRowState.AskingUser);
                    break;

                case MailingListRowAction.WriteEmail when Uri.TryCreate(row.List.MailtoUri, UriKind.Absolute, out var mailto):
                    (await _externalLauncher.LaunchUriAsync(mailto)).ThrowIfNotSucceeded();
                    SetState(row, MailingListRowState.AskingUser);
                    break;

                case MailingListRowAction.ConfirmDone:
                    await _mailingLists.SaveUnsubscribedAsync(row.Id, MailingListStatus.Unsubscribed);
                    break;

                case MailingListRowAction.ConfirmNotDone:
                    SetState(row, MailingListRowState.Idle);
                    break;

                case MailingListRowAction.BlockSender when await _accountService.GetAccountAsync(row.List.MailAccountId) is { } account:
                    await _triage.BlockSenderAsync(account, row.Address);
                    break;

                case MailingListRowAction.OpenWebsite or MailingListRowAction.WriteEmail:
                    _dialogService.InfoBarMessage(Translator.Info_UnsubscribeLinkInvalidTitle, Translator.Info_UnsubscribeLinkInvalidMessage, InfoBarMessageType.Error);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Mailing list action {Action} failed.", action);
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

    // Runs on the UI thread; one failure never stops the other rows of a bulk run.
    private async Task<MailingListUnsubscribeOutcome> RunAsync(MailingListRowViewModel row)
    {
        SetState(row, MailingListRowState.Working);

        MailingListUnsubscribeOutcome outcome;
        try
        {
            outcome = await _unsubscriber.UnsubscribeAsync(row.Id);
        }
        catch (AppLockedException ex)
        {
            _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, ex.Message, InfoBarMessageType.Warning);
            outcome = MailingListUnsubscribeOutcome.NotAccepted;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unsubscribing from a mailing list failed.");
            outcome = MailingListUnsubscribeOutcome.NotAccepted;
        }

        // A queued mail stays "Working" until MailingListChanged says whether it was sent.
        if (outcome == MailingListUnsubscribeOutcome.NotAccepted)
            SetState(row, MailingListRowState.NotAccepted);
        else if (outcome != MailingListUnsubscribeOutcome.EmailQueued)
            SetState(row, MailingListRowState.Idle);

        return outcome;
    }

    private void SetState(MailingListRowViewModel row, MailingListRowState state)
    {
        row.State = state;

        if (!row.CanSelect || state == MailingListRowState.Idle)
            row.IsSelected = false;
    }

    private MailingListRowViewModel? FindRow(Guid id)
        => Receiving.FirstOrDefault(row => row.Id == id) ?? Unsubscribed.FirstOrDefault(row => row.Id == id);

    private static string Count(string format, int count) => string.Format(CultureInfo.CurrentCulture, format, count);
}
