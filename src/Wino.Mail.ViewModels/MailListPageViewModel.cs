using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using MoreLinq;
using Nito.AsyncEx;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Common;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Requests.Mail;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Collections;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Messages;
using Wino.Mail.ViewModels.Search;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.Core.HoverActions;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.ViewModels.Requests;
using Wino.Core.Domain.Messaging.Client.Accounts;
using Wino.Core.Domain.Messaging.Client.Mails;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.ViewModels;

public partial class MailListPageViewModel : MailBaseViewModel,
    IShellMenuOwner,
    IRecipient<MailItemNavigationRequested>,
    IRecipient<MailSearchRequested>,
    IRecipient<ActiveMailFolderChangedEvent>,
    IRecipient<AccountSynchronizationCompleted>,
    IRecipient<NewMailSynchronizationRequested>,
    IRecipient<AccountSynchronizerStateChanged>,
    IRecipient<AccountCacheResetMessage>,
    IRecipient<ThumbnailAdded>,
    IRecipient<MailOperationRequested>,
    IRecipient<UndoableMailActionPackChanged>,
    IRecipient<RefreshUnreadCountsMessage>,
    IRecipient<IntelligenceMetadataChanged>,
    IRecipient<IntelligenceVisibilityChanged>,
    IRecipient<LanguageChanged>,
    IRecipient<PreferenceChangedMessage>,
    IRecipient<AccountMailActionsUpdated>,
    IRecipient<MailSnoozeChanged>,
    IRecipient<IgnoredThreadChanged>
{
    private Guid? trackingSynchronizationId = null;
    private int completedTrackingSynchronizationCount = 0;

    // Mails read while selected in an unread-only list (Unread filter or Gmail's Unread folder) stay listed
    // until the list reloads. Removing them would select the next row and read the whole list (#162, #1222).
    private readonly HashSet<Guid> readWhileSelectedUniqueIds = [];

    // Conversation siblings removed together with the last folder mail of an optimistic move or
    // delete. Reverting that change re-adds the mail and needs its conversation back.
    private readonly Dictionary<Guid, MailCopy[]> prunedSiblingsByRemovedId = [];

    public MailListStore MailCollection { get; } = new();
    private readonly AccessibilityAnnouncements _accessibilityAnnouncements;
    private readonly IWinoAccountIntelligenceSnapshotService? _entitlementService;
    private readonly ILocalAiAvailability? _localAiAvailability;
    private bool _canAccessIntelligence;

    [ObservableProperty]
    public partial MailListProjectionOptions MailListOptions { get; set; } = new();
    public ObservableCollection<FolderPivotViewModel> PivotFolders { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<IMenuOperation> ActionItems { get; set; } = [];

    [ObservableProperty]
    public partial MailListActionResolver? MailActionResolver { get; set; }

    private readonly SemaphoreSlim listManipulationSemepahore = new SemaphoreSlim(1);
    private readonly object mailLoadSync = new();
    private CancellationTokenSource mailLoadCancellationTokenSource = new();
    private long mailLoadGeneration;
    private long folderChangeGeneration;
    private int mailNavigationRequestVersion;
    private int otherInboxUnreadRequestVersion;
    private bool isLoadingMore;
    private MailFetchCursor nextMailCursor;
    private FolderPivotViewModel lastRequestedPivot;
    private TaskCompletionSource<bool> pendingFolderCompletion;

    public INavigationService NavigationService { get; }
    public IStatePersistanceService StatePersistenceService { get; }
    public IPreferencesService PreferencesService { get; }
    public INewThemeService ThemeService { get; }

    private readonly IAccountService _accountService;
    private readonly IMailDialogService _mailDialogService;
    private readonly IMailService _mailService;
    private readonly IMimeFileService _mimeFileService;
    private readonly INotificationBuilder _notificationBuilder;
    private readonly IFolderService _folderService;
    private readonly IContextMenuItemService _contextMenuItemService;
    private readonly ILogger _logger = Log.ForContext<MailListPageViewModel>();
    private readonly IMailCategoryService _mailCategoryService;
    private readonly IAppLockService _appLockService;
    private readonly IWinoRequestDelegator _winoRequestDelegator;
    private readonly WinoRequestCoordinator _requestCoordinator;
    private readonly IWinoLogger _winoLogger;
    private readonly ISynchronizationManager _synchronizationManager;
    private readonly IMailTransferService _mailTransferService;
    private readonly IDraftSyncRetryService _draftSyncRetryService;
    private readonly IMailProviderRegistry _providers;
    private MailItemViewModel _activeMailItem;
    private CancellationTokenSource markAsReadDelayCancellationTokenSource;
    private CancellationTokenSource? _dayChangeWatchCancellationTokenSource;
    private IReadOnlyList<MailItemViewModel> _selectedItems = [];
    private IReadOnlySet<Guid> _selectedItemIds = new HashSet<Guid>();
    private IReadOnlySet<string> _fullySelectedThreadKeys = new HashSet<string>(StringComparer.Ordinal);

    public List<SortingOption> SortingOptions { get; } =
    [
        new(Translator.SortingOption_Date, SortingOptionType.ReceiveDate),
        new(Translator.SortingOption_Name, SortingOptionType.Sender),
        new(Translator.SortingOption_Flagged, SortingOptionType.Flagged),
    ];

    public List<FilterOption> FilterOptions { get; } =
    [
        new (Translator.FilteringOption_All, FilterOptionType.All),
        new (Translator.FilteringOption_Unread, FilterOptionType.Unread),
        new (Translator.FilteringOption_Flagged, FilterOptionType.Flagged),
        new (Translator.FilteringOption_Files, FilterOptionType.Files)
    ];

    private FolderPivotViewModel _selectedFolderPivot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOtherInboxUnreadNoticeVisible))]
    [NotifyPropertyChangedFor(nameof(OtherInboxUnreadNoticeText))]
    public partial int OtherInboxUnreadCount { get; set; }

    public bool IsOtherInboxUnreadNoticeVisible =>
        PreferencesService.IsOtherInboxUnreadNoticeEnabled &&
        OtherInboxUnreadCount > 0 &&
        ActiveFolder?.SpecialFolderType == SpecialFolderType.Inbox &&
        PivotFolders.Any(pivot => pivot.IsFocused == false) &&
        SelectedFolderPivot?.IsFocused == true;

    public string OtherInboxUnreadNoticeText => string.Format(
        OtherInboxUnreadCount == 1
            ? Translator.OtherInboxUnreadNotice_Singular
            : Translator.OtherInboxUnreadNotice_Plural,
        OtherInboxUnreadCount);

    [ObservableProperty]
    public partial bool IsMultiSelectionModeEnabled { get; set; }

    partial void OnIsMultiSelectionModeEnabledChanged(bool value)
    {
        foreach (var pivot in PivotFolders)
        {
            pivot.IsExtendedMode = value;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedMessageText))]
    [NotifyPropertyChangedFor(nameof(DraggingMessageText))]
    public partial bool IsDragInProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedMessageText))]
    [NotifyPropertyChangedFor(nameof(DraggingMessageText))]
    public partial int DraggingItemsCount { get; set; }

    [ObservableProperty]
    public partial string SearchQuery { get; set; }

    public MailSearchCriteria SearchCriteria { get; private set; } = MailSearchCriteria.Empty;
    private IReadOnlyList<IMailItemFolder> SearchHandlingFolders { get; set; } = [];

    [ObservableProperty]
    public partial string SelectedHeaderButtonTitle { get; set; } = Translator.SearchBar_CurrentFolder;

    /// <summary>The folders the next search covers. Kept across folder navigation.</summary>
    [ObservableProperty]
    public partial MailSearchScope SearchScope { get; set; } = MailSearchScope.CurrentFolder;

    partial void OnSearchScopeChanged(MailSearchScope value)
        => SelectedHeaderButtonTitle = value switch
        {
            MailSearchScope.Subfolders => Translator.SearchBar_Subfolders,
            MailSearchScope.AllFolders => Translator.SearchBar_AllFolders,
            _ => Translator.SearchBar_CurrentFolder,
        };

    /// <summary>The filters of the search on screen, applied with the query until the search closes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveSearchFilterCount))]
    public partial MailSearchFilters SearchFilters { get; set; } = MailSearchFilters.Empty;

    public int ActiveSearchFilterCount => SearchFilters.ActiveCount;

    public ObservableCollection<MailSearchFilterChip> SearchFilterChips { get; } = [];

    /// <summary>The flyout's editable copy of <see cref="SearchFilters"/>.</summary>
    public MailSearchFilterEditor SearchFilterEditor { get; } = new();

    partial void OnSearchFiltersChanged(MailSearchFilters value)
    {
        SearchFilterChips.Clear();
        foreach (var chip in MailSearchFilterChip.From(value))
            SearchFilterChips.Add(chip);
    }

    /// <summary>A query, a filter, or both put the list into search mode.</summary>
    private bool IsSearchRequested => !string.IsNullOrWhiteSpace(SearchQuery) || SearchCriteria.HasFilters;

    public void SetSearchCriteria(MailSearchCriteria criteria, IReadOnlyList<IMailItemFolder> folders)
    {
        SearchCriteria = criteria ?? MailSearchCriteria.Empty;
        SearchHandlingFolders = folders ?? [];
        SearchQuery = SearchCriteria.Query;
        IsOnlineSearchEnabled = SearchCriteria.ExecutionMode == SearchMode.Online;
    }

    public static ImmutableArray<MailSearchScope> SearchScopes { get; } =
        [MailSearchScope.CurrentFolder, MailSearchScope.Subfolders, MailSearchScope.AllFolders];

    /// <summary>
    /// Runs <paramref name="query"/> with the current <see cref="SearchScope"/> and <see cref="SearchFilters"/>.
    /// Results are dropped when the folder changes or <paramref name="cancellationToken"/> is cancelled before they apply.
    /// </summary>
    public Task SearchAsync(string query, bool includeServer, CancellationToken cancellationToken = default)
        => SearchAsync(query, includeServer ? SearchBarReach.IncludeServer : SearchBarReach.DownloadedOnly, cancellationToken);

    /// <inheritdoc cref="SearchAsync(string, bool, CancellationToken)"/>
    public async Task SearchAsync(string query, SearchBarReach reach, CancellationToken cancellationToken = default)
    {
        if (reach == SearchBarReach.Smart)
            SearchFilters = MailSearchFilters.Empty;

        var scope = GetEffectiveSearchScope(SearchScope, reach);
        var filters = SearchFilters;
        var activeFolders = ActiveFolder?.HandlingFolders.ToArray() ?? [];
        var generation = Volatile.Read(ref folderChangeGeneration);
        var request = Interlocked.Increment(ref _searchRequest);

        var folders = await MailSearchFolderResolver.ResolveAsync(scope, activeFolders, LoadSearchAccountFoldersAsync).ConfigureAwait(false);
        var criteria = MailSearchCriteriaFactory.Create(query,
            reach,
            scope, filters, DateTime.Now,
            folders.Select(static folder => folder.Id).ToArray(),
            folders.Select(static folder => folder.MailAccountId).Distinct().ToArray());

        await ExecuteUIThread(() =>
        {
            if (cancellationToken.IsCancellationRequested || generation != Volatile.Read(ref folderChangeGeneration) ||
                request != Volatile.Read(ref _searchRequest)) return;

            SetSearchCriteria(criteria, folders);
            if (PerformSearchCommand.CanExecute(null)) PerformSearchCommand.Execute(null);
        });
    }

    /// <summary>Counts the searches and the clears, so that a search that is still resolving its folders cannot return after a clear.</summary>
    private int _searchRequest;

    /// <summary>Removes the query and the filters. The folder loads again only when a search was on screen, not when typed text was never searched.</summary>
    public Task ClearSearchAsync()
    {
        Interlocked.Increment(ref _searchRequest);
        var wasSearching = IsInSearchMode || SearchCriteria.IsActive;
        SearchFilters = MailSearchFilters.Empty;
        IsOnlineSearchButtonVisible = false;
        SetSearchCriteria(MailSearchCriteria.Empty, []);
        return wasSearching ? PerformSearchAsync() : Task.CompletedTask;
    }

    private async Task<IReadOnlyList<IMailItemFolder>> LoadSearchAccountFoldersAsync(Guid accountId)
        => (await _folderService.GetFoldersAsync(accountId).ConfigureAwait(false)).Cast<IMailItemFolder>().ToList();

    /// <summary>
    /// <paramref name="canAccess"/> is the Wino Intelligence entitlement. Smart label chips the on-device model wrote show
    /// without it while the AI Features are available.
    /// </summary>
    public Task ApplyIntelligenceEntitlementAsync(bool canAccess)
    {
        _canAccessIntelligence = canAccess;
        var canShow = CanShowIntelligenceTiles();
        foreach (var item in MailCollection.Items)
            item.CanShowIntelligence = canShow;

        return Task.CompletedTask;
    }

    private bool CanShowIntelligenceTiles()
        => _canAccessIntelligence ||
           _entitlementService?.CurrentEntitlement.CanAccessSurfaces == true ||
           _localAiAvailability?.IsAvailable == true;

    [ObservableProperty]
    public partial FilterOption SelectedFilterOption { get; set; }
    private SortingOption _selectedSortingOption;

    // Indicates state when folder is initializing. It can happen after folder navigation, search or filter change applied or loading more items.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(IsFolderEmpty))]
    [NotifyPropertyChangedFor(nameof(IsSnoozedEmptyDescriptionVisible))]
    [NotifyPropertyChangedFor(nameof(IsVirtualFolderEmptyDescriptionVisible))]
    [NotifyPropertyChangedFor(nameof(IsProgressRing))]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreItemsCommand))]
    public partial bool IsInitializingFolder { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreItemsCommand))]
    public partial bool FinishedLoading { get; set; } = false;

    public bool CanLoadMoreItems => !IsInitializingFolder && !IsOnlineSearchEnabled && !FinishedLoading;

    [ObservableProperty]
    public partial InfoBarMessageType BarSeverity { get; set; }

    [ObservableProperty]
    public partial string BarMessage { get; set; }

    [ObservableProperty]
    public partial double MailListLength { get; set; } = 420;

    [ObservableProperty]
    public partial double MaxMailListLength { get; set; } = 1200;

    [ObservableProperty]
    public partial string BarTitle { get; set; }

    [ObservableProperty]
    public partial bool IsBarOpen { get; set; }

    [ObservableProperty]
    public partial bool IsUndoMailActionBarOpen { get; set; }

    [ObservableProperty]
    public partial string UndoMailActionBarTitle { get; set; }

    [ObservableProperty]
    public partial InfoBarMessageType UndoMailActionBarSeverity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UndoMailActionBarDismissInterval))]
    public partial UndoableMailActionPack CurrentVisibleUndoMailActionPack { get; set; }

    public int UndoMailActionBarDismissInterval => Math.Clamp(CurrentVisibleUndoMailActionPack?.IntervalInSeconds ?? 5, 1, 10);

    /// <summary>
    /// Current folder that is being represented from the menu.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSynchronize))]
    [NotifyPropertyChangedFor(nameof(IsFolderSynchronizationEnabled))]
    [NotifyPropertyChangedFor(nameof(IsSynchronizationDisabledNoticeVisible))]
    [NotifyPropertyChangedFor(nameof(IsCategoryView))]
    [NotifyPropertyChangedFor(nameof(IsSyncButtonVisible))]
    [NotifyPropertyChangedFor(nameof(IsJunkFolder))]
    [NotifyPropertyChangedFor(nameof(IsEmptyFolderButtonVisible))]
    [NotifyPropertyChangedFor(nameof(IsMergedAccountView))]
    [NotifyPropertyChangedFor(nameof(IsSnoozedView))]
    [NotifyPropertyChangedFor(nameof(EmptyFolderText))]
    [NotifyPropertyChangedFor(nameof(IsSnoozedEmptyDescriptionVisible))]
    [NotifyPropertyChangedFor(nameof(IsVirtualFolderView))]
    [NotifyPropertyChangedFor(nameof(ActiveVirtualFolder))]
    [NotifyPropertyChangedFor(nameof(IsSearchScopeSelectable))]
    [NotifyPropertyChangedFor(nameof(IsVirtualFolderEmptyDescriptionVisible))]
    [NotifyCanExecuteChangedFor(nameof(EmptyFolderCommand))]
    public partial IBaseFolderMenuItem ActiveFolder { get; set; }

    public bool IsMergedAccountView => ActiveFolder is IMergedAccountFolderMenuItem or IMergedMailCategoryMenuItem or VirtualFolderMenuItem { SpansSeveralAccounts: true };

    // A virtual folder over several folders always shows the account chip, which carries each row's real folder, even when the preference hides it elsewhere.
    private AccountNicknamePosition CurrentAccountNicknamePosition
        => ActiveFolder is VirtualFolderMenuItem { SpansSeveralFolders: true }
            ? GetVirtualFolderNicknamePosition()
            : IsMergedAccountView ? PreferencesService.AccountNicknamePosition : AccountNicknamePosition.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSynchronize))]
    [NotifyCanExecuteChangedFor(nameof(EmptyFolderCommand))]
    public partial bool IsAccountSynchronizerInSynchronization { get; set; }

    /// <summary>
    /// The mail pane belongs to the mail mode view model. The page hands it to the shell
    /// when the inner frame navigates here.
    /// </summary>
    public IShellMenuProvider ShellMenuProvider { get; }

    /// <summary>"Automatic replies are on" above the list, for the accounts of the open folder.</summary>
    public AutomaticReplyNoticeViewModel AutomaticRepliesNotice { get; }

    public MailListPageViewModel(IMessenger messenger, IMailDialogService dialogService,
                                 INavigationService navigationService,
                                 IAccountService accountService,
                                 IMailDialogService mailDialogService,
                                 IMailService mailService,
                                 IMimeFileService mimeFileService,
                                 IStatePersistanceService statePersistenceService,
                                 INotificationBuilder notificationBuilder,
                                 IFolderService folderService,
                                 IContextMenuItemService contextMenuItemService,
                                 IMailCategoryService mailCategoryService,
                                 IWinoRequestDelegator winoRequestDelegator,
                                 WinoRequestCoordinator requestCoordinator,
                                 IPreferencesService preferencesService,
                                 INewThemeService themeService,
                                 IWinoLogger winoLogger,
                                 ISynchronizationManager synchronizationManager,
                                 IDraftSyncRetryService draftSyncRetryService,
                                 IMailProviderRegistry providers,
                                 IMailTransferService mailTransferService,
                                 IAutomaticReplyService automaticReplyService,
                                 AutomaticReplyNoticeDismissals automaticReplyNoticeDismissals,
                                 IVirtualFolderService virtualFolderService,
                                 IMailShellClient shellMenuProvider = null,
                                 IWinoAccountIntelligenceSnapshotService entitlementService = null,
                                 IAppLockService appLockService = null,
                                 IMailSnoozeService snoozeService = null,
                                 IIgnoredThreadService ignoredThreads = null,
                                 ISenderBlockService senderBlocks = null,
                                 IScheduledSendService scheduledSends = null,
                                 IMailFollowUpService followUps = null,
                                 IAdvancedSearchService advancedSearch = null,
                                 ILocalAiAvailability localAiAvailability = null,
                                 AccessibilityAnnouncements accessibilityAnnouncements = null,
                                 ISmartSearchService smartSearch = null) : base(messenger)
    {
        _smartSearch = smartSearch;
        _localAiAvailability = localAiAvailability;
        _accessibilityAnnouncements = accessibilityAnnouncements;
        _virtualFolderService = virtualFolderService;
        _advancedSearch = advancedSearch;
        _followUps = followUps;
        _ = _followUps?.InitializeAsync();
        _scheduledSends = scheduledSends;
        _ = _scheduledSends?.InitializeAsync();
        _senderBlocks = senderBlocks;
        _snoozeService = snoozeService;
        _ignoredThreads = ignoredThreads;
        _ = _ignoredThreads?.InitializeAsync();
        ShellMenuProvider = shellMenuProvider;
        _appLockService = appLockService;

        _winoLogger = winoLogger;
        _accountService = accountService;
        _mailDialogService = mailDialogService;
        _mailService = mailService;
        _mimeFileService = mimeFileService;
        _folderService = folderService;
        _contextMenuItemService = contextMenuItemService;
        _mailCategoryService = mailCategoryService;
        _winoRequestDelegator = winoRequestDelegator;
        _requestCoordinator = requestCoordinator;
        _synchronizationManager = synchronizationManager;
        _mailTransferService = mailTransferService;
        _draftSyncRetryService = draftSyncRetryService;
        _providers = providers;
        _entitlementService = entitlementService;
        AutomaticRepliesNotice = new AutomaticReplyNoticeViewModel(
            messenger, automaticReplyService, accountService, mailDialogService, automaticReplyNoticeDismissals, appLockService, ExecuteUIThread);

        PreferencesService = preferencesService;
        ThemeService = themeService;
        StatePersistenceService = statePersistenceService;
        _notificationBuilder = notificationBuilder;
        NavigationService = navigationService;

        SelectedFilterOption = FilterOptions[0];
        SelectedSortingOption = GetPreferredSortingOption();
        MailCollection.MailItemFactory = CreateMailItemViewModel;
        MailCollection.ItemUpdated = ApplyViewedFolderScope;
        RefreshMailListOptions();

        MailListLength = statePersistenceService.MailListPaneLength;
        SetupTopBarActions();
    }

    partial void OnActiveFolderChanged(IBaseFolderMenuItem value)
    {
        // Filters may have changed on the Mail filters page; the menus read the blocked senders from memory.
        _ = _senderBlocks?.RefreshAsync();

        Interlocked.Increment(ref otherInboxUnreadRequestVersion);
        OtherInboxUnreadCount = 0;
        UpdateAccountNicknamePositionForItems();
        SetupTopBarActions();
        OnPropertyChanged(nameof(IsOtherInboxUnreadNoticeVisible));
        _ = AutomaticRepliesNotice.SetAccountsAsync(value?.HandlingFolders.Select(folder => folder.MailAccountId) ?? Array.Empty<Guid>());
        _ = UpdateVirtualFolderPresentationAsync();
    }

    private MailItemViewModel CreateMailItemViewModel(MailCopy mailCopy)
    {
        var item = new MailItemViewModel(mailCopy, CurrentAccountNicknamePosition)
        {
            CanShowIntelligence = CanShowIntelligenceTiles(),
            SearchReason = IsSmartSearch ? _smartListing.Reasons.GetValueOrDefault(mailCopy.UniqueId) : null
        };

        ApplySnoozeState(item);
        ApplyScheduledSendState(item);
        ApplyFollowUpState(item);
        item.IsIgnoredThread = _ignoredThreads?.IsIgnored(mailCopy) == true;
        ApplyViewedFolderScope(item);
        return item;
    }

    private void UpdateAccountNicknamePositionForItems()
        => MailCollection.UpdateAccountNicknamePosition(CurrentAccountNicknamePosition);

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        StartDayChangeWatch();
    }

    public override async void OnNavigatedFrom(NavigationMode mode, object? parameters)
        => await DeactivateAsync(mode, parameters);

    public async Task DeactivateAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        StopDayChangeWatch();

        CancelPendingMarkAsRead();
        CancelActiveMailLoad();
        CompletePendingFolderNavigation(false);

        var pendingTrace = MailListLoadTrace.Current;
        ReportMailLoadTrace(pendingTrace);
        MailListLoadTrace.End(pendingTrace);

        await MailCollection.ClearAsync();
        MailCollection.Cleanup();
    }

    public IReadOnlyList<MailItemViewModel> SelectedItems => _selectedItems;

    public int SelectedItemsCount => _selectedItems.Count;

    public bool HasSingleItemSelected => SelectedItemsCount == 1;

    public bool IsAllItemsSelected =>
        MailCollection.Count > 0 &&
        SelectedItemsCount == MailCollection.Count;

    public bool HasSingleFullySelectedThread
    {
        get
        {
            if (_fullySelectedThreadKeys.Count != 1 || SelectedItemsCount < 2)
            {
                return false;
            }

            var threadKey = _fullySelectedThreadKeys.First();
            return _selectedItems.All(item =>
                string.Equals(item.ThreadKey, threadKey, StringComparison.Ordinal));
        }
    }

    public bool IsMailSelected(Guid uniqueId) => _selectedItemIds.Contains(uniqueId);

    public Task CreateTestNotificationsAsync(IEnumerable<MailItemViewModel> mailItems)
        => _notificationBuilder.CreateTestNotificationsAsync(mailItems.Select(static item => item.MailCopy));

    public void ApplyMailSelectionSnapshot(MailListSelectionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        _selectedItems = snapshot.SelectedItems
            .OfType<MailItemViewModel>()
            .DistinctBy(static item => item.UniqueId)
            .ToArray();
        _selectedItemIds = _selectedItems
            .Select(static item => item.UniqueId)
            .ToHashSet();
        _fullySelectedThreadKeys = snapshot.FullySelectedThreadKeys
            .ToHashSet(StringComparer.Ordinal);

        var activeItem = HasSingleItemSelected
            ? _selectedItems[0]
            : HasSingleFullySelectedThread
                ? snapshot.ActiveItem as MailItemViewModel ??
                  GetDefaultThreadItem(_fullySelectedThreadKeys.First())
                : null;
        ActiveMailItemChanged(activeItem);

        OnPropertyChanged(nameof(SelectedItems));
        OnPropertyChanged(nameof(SelectedItemsCount));
        OnPropertyChanged(nameof(HasSingleItemSelected));
        OnPropertyChanged(nameof(IsAllItemsSelected));
        OnPropertyChanged(nameof(HasSingleFullySelectedThread));
        NotifyItemFoundState();
        NotifyItemSelected();
        SetupTopBarActions();
    }

    private MailItemViewModel GetDefaultThreadItem(string threadKey)
    {
        var threadItems = _selectedItems
            .Where(item => string.Equals(item.ThreadKey, threadKey, StringComparison.Ordinal));

        return PreferencesService.IsNewestThreadMailFirst
            ? threadItems.MaxBy(static item => item.DateSortKey)
            : threadItems.MinBy(static item => item.DateSortKey);
    }

    private void SetupTopBarActions()
    {
        var nextActions = SelectedItemsCount == 0
            ? CreateDisabledTopBarActions()
            : GetAvailableMailActions(SelectedItems).Cast<IMenuOperation>().ToArray();

        if (!HaveSameActionState(ActionItems, nextActions))
        {
            ActionItems = nextActions;
        }
    }

    private IReadOnlyList<IMenuOperation> CreateDisabledTopBarActions()
        =>
        (IMenuOperation[])
        [
            MailOperationMenuItem.Create(MailOperation.Reply, false),
            MailOperationMenuItem.Create(MailOperation.ReplyAll, false),
            MailOperationMenuItem.Create(MailOperation.Forward, false),
            MailOperationMenuItem.Create(MailOperation.Seperator, false),
            MailOperationMenuItem.Create(IsArchiveSpecialFolder ? MailOperation.UnArchive : MailOperation.Archive, false),
            MailOperationMenuItem.Create(MailOperation.SoftDelete, false),
            MailOperationMenuItem.Create(MailOperation.Move, false),
            MailOperationMenuItem.Create(MailOperation.SetFlag, false),
            MailOperationMenuItem.Create(MailOperation.MarkAsRead, false),
            MailOperationMenuItem.Create(MailOperation.Ignore, false),
            MailOperationMenuItem.Create(MailOperation.Seperator, false),
            MailOperationMenuItem.Create(IsJunkFolder ? MailOperation.MarkAsNotJunk : MailOperation.MoveToJunk, false)
        ];

    private static bool HaveSameActionState(
        IReadOnlyList<IMenuOperation> current,
        IReadOnlyList<IMenuOperation> next)
    {
        if (ReferenceEquals(current, next))
            return true;

        if (current == null || next == null || current.Count != next.Count)
            return false;

        for (var index = 0; index < current.Count; index++)
        {
            var currentItem = current[index];
            var nextItem = next[index];

            if (currentItem?.GetType() != nextItem?.GetType() ||
                !string.Equals(currentItem?.Identifier, nextItem?.Identifier, StringComparison.Ordinal) ||
                currentItem?.IsEnabled != nextItem?.IsEnabled ||
                currentItem?.IsSecondaryMenuPreferred != nextItem?.IsSecondaryMenuPreferred)
            {
                return false;
            }
        }

        return true;
    }

    #region Properties

    /// <summary>
    /// Selected internal folder. This can be either folder's own name or Focused-Other.
    /// </summary>
    public FolderPivotViewModel SelectedFolderPivot
    {
        get => _selectedFolderPivot;
        set
        {
            if (value == null && ActiveFolder != null)
                return;

            if (_selectedFolderPivot != null)
                _selectedFolderPivot.SelectedItemCount = 0;

            if (SetProperty(ref _selectedFolderPivot, value))
            {
                OnPropertyChanged(nameof(IsOtherInboxUnreadNoticeVisible));
            }
        }
    }

    private SortingOption GetPreferredSortingOption()
    {
        var preferred = PreferencesService?.MailListSortingOption ?? SortingOptionType.ReceiveDate;

        return SortingOptions.FirstOrDefault(option => option.Type == preferred) ?? SortingOptions[0];
    }

    /// <summary>
    /// Selected sorting option.
    /// </summary>
    public SortingOption SelectedSortingOption
    {
        get => _selectedSortingOption;
        set
        {
            if (SetProperty(ref _selectedSortingOption, value))
            {
                // Remember the choice for every folder and after a restart (issue 1312).
                if (value != null && PreferencesService != null && PreferencesService.MailListSortingOption != value.Type)
                {
                    PreferencesService.MailListSortingOption = value.Type;
                }

                if (value != null && MailCollection != null)
                {
                    RefreshMailListOptions();
                }
            }
        }
    }

    public bool CanSynchronize => !IsCategoryView && !IsSnoozedView && !IsAccountSynchronizerInSynchronization && IsFolderSynchronizationEnabled;
    public bool IsFolderSynchronizationEnabled => ActiveFolder?.IsSynchronizationEnabled ?? false;

    // POP3 downloads only the Inbox; its other folders exist only on this device and cannot be synchronized.
    public bool IsSynchronizationDisabledNoticeVisible => !IsFolderSynchronizationEnabled
        && ActiveFolder is not IFolderMenuItem { ParentAccount.ProviderType: MailProviderType.POP3 };
    public bool IsArchiveSpecialFolder => ActiveFolderRole == SpecialFolderType.Archive;
    public bool IsJunkFolder => ActiveFolderRole == SpecialFolderType.Junk;

    /// <summary>The active folder's role in its mailbox, so a shared mailbox's Archive or Junk acts like the account's own.</summary>
    private SpecialFolderType? ActiveFolderRole
        => ActiveFolder is IFolderMenuItem && ActiveFolder.HandlingFolders?.FirstOrDefault() is { IsInSharedMailbox: true } sharedFolder
            ? sharedFolder.RoleInMailbox
            : ActiveFolder?.SpecialFolderType;
    public bool IsCategoryView => ActiveFolder is IMailCategoryMenuItem or IMergedMailCategoryMenuItem;
    public bool IsSyncButtonVisible => !IsCategoryView && !IsSnoozedView;
    public bool IsEmptyFolderButtonVisible => IsJunkFolder && PreferencesService.IsShowEmptyJunkFolderEnabled;

    public string SelectedMessageText => IsDragInProgress
        ? string.Format(Translator.MailsDragging, DraggingItemsCount)
        : SelectedItemsCount > 0
            ? string.Format(Translator.MailsSelected, SelectedItemsCount)
            : Translator.NoMailSelected;

    public string DraggingMessageText => string.Format(Translator.MailsDragging, DraggingItemsCount);

    /// <summary>
    /// Indicates current state of the mail list. Doesn't matter it's loading or no.
    /// </summary>
    public bool IsEmpty => MailCollection.Count == 0 && !IsSmartSearchCardVisible;

    /// <summary>
    /// Progress ring only should be visible when the folder is initializing and there are no items. We don't need to show it when there are items.
    /// </summary>
    public bool IsProgressRing => IsInitializingFolder && IsEmpty;
    public bool IsFolderEmpty => !IsInitializingFolder && IsEmpty;

    public bool HasNoOnlineSearchResult { get; private set; }

    [ObservableProperty]
    public partial bool IsInSearchMode { get; set; }

    [ObservableProperty]
    public partial bool IsOnlineSearchButtonVisible { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreItemsCommand))]
    public partial bool IsOnlineSearchEnabled { get; set; }

    [ObservableProperty]
    public partial bool AreSearchResultsOnline { get; set; }

    #endregion

    private async void ActiveMailItemChanged(MailItemViewModel selectedMailItemViewModel)
    {
        if (_activeMailItem == selectedMailItemViewModel) return;

        CancelPendingMarkAsRead();

        _activeMailItem = selectedMailItemViewModel;
        ClearBackFromSnoozeOnOpen(_activeMailItem);

        Messenger.Send(new ActiveMailItemChangedEvent(_activeMailItem));

        if (_activeMailItem == null || _activeMailItem.IsRead) return;

        // Automatically set mark as read or not based on preferences.

        var markAsPreference = PreferencesService.MarkAsPreference;

        if (markAsPreference == MailMarkAsOption.WhenSelected)
        {
            await MarkMailAsReadAsync(_activeMailItem);
        }
        else if (markAsPreference == MailMarkAsOption.AfterDelay && PreferencesService.MarkAsDelay >= 0)
        {
            var delayedMailItem = _activeMailItem;
            var cancellationTokenSource = new CancellationTokenSource();
            markAsReadDelayCancellationTokenSource = cancellationTokenSource;

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(PreferencesService.MarkAsDelay), cancellationTokenSource.Token);

                if (ReferenceEquals(_activeMailItem, delayedMailItem) && !delayedMailItem.IsRead)
                {
                    await MarkMailAsReadAsync(delayedMailItem);
                }
            }
            catch (OperationCanceledException) when (cancellationTokenSource.IsCancellationRequested)
            {
            }
            finally
            {
                if (ReferenceEquals(markAsReadDelayCancellationTokenSource, cancellationTokenSource))
                {
                    markAsReadDelayCancellationTokenSource = null;
                }

                cancellationTokenSource.Dispose();
            }
        }
    }

    private Task MarkMailAsReadAsync(MailItemViewModel mailItem)
    {
        var package = new MailOperationPreperationRequest(MailOperation.MarkAsRead, mailItem.MailCopy);

        if (IsUnreadOnlyList())
        {
            readWhileSelectedUniqueIds.Add(mailItem.UniqueId);
        }

        return ExecuteMailOperationAsync(package);
    }

    private void CancelPendingMarkAsRead()
    {
        var cancellationTokenSource = markAsReadDelayCancellationTokenSource;
        markAsReadDelayCancellationTokenSource = null;
        cancellationTokenSource?.Cancel();
    }

    public void NotifyItemSelected()
    {
        OnPropertyChanged(nameof(SelectedMessageText));

        SelectedFolderPivot?.SelectedItemCount = SelectedItemsCount;
    }

    public void SetDragState(bool isDragInProgress, int draggingItemsCount = 0)
    {
        IsDragInProgress = isDragInProgress;
        DraggingItemsCount = isDragInProgress ? Math.Max(1, draggingItemsCount) : 0;
    }

    private void NotifyItemFoundState()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFolderEmpty));
        OnPropertyChanged(nameof(IsSnoozedEmptyDescriptionVisible));
        OnPropertyChanged(nameof(IsVirtualFolderEmptyDescriptionVisible));
    }

    public void Receive(PreferenceChangedMessage message)
        => _ = ExecuteUIThreadAsync(() => ApplyPreferenceChangeAsync(message.PropertyName));

    private async Task ApplyPreferenceChangeAsync(string propertyName)
    {
        if (propertyName is nameof(IPreferencesService.LeftHoverAction) or nameof(IPreferencesService.CenterHoverAction)
            or nameof(IPreferencesService.RightHoverAction) or nameof(IPreferencesService.LeftSwipeOperation)
            or nameof(IPreferencesService.RightSwipeOperation))
        {
            await RefreshMailActionResolverAsync();
            return;
        }

        if (propertyName is nameof(IPreferencesService.MarkAsPreference) or nameof(IPreferencesService.MarkAsDelay))
        {
            CancelPendingMarkAsRead();
            return;
        }

        if (propertyName == nameof(IPreferencesService.IsThreadingEnabled))
        {
            RefreshMailListOptions();

            if (ActiveFolder != null)
            {
                await InitializeFolderAsync();
            }

            return;
        }

        if (propertyName == nameof(IPreferencesService.IsMailListGroupHeadersEnabled))
        {
            RefreshMailListOptions();

            if (ActiveFolder != null)
            {
                await InitializeFolderAsync();
            }

            return;
        }

        if (propertyName is nameof(IPreferencesService.IsNewestThreadMailFirst)
            or nameof(IPreferencesService.MailListDateGroupingType))
        {
            RefreshMailListOptions();
            return;
        }

        if (propertyName == nameof(IPreferencesService.IsOtherInboxUnreadNoticeEnabled))
        {
            await RefreshOtherInboxUnreadCountAsync();
            return;
        }

        if (propertyName == nameof(IPreferencesService.AccountNicknamePosition))
        {
            UpdateAccountNicknamePositionForItems();
            return;
        }

        if (propertyName is nameof(IPreferencesService.UndoSendingDraftsIntervalInSeconds) or nameof(IPreferencesService.UndoDeletingMailsIntervalInSeconds))
        {
            OnPropertyChanged(nameof(UndoMailActionBarDismissInterval));
            return;
        }

        if (propertyName != nameof(IPreferencesService.IsShowEmptyJunkFolderEnabled))
            return;

        OnPropertyChanged(nameof(IsEmptyFolderButtonVisible));
        EmptyFolderCommand.NotifyCanExecuteChanged();
    }

    private void UpdateBarMessage(InfoBarMessageType severity, string title, string message)
    {
        BarSeverity = severity;
        BarTitle = title;
        BarMessage = message;

        IsBarOpen = true;
    }

    private async Task<bool> UpdateFolderPivotsAsync(
        IBaseFolderMenuItem folder,
        long expectedFolderChangeGeneration)
    {
        if (folder == null)
            return false;

        var isInSearchMode = false;
        bool? selectedFocus = null;
        await ExecuteUIThread(() =>
        {
            isInSearchMode = IsInSearchMode;
            // Focused/Other belongs to one inbox; a search across more folders must not filter by it.
            selectedFocus = isInSearchMode && SearchCriteria.Scope != MailSearchScope.CurrentFolder
                ? null
                : SelectedFolderPivot?.IsFocused;
        }).ConfigureAwait(false);

        var pivots = new List<FolderPivotViewModel>();
        if (isInSearchMode)
        {
            pivots.Add(new FolderPivotViewModel(Translator.SearchPivotName, selectedFocus));
        }
        else
        {
            if (folder is IMailCategoryMenuItem or IMergedMailCategoryMenuItem or ISnoozedMenuItem or VirtualFolderMenuItem)
            {
                pivots.Add(new FolderPivotViewModel(folder.FolderName, null));
            }
            // Merged folders don't support focused feature.
            else if (folder is IMergedAccountFolderMenuItem)
            {
                pivots.Add(new FolderPivotViewModel(folder.FolderName, null));
            }
            else if (folder is IFolderMenuItem singleFolderMenuItem)
            {
                var parentAccount = singleFolderMenuItem.ParentAccount;

                bool isFocusedInboxEnabled = await _accountService
                    .IsAccountFocusedEnabledAsync(parentAccount.Id)
                    .ConfigureAwait(false);
                if (expectedFolderChangeGeneration != Volatile.Read(ref folderChangeGeneration))
                    return false;

                bool isInboxFolder = folder.SpecialFolderType == SpecialFolderType.Inbox;

                // Folder supports Focused - Other
                if (isInboxFolder && isFocusedInboxEnabled)
                {
                    // Can be passed as empty string. Focused - Other will be used regardless.
                    var focusedItem = new FolderPivotViewModel(string.Empty, true);
                    var otherItem = new FolderPivotViewModel(string.Empty, false);

                    pivots.Add(focusedItem);
                    pivots.Add(otherItem);
                }
                else
                {
                    // If the account and folder doesn't support focused feature, just add itself.
                    pivots.Add(new FolderPivotViewModel(singleFolderMenuItem.FolderName, null));
                }
            }
        }

        if (pivots.Count == 0)
            pivots.Add(new FolderPivotViewModel(folder.FolderName, null));

        if (expectedFolderChangeGeneration != Volatile.Read(ref folderChangeGeneration))
            return false;

        var applied = false;
        await ExecuteUIThread(() =>
        {
            if (expectedFolderChangeGeneration != Volatile.Read(ref folderChangeGeneration))
                return;

            PivotFolders.Clear();
            foreach (var pivot in pivots)
            {
                PivotFolders.Add(pivot);
            }

            SelectedFolderPivot = pivots[0];
            lastRequestedPivot = SelectedFolderPivot;
            applied = true;
        });

        return applied;
    }

    private async Task RefreshOtherInboxUnreadCountAsync()
    {
        var requestVersion = Interlocked.Increment(ref otherInboxUnreadRequestVersion);
        var inboxFolder = ActiveFolder?.SpecialFolderType == SpecialFolderType.Inbox &&
                          PivotFolders.Any(pivot => pivot.IsFocused == false)
            ? ActiveFolder.HandlingFolders.OfType<MailItemFolder>().FirstOrDefault()
            : null;

        try
        {
            var unreadCount = PreferencesService.IsOtherInboxUnreadNoticeEnabled && inboxFolder != null
                ? await _folderService.GetFolderUnreadCountAsync(inboxFolder.Id, false).ConfigureAwait(false)
                : 0;

            await ExecuteUIThread(() =>
            {
                if (requestVersion == Volatile.Read(ref otherInboxUnreadRequestVersion))
                {
                    OtherInboxUnreadCount = unreadCount;
                }
            });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to refresh the Other inbox unread notice.");
        }
    }

    #region Commands

    public static IReadOnlyList<MailItemViewModel> GetRowMailItems(MailListRow row)
        => row.LeafItems.OfType<MailItemViewModel>().ToArray();

    /// <summary>
    /// The operation a swipe toward <paramref name="leading"/> runs on the row: the account's or app-wide swipe
    /// action, with flag and read state toggled against the row's mails and Archive turned into Unarchive in the
    /// archive folder. None when swipe actions are off or the row has no mail.
    /// </summary>
    public MailOperation ResolveSwipeOperation(MailListRow row, bool leading)
    {
        if (!PreferencesService.IsSwipeActionsEnabled) return MailOperation.None;

        var items = GetRowMailItems(row);
        if (items.Count == 0) return MailOperation.None;

        var swipe = MailActionResolver?.ResolveSwipeActions(row) ?? MailListActionPreferences.GetDefaultSwipeActions(PreferencesService);
        return (leading ? swipe.Right : swipe.Left) switch
        {
            MailOperation.SetFlag or MailOperation.ClearFlag => items.All(static item => item.IsFlagged) ? MailOperation.ClearFlag : MailOperation.SetFlag,
            MailOperation.MarkAsRead or MailOperation.MarkAsUnread => items.All(static item => item.IsRead) ? MailOperation.MarkAsUnread : MailOperation.MarkAsRead,
            MailOperation.Archive when IsArchiveSpecialFolder => MailOperation.UnArchive,
            var operation => operation
        };
    }

    public Task ExecuteSwipeAsync(MailListRow row, bool leading)
    {
        var operation = ResolveSwipeOperation(row, leading);
        if (operation == MailOperation.None) return Task.CompletedTask;

        return ExecuteMailOperationAsync(new MailOperationPreperationRequest(operation,
            GetRowMailItems(row).Select(static item => item.MailCopy)));
    }

    /// <summary>Shows a draft in the composer and any other mail in the reader.</summary>
    public bool OpenItem(MailItemViewModel item, NavigationTransitionType composeTransition = NavigationTransitionType.None)
    {
        ArgumentNullException.ThrowIfNull(item);

        return item.IsDraft
            ? NavigationService.Navigate(WinoPage.ComposePage, item, NavigationReferenceFrame.RenderingFrame, composeTransition)
            : NavigationService.Navigate(WinoPage.MailRenderingPage, item, NavigationReferenceFrame.RenderingFrame);
    }

    [RelayCommand]
    private Task ExecuteHoverAction(HoverActionCommandRequest request)
    {
        var operation = request.Action switch
        {
            HoverActionKind.Archive => MailOperation.Archive,
            HoverActionKind.Delete => MailOperation.SoftDelete,
            HoverActionKind.ToggleFlag => MailOperation.SetFlag,
            HoverActionKind.ToggleRead => MailOperation.MarkAsRead,
            HoverActionKind.MoveToJunk => MailOperation.MoveToJunk,
            _ => MailOperation.None,
        };

        if (operation == MailOperation.None)
        {
            return Task.CompletedTask;
        }

        var targetItems = request.Row.LeafItems
            .OfType<MailItemViewModel>()
            .ToArray();
        if (targetItems.Length == 0)
        {
            return Task.CompletedTask;
        }

        var operationRequest = targetItems.Length == 1
            ? new MailOperationPreperationRequest(
                operation,
                targetItems[0].MailCopy,
                toggleExecution: true)
            : new MailOperationPreperationRequest(
                operation,
                targetItems.Select(static item => item.MailCopy),
                toggleExecution: true);

        return ExecuteMailOperationAsync(operationRequest);
    }

    [RelayCommand]
    private async Task ExecuteTopBarAction(IMenuOperation menuItem)
    {
        if (menuItem is not MailOperationMenuItem mailOperationMenuItem || SelectedItemsCount == 0) return;

        await HandleMailOperation(mailOperationMenuItem.Operation, SelectedItems);
    }

    /// <summary>
    /// Executes the requested mail operation for currently selected items.
    /// </summary>
    /// <param name="operation">Action to execute for selected items.</param>
    [RelayCommand]
    private async Task ExecuteMailOperation(MailOperation mailOperation)
    {
        if (SelectedItemsCount == 0) return;

        await HandleMailOperation(mailOperation, SelectedItems);
    }

    [RelayCommand]
    private void RequestIdleDelete()
        => RequestIdleMailOperation(MailOperation.SoftDelete);

    [RelayCommand]
    private void RequestIdleFlag()
        => RequestIdleMailOperation(MailOperation.SetFlag);

    [RelayCommand]
    private void RequestIdleToggleRead()
        => RequestIdleMailOperation(MailOperation.MarkAsRead);

    [RelayCommand]
    private void RequestIdleMove()
        => RequestIdleMailOperation(MailOperation.Move);

    [RelayCommand]
    private void UnselectAll()
        => Messenger.Send(new ClearMailSelectionsRequested());

    private void RequestIdleMailOperation(MailOperation operation)
        => Messenger.Send(new MailOperationRequested(
            operation,
            MailOperationTriggerSource.Idle));

    private async Task HandleMailOperation(MailOperation mailOperation, IEnumerable<MailItemViewModel> mailItems)
    {
        var mailItemList = mailItems?.Where(a => a?.MailCopy != null).ToList() ?? [];
        if (mailItemList.Count == 0) return;

        if (IsDraftCreationOperation(mailOperation))
        {
            await CreateDraftFromMailAsync(mailItemList.FirstOrDefault(), mailOperation);
            return;
        }

        var package = new MailOperationPreperationRequest(mailOperation, mailItemList.Select(a => a.MailCopy));

        await ExecuteMailOperationAsync(package);
    }

    private static bool IsDraftCreationOperation(MailOperation operation)
        => operation is MailOperation.Reply or MailOperation.ReplyAll or MailOperation.Forward;

    /// <summary>
    /// Sends a new message to synchronize current folder.
    /// </summary>
    [RelayCommand]
    private void SyncFolder()
    {
        if (!CanSynchronize) return;

        if (ActiveFolder is VirtualFolderMenuItem virtualFolder)
        {
            _ = SyncVirtualFolderAsync(virtualFolder);
            return;
        }

        //_notificationBuilder.CreateNotificationsAsync(MailCollection.SelectedItems.Select(a => a.MailCopy));
        //return;

        // Only synchronize listed folders.

        // When doing linked inbox sync, we need to save the sync id to report progress back only once.
        // Otherwise, we will report progress for each folder and that's what we don't want.

        trackingSynchronizationId = Guid.NewGuid();
        completedTrackingSynchronizationCount = 0;
        expectedTrackingSynchronizationCount = ActiveFolder.HandlingFolders.Count();

        foreach (var folder in ActiveFolder.HandlingFolders)
        {
            var options = new MailSynchronizationOptions()
            {
                AccountId = folder.MailAccountId,
                Type = MailSynchronizationType.CustomFolders,
                SynchronizationFolderIds = [folder.Id],
                GroupedSynchronizationTrackingId = trackingSynchronizationId
            };

            Messenger.Send(new NewMailSynchronizationRequested(options));
        }
    }

    [RelayCommand]
    private async Task SelectedPivotChanged(FolderPivotViewModel pivot)
    {
        if (pivot == null || ReferenceEquals(lastRequestedPivot, pivot))
            return;

        lastRequestedPivot = pivot;
        await InitializeFolderAsync();
        await RefreshOtherInboxUnreadCountAsync();
    }

    [RelayCommand]
    private async Task SelectedSortingChanged(SortingOption option)
    {
        SelectedSortingOption = option;

        await InitializeFolderAsync();
    }

    [RelayCommand]
    private async Task SelectedFilterChanged(FilterOption option)
    {
        SelectedFilterOption = option;
        readWhileSelectedUniqueIds.Clear();
        ClearPrunedSiblings();

        await InitializeFolderAsync();
    }

    // A newer search supersedes a running one through the load generation, so a submit that
    // arrives while a slow search (semaphore wait, Graph download) is still running must not be dropped.
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task PerformSearchAsync()
    {
        IsOnlineSearchEnabled = false;
        AreSearchResultsOnline = false;
        HasNoOnlineSearchResult = false;
        OnPropertyChanged(nameof(HasNoOnlineSearchResult));
        IsInSearchMode = IsSearchRequested;
        ResetSmartSearch();

        if (IsInSearchMode)
        {
            IsOnlineSearchButtonVisible = false;
        }

        if (ActiveFolder != null &&
            await UpdateFolderPivotsAsync(ActiveFolder, Volatile.Read(ref folderChangeGeneration)))
        {
            await InitializeFolderAsync();
        }
    }

    [RelayCommand]
    private async Task EnableFolderSynchronizationAsync()
    {
        if (ActiveFolder == null || IsCategoryView) return;

        foreach (var folder in ActiveFolder.HandlingFolders)
        {
            await _folderService.ChangeFolderSynchronizationStateAsync(folder.Id, true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEmptyFolder))]
    private async Task EmptyFolderAsync()
    {
        if (!IsJunkFolder || ActiveFolder == null) return;

        foreach (var folder in ActiveFolder.HandlingFolders.OfType<MailItemFolder>())
        {
            var folderPrepRequest = new FolderOperationPreperationRequest(FolderOperation.Empty, folder);
            await _requestCoordinator.ExecuteFolderOperationAsync(folderPrepRequest);
        }
    }

    private bool CanEmptyFolder() => IsEmptyFolderButtonVisible && !IsAccountSynchronizerInSynchronization;

    [RelayCommand(CanExecute = nameof(CanLoadMoreItems))]
    private async Task LoadMoreItemsAsync()
    {
        MailListLoadContext context;
        MailFetchCursor cursor;
        lock (mailLoadSync)
        {
            if (IsInitializingFolder ||
                IsOnlineSearchEnabled ||
                FinishedLoading ||
                isLoadingMore ||
                mailLoadCancellationTokenSource.IsCancellationRequested ||
                ActiveFolder == null ||
                SelectedFolderPivot == null ||
                SelectedFilterOption == null ||
                SelectedSortingOption == null)
            {
                return;
            }

            isLoadingMore = true;
            cursor = nextMailCursor;
            var handlingFolders = (IsSearchRequested && SearchHandlingFolders.Count > 0 && !IsVirtualFolderView
                    ? SearchHandlingFolders
                    : ActiveFolder.HandlingFolders)
                .Where(folder => folder != null)
                .GroupBy(folder => folder.Id)
                .Select(group => group.First())
                .ToList();
            IReadOnlyList<Guid> categoryIds = ActiveFolder switch
            {
                IMailCategoryMenuItem singleCategory => [singleCategory.MailCategory.Id],
                IMergedMailCategoryMenuItem mergedCategory => mergedCategory.Categories.Select(category => category.Id).ToList(),
                _ => []
            };
            context = new(
                mailLoadGeneration,
                ActiveFolder,
                SelectedFolderPivot,
                SelectedFilterOption,
                SelectedSortingOption,
                SearchQuery ?? string.Empty,
                SearchCriteria,
                IsInSearchMode,
                IsOnlineSearchEnabled,
                handlingFolders,
                categoryIds,
                mailLoadCancellationTokenSource.Token);
        }

        var acquired = false;
        try
        {
            await ExecuteUIThread(() => IsInitializingFolder = true);
            await listManipulationSemepahore.WaitAsync(context.CancellationToken).ConfigureAwait(false);
            acquired = true;
            context.CancellationToken.ThrowIfCancellationRequested();

            var options = CreateInitializationOptions(
                context,
                context.IsSearchMode ? context.Query : string.Empty,
                CreateExistingIdSet());
            var page = SkipsKeywordSearch(context.IsSearchMode ? context.Query : string.Empty, context.SearchCriteria)
                ? EmptyMailFetchPage
                : await _mailService
                    .FetchMailPageAsync(options, cursor, context.CancellationToken)
                    .ConfigureAwait(false);
            var viewModels = await PrepareMailViewModelsAsync(
                page.Items,
                context.HandlingFolders,
                context.CancellationToken).ConfigureAwait(false);
            var pendingOperationUniqueIds = await GetPendingOperationUniqueIdsForActiveFolderAccountsAsync(
                context.HandlingFolders,
                context.CancellationToken).ConfigureAwait(false);
            ApplyPendingOperationBusyStates(viewModels, pendingOperationUniqueIds);
            if (!IsCurrentMailLoad(context))
                return;

            await MailCollection.AddRangeAsync(
                viewModels,
                clearIdCache: false,
                shouldApply: () => IsCurrentMailLoad(context),
                isPreferred: MatchesActiveListSeed);
            if (!IsCurrentMailLoad(context))
                return;

            lock (mailLoadSync)
            {
                if (IsCurrentMailLoad(context))
                {
                    nextMailCursor = page.NextCursor;
                }
            }

            await ExecuteUIThread(() =>
            {
                if (IsCurrentMailLoad(context))
                {
                    FinishedLoading = !page.HasMore;
                }
            });
        }
        catch (OperationCanceledException)
        {
            // A newer folder/filter request owns the list now.
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load the next mail page.");
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }

            lock (mailLoadSync)
            {
                if (context.Generation == mailLoadGeneration)
                {
                    isLoadingMore = false;
                }
            }

            if (context.Generation == Volatile.Read(ref mailLoadGeneration))
            {
                await ExecuteUIThread(() =>
                {
                    if (IsCurrentMailLoad(context))
                    {
                        IsInitializingFolder = false;
                    }
                });
            }
        }
    }

    #endregion

    public Task<WinoRequestDelegationResult> ExecuteMailOperationAsync(MailOperationPreperationRequest package)
        => _requestCoordinator.ExecuteMailOperationAsync(ScopeConversationTargets(package));

    private static bool IsFolderScopedConversationOperation(MailOperation operation)
        => operation is MailOperation.SoftDelete
            or MailOperation.HardDelete
            or MailOperation.Archive
            or MailOperation.UnArchive
            or MailOperation.Move
            or MailOperation.MoveToJunk
            or MailOperation.MarkAsNotJunk
            or MailOperation.MoveToFocused
            or MailOperation.MoveToOther;

    private MailOperationPreperationRequest ScopeConversationTargets(MailOperationPreperationRequest package)
    {
        if (package?.MailItems == null || !IsFolderScopedConversationOperation(package.Action))
            return package;

        var mails = package.MailItems.Where(static mail => mail != null).ToList();
        var excludedIds = GetConversationMailIdsOutsideScope(mails.Select(static mail => mail.UniqueId));
        if (excludedIds.Count == 0) return package;

        return package with { MailItems = mails.Where(mail => !excludedIds.Contains(mail.UniqueId)).ToList() };
    }

    /// <summary>
    /// The mails an action of <paramref name="operation"/> on <paramref name="mails"/> really changes: deleting or
    /// moving a whole conversation leaves out the mails it shows from outside the viewed folder. Heads that build
    /// their own payload, such as a drag, use this to match what the list's own actions do.
    /// </summary>
    public List<MailItemViewModel> GetOperationTargets(MailOperation operation, IEnumerable<MailItemViewModel> mails)
    {
        var items = mails?.Where(static item => item != null).ToList() ?? [];
        if (!IsFolderScopedConversationOperation(operation)) return items;

        var excludedIds = GetConversationMailIdsOutsideScope(items.Select(static item => item.UniqueId));
        return excludedIds.Count == 0 ? items : items.Where(item => !excludedIds.Contains(item.UniqueId)).ToList();
    }

    // A conversation is acted on as a whole when the request holds every listed mail of it: selecting its head,
    // swiping or hovering it, or selecting all. Its mails outside the viewed folder (Sent, Trash, another folder)
    // are then left alone (#1247). Mails picked one by one inside an expanded conversation are acted on as picked.
    private HashSet<Guid> GetConversationMailIdsOutsideScope(IEnumerable<Guid> requestedMailIds)
    {
        var excludedIds = new HashSet<Guid>();
        if (!CanPruneThreadsWithoutActiveSeed()) return excludedIds;

        var requestedIds = requestedMailIds.ToHashSet();
        if (requestedIds.Count < 2) return excludedIds;

        var conversations = MailCollection.GetItemsSnapshot()
            .Where(static item => !string.IsNullOrWhiteSpace(item.ThreadKey))
            .GroupBy(static item => item.ThreadKey, StringComparer.Ordinal);

        foreach (var conversation in conversations)
        {
            var listed = conversation.ToArray();
            if (listed.Length < 2 || !listed.All(item => requestedIds.Contains(item.UniqueId)))
                continue;

            var outOfScope = listed.Where(item => !IsMailInActiveScope(item)).ToArray();

            // With none of its mails in scope the scope cannot tell this conversation apart; act on all of it as before.
            if (outOfScope.Length == listed.Length)
                continue;

            excludedIds.UnionWith(outOfScope.Select(static item => item.UniqueId));
        }

        return excludedIds;
    }

    [RelayCommand]
    private async Task UndoLatestQueuedActionAsync()
    {
        var accountIds = CurrentVisibleUndoMailActionPack?.AccountIds
            .Where(accountId => accountId != Guid.Empty)
            .Distinct()
            .ToList();

        if (accountIds == null || accountIds.Count == 0)
        {
            accountIds = ActiveFolder?.HandlingFolders
                .Select(folder => folder.MailAccountId)
                .Where(accountId => accountId != Guid.Empty)
                .Distinct()
                .ToList() ?? [];
        }

        foreach (var accountId in accountIds)
        {
            await _synchronizationManager.UndoLatestQueuedAction(accountId);
        }

        await ExecuteUIThread(() =>
        {
            IsUndoMailActionBarOpen = false;
            CurrentVisibleUndoMailActionPack = null;
        });
    }

    public override async Task KeyboardShortcutHook(KeyboardShortcutTriggerDetails args)
    {
        if (args.Handled || args.Mode != WinoApplicationMode.Mail)
            return;

        var targetItems = GetShortcutTargetItems(args).ToList();

        switch (args.Action)
        {
            case KeyboardShortcutAction.ToggleReadUnread:
                if (!targetItems.Any()) return;
                var willMarkRead = targetItems.Any(item => !item.MailCopy.IsRead);
                AnnounceShortcutResult(
                    await ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.MarkAsRead, targetItems.Select(x => x.MailCopy), true)),
                    willMarkRead ? MailOperation.MarkAsRead : MailOperation.MarkAsUnread);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.ToggleFlag:
                if (!targetItems.Any()) return;
                var willFlag = targetItems.Any(item => !item.MailCopy.IsFlagged);
                AnnounceShortcutResult(
                    await ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.SetFlag, targetItems.Select(x => x.MailCopy), true)),
                    willFlag ? MailOperation.SetFlag : MailOperation.ClearFlag);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.ToggleArchive:
                if (!targetItems.Any()) return;
                var willArchive = !IsArchiveSpecialFolder;
                AnnounceShortcutResult(
                    await ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.Archive, targetItems.Select(x => x.MailCopy), true)),
                    willArchive ? MailOperation.Archive : MailOperation.UnArchive);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.Delete:
                if (!targetItems.Any()) return;
                AnnounceShortcutResult(
                    await ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.SoftDelete, targetItems.Select(x => x.MailCopy))),
                    MailOperation.SoftDelete);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.Move:
                if (!targetItems.Any()) return;
                AnnounceShortcutResult(
                    await ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.Move, targetItems.Select(x => x.MailCopy))),
                    MailOperation.Move);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.Reply:
                await CreateDraftForShortcutTargetAsync(DraftCreationReason.Reply, targetItems);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.ReplyAll:
                await CreateDraftForShortcutTargetAsync(DraftCreationReason.ReplyAll, targetItems);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.Forward:
                await CreateDraftForShortcutTargetAsync(DraftCreationReason.Forward, targetItems);
                args.Handled = true;
                break;
            case KeyboardShortcutAction.CreateTaskFromMail:
                if (!targetItems.Any()) return;
                await ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.CreateTask, targetItems.Take(1).Select(x => x.MailCopy)));
                args.Handled = true;
                break;
        }
    }

    private IEnumerable<MailItemViewModel> GetShortcutTargetItems(KeyboardShortcutTriggerDetails args)
    {
        // A row that has keyboard focus outside the selection is what the user is acting on.
        if (args.FocusedItemIds is { Count: > 0 } focusedIds)
        {
            var focusedItems = focusedIds
                .Select(MailCollection.Find)
                .Where(item => item != null)
                .ToList();

            if (focusedItems.Count > 0)
                return focusedItems;
        }

        if (SelectedItemsCount > 0)
            return SelectedItems;

        if (_activeMailItem != null)
            return new[] { _activeMailItem };

        return Array.Empty<MailItemViewModel>();
    }

    private Task CreateDraftForShortcutTargetAsync(DraftCreationReason reason, IReadOnlyList<MailItemViewModel> targetItems)
        => CreateDraftFromMailAsync(targetItems.FirstOrDefault(), reason);

    /// <summary>"Announce results" for a mail action started from the keyboard; nothing when it was cancelled or failed.</summary>
    private void AnnounceShortcutResult(WinoRequestDelegationResult result, MailOperation operation)
    {
        if (result is { IsSuccess: true, QueuedCount: > 0 })
            _accessibilityAnnouncements?.Announce(AccessibilityAnnouncements.GetMailOperationResult(operation));
    }

    public Task CreateDraftFromMailAsync(MailItemViewModel targetMail, MailOperation operation)
    {
        var reason = operation switch
        {
            MailOperation.Reply => DraftCreationReason.Reply,
            MailOperation.ReplyAll => DraftCreationReason.ReplyAll,
            MailOperation.Forward => DraftCreationReason.Forward,
            _ => DraftCreationReason.Empty
        };

        return CreateDraftFromMailAsync(targetMail, reason);
    }

    private async Task CreateDraftFromMailAsync(MailItemViewModel targetMail, DraftCreationReason reason)
    {
        if (reason == DraftCreationReason.Empty)
            return;

        if (targetMail?.MailCopy == null || targetMail.MailCopy.FileId == Guid.Empty)
            return;

        // Providers that synchronize without MIME download it when a message opens; a reply from the list may come first.
        var accountId = targetMail.MailCopy.AssignedAccount.Id;
        if (!await _mimeFileService.IsMimeExistAsync(accountId, targetMail.MailCopy.FileId) &&
            await _synchronizationManager.DownloadMimeMessageAsync(targetMail.MailCopy, accountId) == null)
        {
            _mailDialogService.InfoBarMessage(Translator.Info_ComposerMissingMIMETitle, Translator.Info_ComposerMissingMIMEMessage, InfoBarMessageType.Error);
            return;
        }

        var mimeInformation = await _mimeFileService.GetMimeMessageInformationAsync(targetMail.MailCopy.FileId, targetMail.MailCopy.AssignedAccount.Id);
        if (mimeInformation?.MimeMessage == null)
            return;

        var draftOptions = new DraftCreationOptions
        {
            Reason = reason,
            OpensInComposer = true,
            ReferencedMessage = new ReferencedMessage
            {
                MimeMessage = mimeInformation.MimeMessage,
                MailCopy = targetMail.MailCopy
            }
        };

        try
        {
            var (draftMailCopy, draftBase64MimeMessage) = await _mailService.CreateDraftAsync(targetMail.MailCopy.AssignedAccount.Id, draftOptions).ConfigureAwait(false);
            var draftPreparationRequest = new DraftPreparationRequest(targetMail.MailCopy.AssignedAccount, draftMailCopy, draftBase64MimeMessage, draftOptions.Reason, targetMail.MailCopy);
            await _winoRequestDelegator.ExecuteAsync(draftPreparationRequest);
        }
        catch (AppLockedException ex)
        {
            ShowLockedMessage(ex.Message);
        }
        catch (MimePersistenceException ex)
        {
            _mailDialogService.InfoBarMessage(Translator.Info_DraftCreationFailed, ex.Message, InfoBarMessageType.Error);
        }
        catch (UnavailableSpecialFolderException ex)
        {
            _mailDialogService.InfoBarMessage(
                Translator.Info_MissingFolderTitle,
                string.Format(Translator.Info_MissingFolderMessage, ex.SpecialFolderType),
                InfoBarMessageType.Warning,
                Translator.SettingConfigureSpecialFolders_Button,
                () => _mailDialogService.HandleSystemFolderConfigurationDialogAsync(ex.AccountId, _folderService));
        }
    }

    public IEnumerable<MailOperationMenuItem> GetAvailableMailActions(IEnumerable<MailItemViewModel> contextMailItems)
        => _contextMenuItemService.GetMailItemContextMenuActions(contextMailItems.Select(a => a.MailCopy));

    public async Task RetryDraftUploadAsync(MailItemViewModel draftItem)
    {
        try
        {
            await _draftSyncRetryService.RetryNowAsync(draftItem?.MailCopy);
        }
        catch (Exception ex)
        {
            _mailDialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    // A per-minute compare instead of a timer due at midnight also catches resume from sleep
    // and time-zone changes.
    private void StartDayChangeWatch()
    {
        StopDayChangeWatch();

        var cancellationTokenSource = new CancellationTokenSource();
        _dayChangeWatchCancellationTokenSource = cancellationTokenSource;
        _ = WatchDayChangeAsync(cancellationTokenSource.Token);
    }

    private void StopDayChangeWatch()
    {
        _dayChangeWatchCancellationTokenSource?.Cancel();
        _dayChangeWatchCancellationTokenSource?.Dispose();
        _dayChangeWatchCancellationTokenSource = null;
    }

    private async Task WatchDayChangeAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (MailListOptions.ReferenceDate == DateTime.Today)
                {
                    continue;
                }

                await ExecuteUIThread(() =>
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        RefreshMailListOptions();
                    }
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void RefreshMailListOptions()
    {
        var sortByName = SelectedSortingOption?.Type == SortingOptionType.Sender;
        if (IsRankedSearch)
        {
            // Advanced Search results arrive best first; the list keeps that order and shows no date or pin groups.
            MailListOptions = new MailListProjectionOptions
            {
                SortMode = MailListSortMode.None,
                GroupMode = MailListGroupMode.None,
                IsThreadingEnabled = PreferencesService.IsThreadingEnabled && !_isSmartListProjection,
                ThreadMessageOrder = PreferencesService.IsNewestThreadMailFirst
                    ? ThreadMessageOrder.NewestFirst
                    : ThreadMessageOrder.OldestFirst,
                IsPinnedFirst = false,
            };
            return;
        }

        MailListOptions = new MailListProjectionOptions
        {
            SortMode = sortByName ? MailListSortMode.Name : MailListSortMode.Date,
            GroupMode = !PreferencesService.IsMailListGroupHeadersEnabled
                ? MailListGroupMode.None
                : sortByName
                    ? MailListGroupMode.Name
                    : PreferencesService.MailListDateGroupingType == MailListDateGroupingType.DayGroups
                        ? MailListGroupMode.DayGroups
                        : MailListGroupMode.Date,
            ReferenceDate = DateTime.Today,
            IsThreadingEnabled = PreferencesService.IsThreadingEnabled,
            ThreadMessageOrder = PreferencesService.IsNewestThreadMailFirst
                ? ThreadMessageOrder.NewestFirst
                : ThreadMessageOrder.OldestFirst,
            IsPinnedFirst = true,
            IsFlaggedFirst = SelectedSortingOption?.Type == SortingOptionType.Flagged,
        };
    }

    public async Task<(IReadOnlyList<MailCategory> Categories, IReadOnlyCollection<Guid> AssignedCategoryIds)> GetAvailableCategoriesAsync(IEnumerable<MailItemViewModel> targetItems)
    {
        var targetList = targetItems?.Where(a => a?.MailCopy?.AssignedAccount != null).ToList() ?? [];
        if (targetList.Count == 0)
            return ([], []);

        var accountIds = targetList.Select(a => a.MailCopy.AssignedAccount.Id).Distinct().ToList();
        if (accountIds.Count != 1)
            return ([], []);

        var accountId = accountIds[0];
        var uniqueIds = targetList.Select(a => a.MailCopy.UniqueId).Distinct().ToList();

        var categories = await _mailCategoryService.GetCategoriesAsync(accountId).ConfigureAwait(false);
        var assignedCategoryIds = await _mailCategoryService.GetAssignedCategoryIdsForAllAsync(uniqueIds).ConfigureAwait(false);

        return (categories, assignedCategoryIds);
    }

    public async Task ToggleCategoryAssignmentAsync(MailCategory category, IEnumerable<MailItemViewModel> targetItems, bool isAssignedToAll)
    {
        var targetList = targetItems?.Where(a => a?.MailCopy?.AssignedAccount != null).ToList() ?? [];
        if (category == null || targetList.Count == 0)
            return;

        var accountIds = targetList.Select(a => a.MailCopy.AssignedAccount.Id).Distinct().ToList();
        if (accountIds.Count != 1)
            return;

        var accountId = accountIds[0];
        var uniqueIds = targetList.Select(a => a.MailCopy.UniqueId).Distinct().ToList();

        // The assignment is stored before its request is queued, so the lock is checked before anything is stored.
        if (_appLockService?.AreActionsRefused == true)
        {
            ShowLockedMessage(Translator.AppLock_ActionDenied);
            return;
        }

        if (isAssignedToAll)
        {
            await _mailCategoryService.UnassignCategoryAsync(category.Id, uniqueIds).ConfigureAwait(false);
        }
        else
        {
            await _mailCategoryService.AssignCategoryAsync(category.Id, uniqueIds).ConfigureAwait(false);
        }

        await ApplyCategoryAssignmentToVisibleItemsAsync(category, targetList, isAssignedToAll).ConfigureAwait(false);

        if (targetList.First().MailCopy.AssignedAccount is not { } assignedAccount || !_providers.GetTraits(assignedAccount).SynchronizesCategoryAssignments)
            return;

        var requests = new List<IRequestBase>();
        foreach (var mailItem in targetList.Select(a => a.MailCopy).GroupBy(a => a.UniqueId).Select(group => group.First()))
        {
            var categoryNames = await _mailCategoryService.GetCategoryNamesForMailAsync(mailItem.UniqueId).ConfigureAwait(false);
            requests.Add(new MailCategoryAssignmentRequest(mailItem, category.Id, category.Name, categoryNames, !isAssignedToAll));
        }

        try
        {
            await _winoRequestDelegator.ExecuteAsync(accountId, requests).ConfigureAwait(false);
        }
        catch (AppLockedException ex)
        {
            ShowLockedMessage(ex.Message);
        }
    }

    private void ShowLockedMessage(string message)
        => _mailDialogService.InfoBarMessage(Translator.AppLock_LockedTitle, message, InfoBarMessageType.Warning);

    private async Task ApplyCategoryAssignmentToVisibleItemsAsync(
        MailCategory category,
        IReadOnlyList<MailItemViewModel> targetItems,
        bool wasAssignedToAll)
    {
        if (category == null || targetItems == null || targetItems.Count == 0)
            return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync().ConfigureAwait(false);
            acquired = true;

            await ExecuteUIThread(() =>
            {
                foreach (var targetItem in targetItems.GroupBy(a => a.UniqueId).Select(a => a.First()))
                {
                    if (targetItem?.MailCopy == null)
                        continue;

                    if (TryGetUpdatedCategories(targetItem.Categories, category, wasAssignedToAll, out var updatedCategories))
                    {
                        targetItem.UpdateCategories(updatedCategories);
                    }
                }
            });

            if (IsCategoryView && wasAssignedToAll)
            {
                await RemoveItemsWithoutActiveSeedAsync(targetItems.Select(item => item.UniqueId));
                await ExecuteUIThread(NotifyItemFoundState);
            }
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    private static bool TryGetUpdatedCategories(IReadOnlyList<MailCategory> currentCategories,
                                                MailCategory category,
                                                bool wasAssignedToAll,
                                                out IReadOnlyList<MailCategory> updatedCategories)
    {
        currentCategories ??= [];

        if (wasAssignedToAll)
        {
            if (!currentCategories.Any(a => a?.Id == category.Id))
            {
                updatedCategories = currentCategories;
                return false;
            }

            updatedCategories = currentCategories
                .Where(a => a?.Id != category.Id)
                .ToList();
            return true;
        }

        if (currentCategories.Any(a => a?.Id == category.Id))
        {
            updatedCategories = currentCategories;
            return false;
        }

        updatedCategories = currentCategories
            .Where(a => a != null)
            .Append(category)
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return true;
    }

    public Task ChangePinnedStatusAsync(IEnumerable<MailItemViewModel> targetItems, bool isPinned)
    {
        var uniqueIds = targetItems?
            .Where(a => a?.MailCopy != null)
            .Select(a => a.MailCopy.UniqueId)
            .Distinct()
            .ToList() ?? [];

        return _mailService.ChangePinnedStatusAsync(uniqueIds, isPinned);
    }

    private bool ShouldPreventItemAdd(MailCopy mailItem)
    {
        if (mailItem == null || SelectedFilterOption == null)
            return true;

        bool condition = mailItem.IsRead
                           && SelectedFilterOption.Type == FilterOptionType.Unread
                           || !mailItem.IsFlagged
                           && SelectedFilterOption.Type == FilterOptionType.Flagged
                           || !mailItem.HasAttachments
                           && SelectedFilterOption.Type == FilterOptionType.Files;

        return condition;
    }

    private static bool IsDraftOrSentFolder(MailCopy mailItem)
        => mailItem?.AssignedFolder?.RoleInMailbox is SpecialFolderType.Draft or SpecialFolderType.Sent;

    private bool IsActiveDraftFolder()
        => ActiveFolderRole == SpecialFolderType.Draft;

    private bool IsInActiveFolder(MailCopy mailItem)
        => !IsCategoryView && mailItem?.AssignedFolder != null && ActiveFolder?.HandlingFolders?.Any(a => a.Id == mailItem.AssignedFolder.Id) == true;

    private bool BelongsToActiveFolder(MailCopy mailItem)
        => IsInActiveFolder(mailItem) && MatchesSnoozeView(mailItem);

    // A conversation is listed for the mails it has in the viewed folder. Mails from other folders
    // join it only while one of those is still listed (#1064).
    private bool ShouldIncludeByThread(MailCopy mailItem)
        => !IsSmartSearch
           && PreferencesService.IsThreadingEnabled
           && !string.IsNullOrEmpty(mailItem?.ThreadId)
           && ThreadIdExistsInCollection(mailItem)
           && (!CanPruneThreadsWithoutActiveSeed() ||
               ThreadKeyHasMailInActiveScope(MailConversationIdentity.ThreadKey(mailItem)));

    private bool ShouldIncludeAddedMailInCurrentList(MailCopy addedMail)
    {
        if (addedMail == null || ActiveFolder == null || addedMail.AssignedFolder == null)
            return false;

        if (ShouldIncludeByThread(addedMail))
            return true;

        if (MatchesActiveFolderOrCategory(addedMail))
            return true;

        // Draft-specific visibility: include drafts while viewing Drafts.
        if (addedMail.IsDraft && IsActiveDraftFolder())
            return true;

        return false;
    }

    private bool MatchesActiveFolderOrCategory(MailCopy mail)
    {
        if (mail == null || ActiveFolder == null)
            return false;

        return IsCategoryView ? MatchesActiveCategory(mail) : BelongsToActiveFolder(mail);
    }

    private bool MatchesActiveCategory(MailCopy mail)
    {
        IReadOnlySet<Guid> activeCategoryIds = ActiveFolder switch
        {
            IMailCategoryMenuItem singleCategory => new HashSet<Guid> { singleCategory.MailCategory.Id },
            IMergedMailCategoryMenuItem mergedCategory => mergedCategory.Categories
                .Select(category => category.Id)
                .ToHashSet(),
            _ => new HashSet<Guid>()
        };

        return mail.Categories?.Any(category => activeCategoryIds.Contains(category.Id)) == true;
    }

    private bool ShouldExcludeAddedMailByFocusedPivot(MailCopy addedMail)
    {
        // Conversations already shown in the list should receive their new/restored children
        // even when the child mail belongs to the other focused inbox pivot.
        if (ShouldIncludeByThread(addedMail))
            return false;

        return SelectedFolderPivot?.IsFocused is bool isFocused && addedMail.IsFocused != isFocused;
    }

    private bool IsMailMatchingLocalSearch(MailCopy mailItem)
    {
        if (!IsInSearchMode) return true;

        var criteria = SearchCriteria;
        if (!MailSearchFilterMatcher.Matches(
                mailItem,
                criteria.Sender,
                criteria.Subject,
                criteria.ReceivedAfterUtc,
                criteria.ReceivedBeforeUtc,
                criteria.ReadStatus,
                criteria.HasAttachments,
                criteria.IsFlagged,
                !string.IsNullOrWhiteSpace(criteria.AttachmentFileName)))
            return false;

        if (string.IsNullOrWhiteSpace(SearchQuery)) return true;

        if (MatchesAdvancedSearch(mailItem, SearchQuery) is { } advancedMatch)
            return advancedMatch;

        var query = SearchQuery.Trim();

        return (!string.IsNullOrEmpty(mailItem.Subject) && mailItem.Subject.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(mailItem.PreviewText) && mailItem.PreviewText.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(mailItem.FromName) && mailItem.FromName.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(mailItem.FromAddress) && mailItem.FromAddress.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    // The folder part of the active list scope. Snooze, pivot and search do not move a mail to another folder.
    private bool IsInViewedFolder(MailCopy mail)
    {
        if (mail == null || ActiveFolder == null)
            return false;

        return (IsCategoryView ? MatchesActiveCategory(mail) : IsInActiveFolder(mail)) ||
               (mail.IsDraft && IsActiveDraftFolder());
    }

    private void ApplyViewedFolderScope(MailItemViewModel item)
    {
        if (item?.MailCopy == null)
            return;

        // A virtual folder over several folders names each row's real folder, in the account chip of every row.
        var spansSeveralFolders = ActiveFolder is VirtualFolderMenuItem { SpansSeveralFolders: true };
        item.VirtualFolderLabel = spansSeveralFolders
            ? MailRowPresentation.FolderLabel(item.MailCopy.AssignedFolder)
            : string.Empty;
        item.OutsideViewedFolderName = spansSeveralFolders
            ? item.VirtualFolderLabel
            : ActiveFolder == null || IsInViewedFolder(item.MailCopy)
                ? string.Empty
                : MailRowPresentation.FolderLabel(item.MailCopy.AssignedFolder);
    }

    private bool MatchesActiveListScope(MailCopy mail)
    {
        if (mail == null || ActiveFolder == null || SelectedFolderPivot == null)
            return false;

        // The mails of an answer stay listed whatever happens to them, and no other mail joins them.
        if (IsSmartSearch)
            return IsInSmartListing(mail);

        var folderMatch = MatchesActiveFolderOrCategory(mail) ||
                          (mail.IsDraft && IsActiveDraftFolder());
        if (!folderMatch)
            return false;

        if (SelectedFolderPivot.IsFocused is bool isFocused && mail.IsFocused != isFocused)
            return false;

        return !IsInSearchMode ||
               (!IsOnlineSearchEnabled &&
                !AreSearchResultsOnline &&
               IsMailMatchingLocalSearch(mail));
    }

    private bool MatchesActiveListSeed(MailCopy mail)
        => MatchesActiveListScope(mail) && !ShouldPreventItemAdd(mail);

    private bool IsUnreadOnlyList()
        => SelectedFilterOption?.Type == FilterOptionType.Unread ||
           ActiveFolder?.SpecialFolderType == SpecialFolderType.Unread;

    // A removed row hands the selection to the next one. When selecting marks mail as read, that row
    // would be read and removed too and the whole Unread list would cascade away (#1232).
    private bool RemovesReadMailsFromUnreadList()
        => PreferencesService.MarkAsPreference == MailMarkAsOption.DontMark;

    private bool ShouldRetainAfterActiveFilterMutation(MailItemViewModel item, MailCopyChangeFlags changedProperties)
    {
        var mail = item.MailCopy;

        if (!MatchesActiveListScope(mail))
            return false;

        if (IsSmartSearch)
            return true;

        var removesReadMails = RemovesReadMailsFromUnreadList();

        if (!removesReadMails)
        {
            if (changedProperties.HasFlag(MailCopyChangeFlags.IsRead) &&
                mail.IsRead &&
                IsUnreadOnlyList() &&
                (item.IsSelected || ReferenceEquals(item, _activeMailItem)))
            {
                readWhileSelectedUniqueIds.Add(item.UniqueId);
            }

            if (readWhileSelectedUniqueIds.Contains(item.UniqueId))
                return true;
        }

        return ShouldRetainFilterMutation(
            SelectedFilterOption?.Type ?? FilterOptionType.All,
            changedProperties,
            mail.IsRead,
            mail.IsFlagged,
            removesReadMails);
    }

    internal static bool ShouldRetainFilterMutation(
        FilterOptionType filterType,
        MailCopyChangeFlags changedProperties,
        bool isRead,
        bool isFlagged,
        bool removesReadMails)
        => filterType switch
        {
            FilterOptionType.Unread =>
                !removesReadMails && changedProperties.HasFlag(MailCopyChangeFlags.IsRead) && isRead,
            FilterOptionType.Flagged =>
                changedProperties.HasFlag(MailCopyChangeFlags.IsFlagged) && !isFlagged,
            _ => false
        };

    private bool ShouldIncludeLiveMail(MailCopy mail)
    {
        if (IsSmartSearch)
            return IsInSmartListing(mail);

        // Filters select conversations; replies already belonging to them stay visible.
        if (ShouldIncludeByThread(mail))
            return true;

        if (!ShouldIncludeAddedMailInCurrentList(mail) ||
            !MatchesActiveVirtualFolder(mail) ||
            ShouldPreventItemAdd(mail) ||
            ShouldExcludeAddedMailByFocusedPivot(mail))
        {
            return false;
        }

        if (!IsInSearchMode)
            return true;

        return !IsOnlineSearchEnabled &&
               !AreSearchResultsOnline &&
               IsMailMatchingLocalSearch(mail);
    }

    // A mail retained after reading and a draft being composed are not filter seeds, but they
    // anchor their conversation: dropping the thread would remove the retained mail and close
    // the composer that is editing the draft.
    private bool ThreadHasActiveSeed(MailItemViewModel anchor) =>
        !string.IsNullOrWhiteSpace(anchor.ThreadKey) &&
        ((IEnumerable<MailItemViewModel>)MailCollection.Items).Any(item =>
            string.Equals(item.ThreadKey, anchor.ThreadKey, StringComparison.Ordinal) &&
            (MatchesActiveListSeed(item.MailCopy) ||
             item.IsDraft ||
             readWhileSelectedUniqueIds.Contains(item.UniqueId)));

    // Unlike ThreadHasActiveSeed this ignores the filter: a mail kept after it stopped matching
    // the filter still holds its conversation in the folder.
    private bool ThreadKeyHasMailInActiveScope(string threadKey) =>
        !string.IsNullOrWhiteSpace(threadKey) &&
        ((IEnumerable<MailItemViewModel>)MailCollection.Items).Any(item =>
            string.Equals(item.ThreadKey, threadKey, StringComparison.Ordinal) &&
            IsMailInActiveScope(item));

    private bool IsMailInActiveScope(MailItemViewModel item)
        => MatchesActiveListScope(item.MailCopy) ||
           item.IsDraft ||
           readWhileSelectedUniqueIds.Contains(item.UniqueId);

    // Online search results do not come from the viewed folder, so no listed mail is in scope there.
    private bool CanPruneThreadsWithoutActiveSeed()
        => PreferencesService.IsThreadingEnabled &&
           ActiveFolder != null &&
           SelectedFolderPivot != null &&
           !IsSmartSearch &&
           !(IsInSearchMode && (IsOnlineSearchEnabled || AreSearchResultsOnline));

    /// <summary>
    /// Removes the conversations of <paramref name="removedMails"/> that have no mail left in the
    /// viewed folder, so a thread does not stay listed with only its Sent or Trash copies.
    /// </summary>
    private async Task PruneThreadsWithoutActiveSeedAsync(IEnumerable<MailCopy> removedMails, EntityUpdateSource source)
    {
        if (!CanPruneThreadsWithoutActiveSeed())
            return;

        var idsToRemove = new HashSet<Guid>();

        foreach (var thread in removedMails
                     .Where(mail => mail != null && !string.IsNullOrWhiteSpace(mail.ThreadId))
                     .GroupBy(MailConversationIdentity.ThreadKey, StringComparer.Ordinal))
        {
            var threadKey = thread.Key;
            if (string.IsNullOrWhiteSpace(threadKey) ||
                !MailCollection.ContainsThreadKey(threadKey) ||
                ThreadKeyHasMailInActiveScope(threadKey))
            {
                continue;
            }

            var siblings = ((IEnumerable<MailItemViewModel>)MailCollection.Items)
                .Where(item => string.Equals(item.ThreadKey, threadKey, StringComparison.Ordinal))
                .ToArray();
            if (siblings.Length == 0)
                continue;

            idsToRemove.UnionWith(siblings.Select(static item => item.UniqueId));

            if (source == EntityUpdateSource.ClientUpdated)
            {
                var siblingCopies = siblings.Select(static item => item.MailCopy).ToArray();
                lock (prunedSiblingsByRemovedId)
                {
                    foreach (var removedMail in thread)
                    {
                        prunedSiblingsByRemovedId[removedMail.UniqueId] = siblingCopies;
                    }
                }
            }
        }

        if (idsToRemove.Count > 0)
        {
            await MailCollection.RemoveRangeByIdAsync(idsToRemove);
        }
    }

    private async Task RestorePrunedSiblingsAsync(IEnumerable<MailCopy> revertedMails)
    {
        var siblings = new List<MailCopy>();
        lock (prunedSiblingsByRemovedId)
        {
            foreach (var mail in revertedMails)
            {
                if (mail != null && prunedSiblingsByRemovedId.Remove(mail.UniqueId, out var pruned))
                {
                    siblings.AddRange(pruned);
                }
            }
        }

        var seenIds = new HashSet<Guid>();
        var additions = siblings
            .Where(mail => seenIds.Add(mail.UniqueId) &&
                           !MailCollection.ContainsMailUniqueId(mail.UniqueId) &&
                           !ShouldSuppressDraftAdd(mail) &&
                           ShouldIncludeLiveMail(mail))
            .ToList();

        if (additions.Count > 0)
        {
            await MailCollection.AddLiveRangeAsync(additions, EntityUpdateSource.ClientReverted, MatchesActiveListSeed);
        }
    }

    private void ClearPrunedSiblings()
    {
        lock (prunedSiblingsByRemovedId)
        {
            prunedSiblingsByRemovedId.Clear();
        }
    }

    [RelayCommand]
    public void RemoveFirst()
    {
        var fi = MailCollection.GetFirst();
        if (fi == null) return;

        Messenger.Send(new MailRemovedMessage(fi.MailCopy, EntityUpdateSource.Server));
    }

    /// <summary>
    /// Checks if a ThreadId exists in the current mail collection.
    /// </summary>
    /// <param name="mailItem">The mail item to check ThreadId for.</param>
    /// <returns>True if the ThreadId exists in the collection, false otherwise.</returns>
    private bool ThreadIdExistsInCollection(MailCopy mailItem)
    {
        return MailCollection.ContainsThreadKey(Wino.Core.Domain.Extensions.MailConversationIdentity.ThreadKey(mailItem));
    }

    protected override async void OnMailAdded(MailCopy addedMail, EntityUpdateSource source)
    {
        base.OnMailAdded(addedMail, source);

        if (addedMail.AssignedAccount == null || addedMail.AssignedFolder == null) return;
        if (ShouldSuppressDraftAdd(addedMail)) return;

        bool hasLock = false;

        try
        {
            await listManipulationSemepahore.WaitAsync();
            hasLock = true;

            if (ActiveFolder == null) return;

            if (IsCategoryView)
            {
                var handlingFolders = ActiveFolder.HandlingFolders?.ToList() ?? [];
                await PopulateMailCategoriesAsync(new[] { addedMail }, handlingFolders, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            // Re-evaluate folder membership after acquiring the semaphore so an add that was queued
            // behind a folder re-initialization cannot land in the newly selected folder by mistake.
            if (!ActiveFolder.HandlingFolders.Any(a => a.MailAccountId == addedMail.AssignedAccount.Id)) return;

            // Fix for draft duplication: When a draft is created for reply/forward, it's first added as local draft.
            // Then the server sync fetches it back. We should skip adding remote drafts if a local draft already exists
            // with the same ThreadId. The mapping system (DraftMapped) will handle updating the existing local draft.
            if (addedMail.IsDraft && !addedMail.IsLocalDraft && !string.IsNullOrEmpty(addedMail.ThreadId))
            {
                // Check if collection already has a local draft with the same ThreadId in the same folder
                bool hasLocalDraftInSameThread = false;

                foreach (var mailItem in MailCollection.Items)
                {
                    if (mailItem.IsDraft &&
                        mailItem.MailCopy.IsLocalDraft &&
                        mailItem.MailCopy.ThreadId == addedMail.ThreadId &&
                        mailItem.MailCopy.FolderId == addedMail.FolderId)
                    {
                        hasLocalDraftInSameThread = true;
                        break;
                    }
                }

                if (hasLocalDraftInSameThread)
                {
                    // Local draft exists in the same thread - skip adding remote duplicate
                    // The mapping system will update the local draft with remote IDs when DraftMapped message is received
                    return;
                }
            }

            if (ShouldSuppressDraftAdd(addedMail) ||
                !ShouldIncludeLiveMail(addedMail))
            {
                return;
            }

            // AddAsync already handles UI threading internally, no need to wrap it
            await MailCollection.AddLiveAsync(addedMail, source, MatchesActiveListSeed);

            if (source == EntityUpdateSource.ClientReverted)
            {
                await RestorePrunedSiblingsAsync([addedMail]);
            }

            if (source == EntityUpdateSource.ClientUpdated)
            {
                await ExecuteUIThread(() =>
                {
                    var addedItem = MailCollection.Find(addedMail.UniqueId);
                    if (addedItem != null)
                    {
                        addedItem.IsBusy = true;
                    }
                });
            }

            await ExecuteUIThread(() =>
            {
                NotifyItemFoundState();
            });
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to add mail {MailUniqueId} to the active list.", addedMail.UniqueId);
        }
        finally
        {
            if (hasLock)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    protected override async void OnMailUpdated(MailCopy updatedMail, EntityUpdateSource source, MailCopyChangeFlags changedProperties)
    {
        base.OnMailUpdated(updatedMail, source, changedProperties);
        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            if (IsCategoryView)
            {
                var handlingFolders = ActiveFolder?.HandlingFolders?.ToList() ?? [];
                await PopulateMailCategoriesAsync(new[] { updatedMail }, handlingFolders, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            bool isItemListed = MailCollection.ContainsMailUniqueId(updatedMail.UniqueId);
            if (!isItemListed)
            {
                if (!ShouldSuppressDraftAdd(updatedMail) &&
                    ShouldIncludeLiveMail(updatedMail))
                {
                    await MailCollection.AddLiveAsync(updatedMail, source, MatchesActiveListSeed);
                    await ExecuteUIThread(NotifyItemFoundState);
                }

                return;
            }

            await MailCollection.UpdateMailCopy(updatedMail, source, changedProperties);

            var listedItem = MailCollection.Find(updatedMail.UniqueId);
            if (listedItem == null)
                return;

            if (!ShouldIncludeAddedMailInCurrentList(listedItem.MailCopy))
            {
                await MailCollection.RemoveAsync(listedItem.MailCopy);
                await PruneThreadsWithoutActiveSeedAsync([listedItem.MailCopy], source);
                await ExecuteUIThread(NotifyItemFoundState);
                return;
            }

            var shouldRetainAfterFilterMutation =
                ShouldRetainAfterActiveFilterMutation(listedItem, changedProperties);
            if (!shouldRetainAfterFilterMutation &&
                PreferencesService.IsThreadingEnabled &&
                !string.IsNullOrWhiteSpace(listedItem.ThreadId))
            {
                if (!ThreadHasActiveSeed(listedItem))
                {
                    var threadIds = ((IEnumerable<MailItemViewModel>)MailCollection.Items)
                        .Where(item => string.Equals(item.ThreadKey, listedItem.ThreadKey, StringComparison.Ordinal))
                        .Select(item => item.UniqueId)
                        .ToArray();
                    await MailCollection.RemoveRangeByIdAsync(threadIds);
                }
            }
            else if (!shouldRetainAfterFilterMutation && !MatchesActiveListSeed(listedItem.MailCopy))
            {
                await MailCollection.RemoveAsync(listedItem.MailCopy);
            }

            await ExecuteUIThread(NotifyItemFoundState);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to update mail {MailUniqueId} in the active list.", updatedMail?.UniqueId);
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }

        await ExecuteUIThread(() => { SetupTopBarActions(); });
    }

    protected override async void OnMailStateUpdated(MailStateChange updatedState, EntityUpdateSource source)
    {
        base.OnMailStateUpdated(updatedState, source);

        if (updatedState == null)
            return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            if (!MailCollection.ContainsMailUniqueId(updatedState.UniqueId))
            {
                await AddMailsMarkedUnreadAsync([updatedState], source);
                return;
            }

            await MailCollection.UpdateMailStateAsync(updatedState, source);
            var listedItem = MailCollection.Find(updatedState.UniqueId);
            if (listedItem != null &&
                !ShouldRetainAfterActiveFilterMutation(listedItem, updatedState.ChangedProperties) &&
                !MatchesActiveListSeed(listedItem.MailCopy))
            {
                if (PreferencesService.IsThreadingEnabled &&
                    !string.IsNullOrWhiteSpace(listedItem.ThreadId))
                {
                    if (!ThreadHasActiveSeed(listedItem))
                    {
                        var threadIds = ((IEnumerable<MailItemViewModel>)MailCollection.Items)
                            .Where(item => string.Equals(item.ThreadKey, listedItem.ThreadKey, StringComparison.Ordinal))
                            .Select(item => item.UniqueId)
                            .ToArray();
                        await MailCollection.RemoveRangeByIdAsync(threadIds);
                    }
                }
                else
                {
                    await MailCollection.RemoveAsync(listedItem.MailCopy);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to update state for mail {MailUniqueId}.", updatedState.UniqueId);
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }

        await ExecuteUIThread(() =>
        {
            NotifyItemFoundState();
            SetupTopBarActions();
        });
    }

    protected override async void OnBulkMailStateUpdated(IReadOnlyList<MailStateChange> updatedStates, EntityUpdateSource source)
    {
        var targetStates = updatedStates?
            .Where(x => x != null)
            .GroupBy(x => x.UniqueId)
            .Select(group => group.Last())
            .ToList() ?? [];

        if (targetStates.Count == 0)
            return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            var listedStates = targetStates
                .Where(state => MailCollection.ContainsMailUniqueId(state.UniqueId))
                .ToList();

            await AddMailsMarkedUnreadAsync(
                targetStates.Where(state => !MailCollection.ContainsMailUniqueId(state.UniqueId)),
                source);

            if (listedStates.Count == 0)
                return;

            await MailCollection.UpdateMailStatesAsync(listedStates, source);
            var changedPropertiesById = listedStates.ToDictionary(
                state => state.UniqueId,
                state => state.ChangedProperties);
            await RemoveItemsWithoutActiveSeedAsync(
                listedStates.Select(state => state.UniqueId),
                item => changedPropertiesById.GetValueOrDefault(item.UniqueId));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to apply a bulk mail-state update.");
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }

        await ExecuteUIThread(() =>
        {
            NotifyItemFoundState();
            SetupTopBarActions();
        });
    }

    protected override async void OnBulkMailUpdated(IReadOnlyList<MailCopy> updatedMails, EntityUpdateSource source, MailCopyChangeFlags changedProperties)
    {
        var targetMails = updatedMails?
            .Where(x => x != null)
            .GroupBy(x => x.UniqueId)
            .Select(group => group.First())
            .ToList() ?? [];

        if (targetMails.Count == 0)
            return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            if (IsCategoryView)
            {
                var handlingFolders = ActiveFolder?.HandlingFolders?.ToList() ?? [];
                await PopulateMailCategoriesAsync(targetMails, handlingFolders, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var listedMails = targetMails
                .Where(mail => MailCollection.ContainsMailUniqueId(mail.UniqueId))
                .ToList();
            var additions = targetMails
                .Where(mail => !MailCollection.ContainsMailUniqueId(mail.UniqueId))
                .Where(ShouldIncludeLiveMail)
                .ToList();

            if (listedMails.Count > 0)
            {
                await MailCollection.UpdateMailCopiesAsync(listedMails, source, changedProperties);
                await RemoveItemsWithoutActiveSeedAsync(
                    listedMails.Select(mail => mail.UniqueId),
                    _ => changedProperties);
            }

            if (additions.Count > 0)
            {
                await MailCollection.AddLiveRangeAsync(additions, source, MatchesActiveListSeed);
            }

            await ExecuteUIThread(() =>
            {
                NotifyItemFoundState();
                SetupTopBarActions();
            });
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to apply a bulk mail update.");
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    private async Task RemoveItemsWithoutActiveSeedAsync(
        IEnumerable<Guid> candidateIds,
        Func<MailItemViewModel, MailCopyChangeFlags> getChangedProperties = null)
    {
        var candidates = candidateIds
            .Select(MailCollection.Find)
            .Where(item => item != null)
            .ToList();
        var idsToRemove = new HashSet<Guid>();
        var excludedMails = new List<MailCopy>();

        foreach (var item in candidates)
        {
            if (!ShouldIncludeAddedMailInCurrentList(item.MailCopy))
            {
                idsToRemove.Add(item.UniqueId);
                excludedMails.Add(item.MailCopy);
                continue;
            }

            var changedProperties = getChangedProperties?.Invoke(item) ?? MailCopyChangeFlags.None;
            if (ShouldRetainAfterActiveFilterMutation(item, changedProperties))
                continue;

            if (MatchesActiveListSeed(item.MailCopy))
                continue;

            if (PreferencesService.IsThreadingEnabled &&
                !string.IsNullOrWhiteSpace(item.ThreadId))
            {
                if (!ThreadHasActiveSeed(item))
                {
                    idsToRemove.UnionWith(((IEnumerable<MailItemViewModel>)MailCollection.Items)
                        .Where(threadItem => string.Equals(threadItem.ThreadKey, item.ThreadKey, StringComparison.Ordinal))
                        .Select(threadItem => threadItem.UniqueId));
                }
            }
            else
            {
                idsToRemove.Add(item.UniqueId);
            }
        }

        if (idsToRemove.Count > 0)
        {
            await MailCollection.RemoveRangeByIdAsync(idsToRemove);
        }

        if (excludedMails.Count > 0)
        {
            await PruneThreadsWithoutActiveSeedAsync(excludedMails, EntityUpdateSource.Server);
        }
    }

    // A mail removed from an Unread list after it was read comes back when the read is reverted
    // or the mail is marked unread elsewhere. The database row is unchanged until the server confirms.
    private async Task AddMailsMarkedUnreadAsync(IEnumerable<MailStateChange> unlistedStates, EntityUpdateSource source)
    {
        if (!IsUnreadOnlyList() || !RemovesReadMailsFromUnreadList())
            return;

        var markedUnread = unlistedStates.Where(state => state.IsRead == false).ToList();
        if (markedUnread.Count == 0)
            return;

        var candidates = new List<MailCopy>();
        foreach (var state in markedUnread)
        {
            var mail = await _mailService.GetSingleMailItemAsync(state.UniqueId).ConfigureAwait(false);
            if (mail?.AssignedAccount == null || mail.AssignedFolder == null)
                continue;

            mail.IsRead = false;
            if (state.IsFlagged is bool isFlagged)
                mail.IsFlagged = isFlagged;

            candidates.Add(mail);
        }

        if (candidates.Count == 0)
            return;

        if (IsCategoryView)
        {
            var handlingFolders = ActiveFolder?.HandlingFolders?.ToList() ?? [];
            await PopulateMailCategoriesAsync(candidates, handlingFolders, CancellationToken.None).ConfigureAwait(false);
        }

        var additions = candidates
            .Where(mail => !MailCollection.ContainsMailUniqueId(mail.UniqueId) &&
                           !ShouldSuppressDraftAdd(mail) &&
                           ShouldIncludeLiveMail(mail))
            .ToList();

        if (additions.Count == 0)
            return;

        await MailCollection.AddLiveRangeAsync(additions, source, MatchesActiveListSeed);
        await ExecuteUIThread(() =>
        {
            if (source == EntityUpdateSource.ClientUpdated)
            {
                foreach (var mail in additions)
                {
                    if (MailCollection.Find(mail.UniqueId) is { } addedItem)
                        addedItem.IsBusy = true;
                }
            }

            NotifyItemFoundState();
        });
    }

    private async Task<List<MailCopy>> GetSurvivingLabelCopiesAsync(IEnumerable<MailCopy> removedMails)
    {
        var removed = removedMails.Where(mail => mail.AssignedAccount is { } account && _providers.GetTraits(account.ProviderType).StoresMessageInSeveralFolders).ToArray();
        var ids = removed.Select(mail => mail.Id).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToArray();
        if (ids.Length == 0)
            return new List<MailCopy>();

        var keys = removed.Select(MailConversationIdentity.MessageKey).ToHashSet();
        var removedIds = removed.Select(mail => mail.UniqueId).ToHashSet();
        var candidates = await _mailService.GetMailItemsAsync(ids).ConfigureAwait(false);
        return candidates.Where(mail => !removedIds.Contains(mail.UniqueId) &&
            keys.Contains(MailConversationIdentity.MessageKey(mail))).ToList();
    }

    protected override async void OnMailRemoved(MailCopy removedMail, EntityUpdateSource source)
    {
        base.OnMailRemoved(removedMail, source);

        if (removedMail.AssignedAccount == null) return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            // Remove only if this specific mail copy currently exists in this list.
            // Using AssignedFolder-based checks is unreliable for move flows because the
            // same MailCopy instance can be updated before this message is handled.
            bool removedItemExistsInCurrentList = MailCollection.ContainsMailUniqueId(removedMail.UniqueId) &&
                                                  !IsUnreadLabelRemovalOfRetainedMail(removedMail);

            if (removedItemExistsInCurrentList)
            {
                var survivors = await GetSurvivingLabelCopiesAsync(new[] { removedMail });
                if (survivors.Count > 0)
                {
                    await MailCollection.RemoveLiveRangeAsync(new[] { removedMail }, survivors, MatchesActiveListSeed);
                    await PruneThreadsWithoutActiveSeedAsync([removedMail], source);
                    await ExecuteUIThread(NotifyItemFoundState);
                    return;
                }

                // RemoveAsync already handles UI threading internally. When the removed mail
                // was selected, the list view picks the row that takes its visible position
                // (SelectAdjacentOnRemoval, bound to the AutoSelectNextItem preference) before
                // it publishes a snapshot, so no empty selection reaches the reader.
                await MailCollection.RemoveAsync(removedMail);
                await PruneDraftThreadOrphansAsync(removedMail.ThreadId);
                await PruneThreadsWithoutActiveSeedAsync([removedMail], source);

                await ExecuteUIThread(() => { NotifyItemFoundState(); });
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to remove mail {MailUniqueId} from the active list.", removedMail.UniqueId);
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    // Reading a mail removes its copy from Gmail's Unread label folder.
    private bool IsUnreadLabelRemovalOfRetainedMail(MailCopy removedMail)
        => removedMail.AssignedFolder?.SpecialFolderType == SpecialFolderType.Unread &&
           readWhileSelectedUniqueIds.Contains(removedMail.UniqueId);

    protected override async void OnBulkMailRemoved(IReadOnlyList<MailCopy> removedMails, EntityUpdateSource source)
    {
        var targetMails = removedMails?
            .Where(x => x != null && x.AssignedAccount != null)
            .GroupBy(x => x.UniqueId)
            .Select(group => group.First())
            .ToList() ?? [];

        if (targetMails.Count == 0)
            return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            var existingMails = targetMails
                .Where(mail => MailCollection.ContainsMailUniqueId(mail.UniqueId) &&
                               !IsUnreadLabelRemovalOfRetainedMail(mail))
                .ToList();

            if (existingMails.Count == 0)
                return;

            var survivors = await GetSurvivingLabelCopiesAsync(targetMails);
            await MailCollection.RemoveLiveRangeAsync(existingMails, survivors, MatchesActiveListSeed);
            await PruneThreadsWithoutActiveSeedAsync(existingMails, source);

            await ExecuteUIThread(() =>
            {
                NotifyItemFoundState();
                SetupTopBarActions();
            });
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to remove a bulk mail update from the active list.");
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    protected override async void OnBulkMailAdded(IReadOnlyList<MailCopy> addedMails, EntityUpdateSource source)
    {
        var targetMails = addedMails?
            .Where(x => x != null)
            .GroupBy(x => x.UniqueId)
            .Select(group => group.First())
            .Where(mail => !ShouldSuppressDraftAdd(mail))
            .ToList() ?? [];

        if (targetMails.Count == 0)
            return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            if (IsCategoryView)
            {
                var handlingFolders = ActiveFolder?.HandlingFolders?.ToList() ?? [];
                await PopulateMailCategoriesAsync(targetMails, handlingFolders, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            var mailsToAdd = targetMails
                .Where(mail => !MailCollection.ContainsMailUniqueId(mail.UniqueId))
                .Where(mail => !ShouldSuppressDraftAdd(mail))
                .Where(ShouldIncludeLiveMail)
                .ToList();

            if (mailsToAdd.Count == 0)
                return;

            await MailCollection.AddLiveRangeAsync(mailsToAdd, source, MatchesActiveListSeed);

            if (source == EntityUpdateSource.ClientReverted)
            {
                await RestorePrunedSiblingsAsync(mailsToAdd);
            }

            await ExecuteUIThread(() =>
            {
                NotifyItemFoundState();
                SetupTopBarActions();
            });
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to add a bulk mail update to the active list.");
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    protected override async void OnFolderDeleted(MailItemFolder folder)
    {
        base.OnFolderDeleted(folder);

        if (ActiveFolder == null) return;

        var acquired = false;
        try
        {
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            var isActiveFolder = ActiveFolder?.HandlingFolders.Any(a => a.Id == folder.Id) == true;
            if (isActiveFolder)
            {
                await MailCollection.ClearAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to remove deleted folder {FolderId} from the active list.", folder.Id);
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    protected override async void OnDraftCreated(MailCopy draftMail, MailAccount account)
    {
        base.OnDraftCreated(draftMail, account);

        // Drafts always live in the account's Draft folder. When the active listing doesn't
        // display that folder, the draft must not be injected into the list. Open the composer
        // in a detached state instead so the user stays in the folder they are working on.
        if (!ShouldIncludeAddedMailInCurrentList(draftMail))
        {
            await ExecuteUIThread(() =>
            {
                var detachedDraft = CreateMailItemViewModel(draftMail);
                detachedDraft.ShouldFocusComposerOnOpen = true;

                Messenger.Send(new ComposeDetachedDraftRequested(detachedDraft));
            });

            return;
        }

        var acquired = false;
        try
        {
            // If the draft is created in another folder, we need to wait for that folder to be initialized.
            // Otherwise the draft mail item will be duplicated on the next add execution.
            await listManipulationSemepahore.WaitAsync();
            acquired = true;

            // AddAsync already handles UI threading internally
            await MailCollection.AddAsync(draftMail);
            await ExecuteUIThread(() =>
            {
                var draftItem = MailCollection.Find(draftMail.UniqueId);
                if (draftItem != null)
                {
                    draftItem.ShouldFocusComposerOnOpen = true;
                }

                // New draft is created by user. Bring the selected item into view.
                Messenger.Send(new SelectMailItemContainerEvent(draftMail.UniqueId, ScrollToItem: true));

                NotifyItemFoundState();
            });
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to add draft {MailUniqueId} to the active list.", draftMail.UniqueId);
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }
        }
    }

    private bool ShouldSuppressDraftAdd(MailCopy mail)
    {
        if (mail?.IsDraft != true || mail.AssignedAccount == null)
            return false;

        return _synchronizationManager.IsDeleteRequestQueued(
            mail.AssignedAccount.Id,
            mail.UniqueId);
    }

    protected override void OnDraftMapped(string localDraftCopyId, string remoteDraftCopyId)
    {
        base.OnDraftMapped(localDraftCopyId, remoteDraftCopyId);

        // When a draft is mapped from local to remote, the database has been updated
        // but the UI collection still references the MailCopy object with old IDs.
        // The MailCollection.AddAsync method checks UniqueId (which doesn't change during mapping)
        // so if mapping worked correctly, no duplicate should appear.
        // This method is here for future enhancements if additional UI updates are needed.
    }

    private async Task<List<MailItemViewModel>> PrepareMailViewModelsAsync(
        IEnumerable<MailCopy> mailItems,
        IReadOnlyList<IMailItemFolder> handlingFolders = null,
        CancellationToken cancellationToken = default)
    {
        await PopulateMailCategoriesAsync(mailItems, handlingFolders, cancellationToken).ConfigureAwait(false);

        // Run ViewModel creation on background thread to avoid blocking UI
        return await Task.Run(() =>
        {
            var viewModels = new List<MailItemViewModel>();
            foreach (var mailItem in mailItems)
            {
                cancellationToken.ThrowIfCancellationRequested();
                viewModels.Add(CreateMailItemViewModel(mailItem));
            }
            return viewModels;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task PopulateMailCategoriesAsync(
        IEnumerable<MailCopy> mailItems,
        IReadOnlyList<IMailItemFolder> handlingFolders,
        CancellationToken cancellationToken)
    {
        var mails = mailItems?.Where(a => a != null).ToList() ?? [];
        if (mails.Count == 0)
            return;

        var accountIdsByFolderId = handlingFolders?
            .GroupBy(a => a.Id)
            .ToDictionary(a => a.Key, a => a.First().MailAccountId) ?? new Dictionary<Guid, Guid>();

        var mailsByAccount = mails
            .GroupBy(mail => ResolveMailAccountId(mail, accountIdsByFolderId))
            .Where(group => group.Key != Guid.Empty)
            .ToList();

        foreach (var groupedMails in mailsByAccount)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var categoriesByMail = await _mailCategoryService
                .GetCategoriesByMailAsync(groupedMails.Key, groupedMails.Select(a => a.UniqueId))
                .ConfigureAwait(false);

            foreach (var mail in groupedMails)
            {
                mail.Categories = categoriesByMail.TryGetValue(mail.UniqueId, out var categories)
                    ? categories.ToList()
                    : [];
            }
        }
    }

    /// <summary>
    /// The folders a Move menu offers for mail of <paramref name="accountId"/>: its own, then other accounts that can
    /// receive moved mail, shaped like the navigation menu.
    /// </summary>
    public Task<List<IMailItemFolder>> GetMoveTargetFoldersAsync(Guid accountId)
        => _mailTransferService.GetMoveTargetsAsync(accountId, displayShape: true);

    /// <summary>The move targets for <paramref name="mails"/>: only folders of the mailbox that holds them, plus other accounts.</summary>
    public async Task<List<IMailItemFolder>> GetMoveTargetFoldersAsync(Guid accountId, IReadOnlyCollection<MailCopy> mails)
        => MailboxMoveTargets.ForMails(await _mailTransferService.GetMoveTargetsAsync(accountId, displayShape: true), mails);

    private async Task<HashSet<Guid>> GetPendingOperationUniqueIdsForActiveFolderAccountsAsync(
        IReadOnlyList<IMailItemFolder> handlingFolders = null,
        CancellationToken cancellationToken = default)
    {
        // Mail that is being moved to another account has no queued request until its copy is confirmed.
        var pendingOperationUniqueIds = new HashSet<Guid>(_mailTransferService.GetPendingUniqueIds());

        var accountIds = handlingFolders?
            .Select(folder => folder.MailAccountId)
            .Where(accountId => accountId != Guid.Empty)
            .Distinct()
            .ToList();

        if (accountIds == null || accountIds.Count == 0)
            return pendingOperationUniqueIds;

        foreach (var accountId in accountIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var synchronizer = await _synchronizationManager.GetSynchronizerAsync(accountId).ConfigureAwait(false);

            if (synchronizer == null)
                continue;

            foreach (var uniqueId in synchronizer.GetPendingOperationUniqueIds())
            {
                pendingOperationUniqueIds.Add(uniqueId);
            }
        }

        return pendingOperationUniqueIds;
    }

    private static void ApplyPendingOperationBusyStates(IEnumerable<MailItemViewModel> viewModels, HashSet<Guid> pendingOperationUniqueIds)
    {
        if (viewModels == null || pendingOperationUniqueIds == null || pendingOperationUniqueIds.Count == 0)
            return;

        foreach (var viewModel in viewModels)
        {
            viewModel.IsBusy = pendingOperationUniqueIds.Contains(viewModel.MailCopy.UniqueId);
        }
    }

    private sealed record MailListLoadContext(
        long Generation,
        IBaseFolderMenuItem Folder,
        FolderPivotViewModel Pivot,
        FilterOption Filter,
        SortingOption Sorting,
        string Query,
        MailSearchCriteria SearchCriteria,
        bool IsSearchMode,
        bool IsOnlineSearch,
        IReadOnlyList<IMailItemFolder> HandlingFolders,
        IReadOnlyList<Guid> CategoryIds,
        CancellationToken CancellationToken,
        MailListLoadTrace Trace = null);

    private MailListLoadContext BeginMailLoad()
    {
        if (ActiveFolder == null ||
            SelectedFolderPivot == null ||
            SelectedFilterOption == null ||
            SelectedSortingOption == null)
        {
            return null;
        }

        CancellationTokenSource cancellationTokenSource;
        long generation;
        lock (mailLoadSync)
        {
            mailLoadCancellationTokenSource.Cancel();
            mailLoadCancellationTokenSource.Dispose();
            mailLoadCancellationTokenSource = new CancellationTokenSource();
            cancellationTokenSource = mailLoadCancellationTokenSource;
            generation = ++mailLoadGeneration;
            nextMailCursor = null;
            isLoadingMore = false;
        }

        var folder = ActiveFolder;
        var handlingFolders = (IsSearchRequested && SearchHandlingFolders.Count > 0 && folder is not VirtualFolderMenuItem
                ? SearchHandlingFolders
                : folder.HandlingFolders)
            .Where(item => item != null)
            .GroupBy(item => item.Id)
            .Select(group => group.First())
            .ToList();
        var categoryIds = folder switch
        {
            IMailCategoryMenuItem singleCategory => [singleCategory.MailCategory.Id],
            IMergedMailCategoryMenuItem mergedCategory => mergedCategory.Categories.Select(category => category.Id).ToList(),
            _ => []
        };

        // A previous trace that never reached its final frame is reported now rather than lost.
        ReportMailLoadTrace(MailListLoadTrace.Current);

        var trace = MailListLoadTrace.Begin(generation);
        trace.Completed += ReportMailLoadTrace;

        return new(
            generation,
            folder,
            SelectedFolderPivot,
            SelectedFilterOption,
            SelectedSortingOption,
            SearchQuery ?? string.Empty,
            SearchCriteria,
            IsInSearchMode,
            IsOnlineSearchEnabled,
            handlingFolders,
            categoryIds,
            cancellationTokenSource.Token,
            trace);
    }

    private bool IsCurrentMailLoad(MailListLoadContext context) =>
        context != null &&
        context.Generation == Volatile.Read(ref mailLoadGeneration) &&
        !context.CancellationToken.IsCancellationRequested;

    private void CancelActiveMailLoad()
    {
        lock (mailLoadSync)
        {
            mailLoadCancellationTokenSource.Cancel();
            mailLoadGeneration++;
            nextMailCursor = null;
            isLoadingMore = false;
        }
    }

    private void CompletePendingFolderNavigation(bool result)
    {
        TaskCompletionSource<bool> completion;
        lock (mailLoadSync)
        {
            completion = pendingFolderCompletion;
            pendingFolderCompletion = null;
        }

        completion?.TrySetResult(result);
    }

    public async Task<bool> WaitForCurrentFolderInitializationAsync()
    {
        Task<bool> pendingInitialization;
        lock (mailLoadSync)
        {
            pendingInitialization = pendingFolderCompletion?.Task;
        }

        return pendingInitialization is null || await pendingInitialization.ConfigureAwait(false);
    }

    private MailListInitializationOptions CreateInitializationOptions(
        MailListLoadContext context,
        string searchQuery,
        System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> existingUniqueIds,
        List<MailCopy> preFetchedMailCopies = null,
        bool deduplicateByServerId = false,
        bool preservePreFetchedOrder = false)
    {
        var options = new MailListInitializationOptions(context.HandlingFolders,
                                                        context.Filter.Type,
                                                        context.Sorting.Type,
                                                        PreferencesService.IsThreadingEnabled,
                                                        context.Pivot.IsFocused,
                                                        searchQuery,
                                                        existingUniqueIds,
                                                        preFetchedMailCopies,
                                                        DeduplicateByServerId: deduplicateByServerId ||
                                                                               (context.IsSearchMode && context.HandlingFolders.Count > 1),
                                                        PreservePreFetchedOrder: preservePreFetchedOrder)
        {
            Sender = context.SearchCriteria.Sender,
            Subject = context.SearchCriteria.Subject,
            ReceivedAfterUtc = context.SearchCriteria.ReceivedAfterUtc,
            ReceivedBeforeUtc = context.SearchCriteria.ReceivedBeforeUtc,
            RequireAttachments = context.SearchCriteria.HasAttachments,
            AttachmentFileName = context.SearchCriteria.AttachmentFileName,
            ReadStatus = context.SearchCriteria.ReadStatus,
            RequireFlagged = context.SearchCriteria.IsFlagged,
            SenderKind = context.SearchCriteria.SenderKind,
        };

        options = ApplyAdvancedSearchOperators(options);

        if (context.Folder is ISnoozedMenuItem)
            options = options with { IsSnoozedView = true, DeduplicateByServerId = true };

        if (context.Folder is VirtualFolderMenuItem virtualFolder)
            options = options with { VirtualFolder = virtualFolder.Query };

        if (context.CategoryIds.Count == 0)
            return options;

        return options with
        {
            CategoryIds = context.CategoryIds
        };
    }

    private Task PruneDraftThreadOrphansAsync(string threadId)
    {
        if (!IsActiveDraftFolder() || string.IsNullOrWhiteSpace(threadId))
        {
            return Task.CompletedTask;
        }

        var remainingThreadItems = ((IEnumerable<MailItemViewModel>)MailCollection.Items)
            .Where(item => string.Equals(item.ThreadId, threadId, StringComparison.Ordinal))
            .ToArray();
        if (remainingThreadItems.Any(static item => item.IsDraft))
        {
            return Task.CompletedTask;
        }

        return MailCollection.RemoveRangeByIdAsync(
            remainingThreadItems
                .Where(static item => !item.IsDraft)
                .Select(static item => item.UniqueId));
    }

    private ConcurrentDictionary<Guid, bool> CreateExistingIdSet() =>
        new(MailCollection.ItemIds.Select(static id =>
            new KeyValuePair<Guid, bool>(id, true)));

    [RelayCommand]
    private async Task PerformOnlineSearchAsync()
    {
        IsOnlineSearchButtonVisible = false;
        IsOnlineSearchEnabled = true;

        await InitializeFolderAsync();
    }

    private async Task<List<MailCopy>> PerformSynchronizerOnlineSearchAsync(MailSearchCriteria criteria,
                                                                             IEnumerable<IMailItemFolder> handlingFolders,
                                                                             CancellationToken cancellationToken)
    {
        if (handlingFolders == null) return [];

        var distinctFolders = handlingFolders
            .Where(folder => folder != null)
            .GroupBy(folder => folder.Id)
            .Select(group => group.First())
            .ToList();

        var foldersByAccount = distinctFolders
            .GroupBy(a => a.MailAccountId)
            .ToList();

        if (foldersByAccount.Count == 0) return [];

        var searchTasks = foldersByAccount.Select(async groupedFolders =>
        {
            try
            {
                var synchronizer = await _synchronizationManager.GetSynchronizerAsync(groupedFolders.Key).ConfigureAwait(false);
                if (synchronizer == null) return (Results: new List<MailCopy>(), FailedAccount: string.Empty);

                var remoteCriteria = new RemoteMailSearchCriteria(
                    criteria.Query,
                    criteria.Sender,
                    criteria.Subject,
                    criteria.ReceivedAfterUtc,
                    criteria.ReceivedBeforeUtc,
                    criteria.HasAttachments,
                    criteria.ReadStatus,
                    criteria.IsFlagged)
                {
                    AttachmentFileName = criteria.AttachmentFileName,
                };
                var accountResults = await synchronizer.OnlineSearchAsync(remoteCriteria, groupedFolders.ToList(), cancellationToken).ConfigureAwait(false);
                return (Results: accountResults ?? new List<MailCopy>(), FailedAccount: string.Empty);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Online search failed for account {AccountId}.", groupedFolders.Key);
                var account = await _accountService.GetAccountAsync(groupedFolders.Key).ConfigureAwait(false);
                return (Results: new List<MailCopy>(), FailedAccount: account?.Name ?? groupedFolders.Key.ToString());
            }
        });

        var allResults = await Task.WhenAll(searchTasks).ConfigureAwait(false);
        var failedAccounts = allResults.Select(result => result.FailedAccount).Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();
        if (failedAccounts.Length > 0)
        {
            await ExecuteUIThread(() => _mailDialogService.InfoBarMessage(
                Translator.OnlineSearch_PartialTitle,
                string.Format(Translator.OnlineSearch_PartialMessage, string.Join(", ", failedAccounts)),
                InfoBarMessageType.Warning));
        }

        var accountIdsByFolderId = distinctFolders.ToDictionary(folder => folder.Id, folder => folder.MailAccountId);
        var preferredFolderIds = distinctFolders.Select(folder => folder.Id).ToHashSet();

        return DeduplicateOnlineSearchResults(allResults.SelectMany(result => result.Results), accountIdsByFolderId, preferredFolderIds);
    }

    private static List<MailCopy> DeduplicateOnlineSearchResults(IEnumerable<MailCopy> results,
                                                                 IReadOnlyDictionary<Guid, Guid> accountIdsByFolderId,
                                                                 ISet<Guid> preferredFolderIds)
    {
        if (results == null) return [];

        return results
            .Where(mail => mail != null)
            .GroupBy(mail => (ResolveMailAccountId(mail, accountIdsByFolderId), ResolveSearchMailId(mail)))
            .Select(group => group
                .OrderByDescending(mail => preferredFolderIds.Contains(mail.FolderId))
                .ThenByDescending(mail => mail.CreationDate)
                .ThenBy(mail => mail.FolderId)
                .ThenBy(mail => mail.UniqueId)
                .First())
            .ToList();
    }

    private static Guid ResolveMailAccountId(MailCopy mail, IReadOnlyDictionary<Guid, Guid> accountIdsByFolderId)
    {
        if (mail?.AssignedAccount != null)
            return mail.AssignedAccount.Id;

        if (mail != null && accountIdsByFolderId.TryGetValue(mail.FolderId, out var accountId))
            return accountId;

        return Guid.Empty;
    }

    private static string ResolveSearchMailId(MailCopy mail)
        => string.IsNullOrWhiteSpace(mail?.Id) ? mail?.UniqueId.ToString("N") ?? string.Empty : mail.Id;

    private async Task<bool> InitializeFolderAsync()
    {
        var context = BeginMailLoad();
        if (context == null)
            return false;

        var acquired = false;
        var publishedFinishedState = false;
        try
        {
            await ExecuteUIThread(() =>
            {
                IsInitializingFolder = true;
                FinishedLoading = false;
            });

            await listManipulationSemepahore
                .WaitAsync(context.CancellationToken)
                .ConfigureAwait(false);
            acquired = true;
            context.CancellationToken.ThrowIfCancellationRequested();

            // The previous folder's rows stay on screen until the new page is ready, so a
            // switch costs one atomic swap instead of a teardown followed by a rebuild.
            context.Trace?.Mark(MailListLoadStage.PivotsResolved);

            var isDoingSearch = context.IsSearchMode &&
                                (!string.IsNullOrWhiteSpace(context.Query) || context.SearchCriteria.HasFilters);
            var isDoingSmartSearch = isDoingSearch && context.SearchCriteria.ExecutionMode == SearchMode.Smart;

            // A virtual folder searches only the mail on this device.
            var supportsOnlineSearch = context.Folder is not VirtualFolderMenuItem && !isDoingSmartSearch;
            if (isDoingSearch && supportsOnlineSearch)
            {
                foreach (var accountId in context.HandlingFolders.Select(folder => folder.MailAccountId).Distinct())
                {
                    if (!await _synchronizationManager.SupportsOnlineSearchAsync(accountId).ConfigureAwait(false))
                    {
                        supportsOnlineSearch = false;
                        break;
                    }
                }
            }

            var isDoingOnlineSearch = isDoingSearch && supportsOnlineSearch &&
                (context.SearchCriteria.ExecutionMode == SearchMode.Online || context.IsOnlineSearch);
            List<MailCopy> onlineSearchItems = null;

            if (isDoingOnlineSearch)
            {
                try
                {
                    onlineSearchItems = await PerformSynchronizerOnlineSearchAsync(
                        context.SearchCriteria,
                        context.HandlingFolders,
                        context.CancellationToken).ConfigureAwait(false);
                    if (IsCurrentMailLoad(context))
                    {
                        await ExecuteUIThread(() => AreSearchResultsOnline = true);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "Failed to perform online search.");
                    isDoingOnlineSearch = false;
                    onlineSearchItems = null;

                    if (IsCurrentMailLoad(context))
                    {
                        await ExecuteUIThread(() =>
                        {
                            IsOnlineSearchEnabled = false;
                            AreSearchResultsOnline = false;
                            var serverErrorMessage = string.Format(Translator.OnlineSearchFailed_Message, ex.Message);
                            _mailDialogService.InfoBarMessage(
                                Translator.GeneralTitle_Error,
                                serverErrorMessage,
                                InfoBarMessageType.Warning);
                        });
                    }
                }
            }

            var smartMails = isDoingSmartSearch ? await RunSmartSearchAsync(context).ConfigureAwait(false) : null;
            var rankedMails = isDoingSearch && !isDoingOnlineSearch && !isDoingSmartSearch
                ? await RunAdvancedSearchAsync(context).ConfigureAwait(false)
                : null;
            var isRankedSearch = false;

            context.Trace?.Mark(MailListLoadStage.QueryStarted);
            MailFetchPage page;
            if (smartMails is not null)
            {
                page = smartMails.Count == 0
                    ? EmptyMailFetchPage
                    : await _mailService
                        .FetchMailPageAsync(CreateSmartSearchOptions(context, smartMails), cancellationToken: context.CancellationToken)
                        .ConfigureAwait(false);
                isRankedSearch = true;
            }
            else if (rankedMails is { Count: > 0 })
            {
                (page, var rankedCount) = await FetchRankedSearchPageAsync(context, rankedMails).ConfigureAwait(false);

                // When the view's filters keep none of the index mails, the keyword results are listed by date as usual.
                isRankedSearch = rankedCount > 0;
            }
            else
            {
                var options = CreateInitializationOptions(
                    context,
                    isDoingOnlineSearch ? string.Empty : context.Query,
                    new ConcurrentDictionary<Guid, bool>(),
                    onlineSearchItems,
                    isDoingOnlineSearch,
                    false);

                page = !isDoingOnlineSearch && SkipsKeywordSearch(context.Query, context.SearchCriteria)
                    ? EmptyMailFetchPage
                    : await _mailService
                        .FetchMailPageAsync(options, cancellationToken: context.CancellationToken)
                        .ConfigureAwait(false);
            }
            context.Trace?.Mark(MailListLoadStage.QueryCompleted);

            var viewModels = await PrepareMailViewModelsAsync(
                page.Items,
                context.HandlingFolders,
                context.CancellationToken).ConfigureAwait(false);
            var pendingOperationUniqueIds = await GetPendingOperationUniqueIdsForActiveFolderAccountsAsync(
                context.HandlingFolders,
                context.CancellationToken).ConfigureAwait(false);
            ApplyPendingOperationBusyStates(viewModels, pendingOperationUniqueIds);

            if (context.Trace is { } preparedTrace)
            {
                preparedTrace.ItemCount = viewModels.Count;
                preparedTrace.Mark(MailListLoadStage.ViewModelsPrepared);
            }

            if (!IsCurrentMailLoad(context))
                return false;

            // Selection belongs to the outgoing page, so it is cleared together with the swap
            // rather than ahead of the query. The awaits above leave the UI thread, and the
            // recipient drives the native list, so the request is sent from the UI thread.
            await ExecuteUIThread(() =>
            {
                Messenger.Send(new ClearMailSelectionsRequested());
                if (rankedMails == null)
                {
                    ClearAdvancedSearchChips();
                }

                IsRankedSearch = isRankedSearch;
                if (_isSmartListProjection != isDoingSmartSearch)
                {
                    _isSmartListProjection = isDoingSmartSearch;
                    RefreshMailListOptions();
                }
            });

            context.Trace?.Mark(MailListLoadStage.StorePublishStarted);
            await MailCollection.ResetAsync(
                viewModels,
                shouldApply: () => IsCurrentMailLoad(context)).ConfigureAwait(false);
            if (!IsCurrentMailLoad(context))
                return false;

            lock (mailLoadSync)
            {
                if (IsCurrentMailLoad(context))
                {
                    nextMailCursor = page.NextCursor;
                }
            }

            await ExecuteUIThread(() =>
            {
                if (!IsCurrentMailLoad(context))
                    return;

                FinishedLoading = !page.HasMore;
                HasNoOnlineSearchResult = isDoingOnlineSearch && page.Items.Count == 0;
                OnPropertyChanged(nameof(HasNoOnlineSearchResult));
                IsOnlineSearchButtonVisible = supportsOnlineSearch && isDoingSearch && !isDoingOnlineSearch;

                IsInitializingFolder = false;
                OnPropertyChanged(nameof(CanSynchronize));
                NotifyItemFoundState();
                IsBarOpen = false;
                publishedFinishedState = true;
            });

            return true;
        }
        catch (OperationCanceledException)
        {
            _logger.Debug("Mail initialization generation {Generation} was canceled.", context.Generation);
            return false;
        }
        catch (Exception ex)
        {
            _logger.Error(
                ex,
                context.IsSearchMode
                    ? "Failed to perform search for generation {Generation}."
                    : "Failed to refresh listed mails for generation {Generation}.",
                context.Generation);
            return false;
        }
        finally
        {
            if (acquired)
            {
                listManipulationSemepahore.Release();
            }

            // The happy path already published the finished state with the page in one hop.
            if (!publishedFinishedState && context.Generation == Volatile.Read(ref mailLoadGeneration))
            {
                await ExecuteUIThread(() =>
                {
                    if (!IsCurrentMailLoad(context))
                        return;

                    IsInitializingFolder = false;
                    OnPropertyChanged(nameof(CanSynchronize));
                    NotifyItemFoundState();
                    IsBarOpen = false;
                });
            }

            // On the happy path the trace reports itself once the new rows reach a frame,
            // which happens after this method has already returned.
            if (!publishedFinishedState)
            {
                ReportMailLoadTrace(context.Trace);
            }
        }
    }

    /// <summary>
    /// Emits the per-stage timings for one load so a slow folder switch can be attributed to
    /// the database, view-model construction, collection propagation, or template rendering.
    /// </summary>
    private void ReportMailLoadTrace(MailListLoadTrace trace)
    {
        if (trace is null || !trace.TryBeginReport())
        {
            return;
        }

        _logger.Debug(
            "Mail load generation {Generation} published {MailCount} mails as {RowCount} rows in {TotalMilliseconds:F1} ms. Stages: {Stages}.",
            trace.Generation,
            trace.ItemCount,
            trace.RowCount,
            trace.GetElapsed(MailListLoadStage.FirstFrameRendered) ??
                trace.GetElapsed(MailListLoadStage.ProjectionRebuildCompleted) ??
                trace.GetElapsed(MailListLoadStage.StoreApplied) ?? 0d,
            trace.Describe());
    }

    #region Receivers

    async void IRecipient<ActiveMailFolderChangedEvent>.Receive(ActiveMailFolderChangedEvent message)
    {
        var changeGeneration = Interlocked.Increment(ref folderChangeGeneration);
        TaskCompletionSource<bool> previousCompletion;
        lock (mailLoadSync)
        {
            previousCompletion = pendingFolderCompletion;
            pendingFolderCompletion = message.FolderInitLoadAwaitTask;
        }

        if (!ReferenceEquals(previousCompletion, message.FolderInitLoadAwaitTask))
        {
            previousCompletion?.TrySetResult(false);
        }

        try
        {
            await ExecuteUIThread(() =>
            {
                if (changeGeneration != Volatile.Read(ref folderChangeGeneration))
                    return;

                NotifyItemSelected();
                ActiveFolder = message.BaseFolderMenuItem;
                readWhileSelectedUniqueIds.Clear();
                ClearPrunedSiblings();
                trackingSynchronizationId = null;
                completedTrackingSynchronizationCount = 0;
                OnPropertyChanged(nameof(IsArchiveSpecialFolder));

                SelectedSortingOption = GetPreferredSortingOption();
                SearchQuery = string.Empty;
                SearchCriteria = MailSearchCriteria.Empty;
                SearchHandlingFolders = Array.Empty<IMailItemFolder>();
                SearchFilters = MailSearchFilters.Empty;
                IsInSearchMode = false;
                IsOnlineSearchEnabled = false;
                IsOnlineSearchButtonVisible = false;
                AreSearchResultsOnline = false;
                HasNoOnlineSearchResult = false;
                OnPropertyChanged(nameof(HasNoOnlineSearchResult));
                ResetSmartSearch();
            });

            await ResolveVirtualFolderAsync(message.BaseFolderMenuItem);

            if (message.BaseFolderMenuItem is VirtualFolderMenuItem)
                await ExecuteUIThreadAsync(UpdateVirtualFolderPresentationAsync);

            if (!await UpdateFolderPivotsAsync(message.BaseFolderMenuItem, changeGeneration))
            {
                message.FolderInitLoadAwaitTask?.TrySetResult(false);
                return;
            }

            await RefreshOtherInboxUnreadCountAsync();

            var loaded = await InitializeFolderAsync();
            if (changeGeneration != Volatile.Read(ref folderChangeGeneration))
            {
                message.FolderInitLoadAwaitTask?.TrySetResult(false);
                return;
            }

            if (loaded)
            {
                await CheckIfAccountIsSynchronizingAsync();
            }

            message.FolderInitLoadAwaitTask?.TrySetResult(loaded);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to change the active mail folder.");
            message.FolderInitLoadAwaitTask?.TrySetResult(false);
        }
        finally
        {
            lock (mailLoadSync)
            {
                if (ReferenceEquals(pendingFolderCompletion, message.FolderInitLoadAwaitTask))
                {
                    pendingFolderCompletion = null;
                }
            }
        }
    }

    public async void Receive(AccountSynchronizationCompleted message)
    {
        var reloadVirtualFolder = false;

        await ExecuteUIThread(() =>
        {
            if (ActiveFolder == null) return;

            // Ordinary synchronizations carry no tracking id; only the group this list started counts.
            bool isLinkedInboxSyncResult = trackingSynchronizationId.HasValue && message.SynchronizationTrackingId == trackingSynchronizationId;

            if (isLinkedInboxSyncResult)
            {
                var isCompletedAccountListed = ActiveFolder.HandlingFolders.Any(a => a.MailAccountId == message.AccountId);

                if (isCompletedAccountListed) completedTrackingSynchronizationCount++;

                // Group sync is started but not all folders are synchronized yet. Don't report progress.
                if (completedTrackingSynchronizationCount < expectedTrackingSynchronizationCount) return;

                // A virtual folder runs its query again once every account has synchronized.
                reloadVirtualFolder = IsVirtualFolderView;
            }

            bool isReportingActiveAccountResult = ActiveFolder.HandlingFolders.Any(a => a.MailAccountId == message.AccountId);

            if (!isReportingActiveAccountResult) return;

            // At this point either all folders or a single folder sync is completed.
            switch (message.Result)
            {
                case SynchronizationCompletedState.Success:
                    // No need to pop success message when executing requests all the time...
                    if (message.Type != MailSynchronizationType.ExecuteRequests)
                    {
                        UpdateBarMessage(InfoBarMessageType.Success, ActiveFolder.FolderName, Translator.SynchronizationFolderReport_Success);
                    }
                    break;
                case SynchronizationCompletedState.PartiallyCompleted:
                    UpdateBarMessage(InfoBarMessageType.Warning, ActiveFolder.FolderName, Translator.SynchronizationFolderReport_Failed);
                    break;
                case SynchronizationCompletedState.Failed:
                    UpdateBarMessage(InfoBarMessageType.Error, ActiveFolder.FolderName, Translator.SynchronizationFolderReport_Failed);
                    break;
                default:
                    break;
            }
        });

        if (reloadVirtualFolder)
            await InitializeFolderAsync();
    }

    public async void Receive(RefreshUnreadCountsMessage message)
    {
        if (ActiveFolder?.HandlingFolders.Any(folder => folder.MailAccountId == message.AccountId) != true)
            return;

        await RefreshOtherInboxUnreadCountAsync();
    }

    [RelayCommand]
    private async Task OpenOtherInboxAsync()
        => await SelectFocusedPivotForMailAsync(false);

    async void IRecipient<MailItemNavigationRequested>.Receive(MailItemNavigationRequested message)
    {
        if (message.UniqueMailId == Guid.Empty)
            return;

        var requestVersion = Interlocked.Increment(ref mailNavigationRequestVersion);

        try
        {
            var mailCopy = await _mailService.GetSingleMailItemAsync(message.UniqueMailId).ConfigureAwait(false);
            if (mailCopy is null || requestVersion != Volatile.Read(ref mailNavigationRequestVersion))
                return;

            var isTargetFolderActive = false;
            await ExecuteUIThread(() =>
            {
                isTargetFolderActive = ActiveFolder?.HandlingFolders
                    .Any(folder => folder.Id == mailCopy.FolderId) == true;
            }).ConfigureAwait(false);

            if (requestVersion != Volatile.Read(ref mailNavigationRequestVersion))
                return;

            _logger.Debug("Mail navigation {MailUniqueId}: folder {FolderId} active {IsActive}, focused {IsFocused}, listed {IsListed}",
                message.UniqueMailId, mailCopy.FolderId, isTargetFolderActive, mailCopy.IsFocused, MailCollection.ContainsMailUniqueId(message.UniqueMailId));

            if (isTargetFolderActive)
            {
                // A search that does not list the target would leave the selection pointing at nothing.
                await ExecuteUIThreadAsync(async () =>
                {
                    if (IsInSearchMode && !MailCollection.ContainsMailUniqueId(message.UniqueMailId))
                        await ClearSearchAsync();
                }).ConfigureAwait(false);

                if (!await SelectFocusedPivotForMailAsync(mailCopy.IsFocused).ConfigureAwait(false) ||
                    requestVersion != Volatile.Read(ref mailNavigationRequestVersion))
                {
                    return;
                }

                // An older mail of this folder that the list has not paged in yet (a briefing line, a notification) is
                // added to the list, so it can be selected and read like any other row.
                if (!MailCollection.ContainsMailUniqueId(message.UniqueMailId))
                    await MailCollection.AddLiveAsync(mailCopy, EntityUpdateSource.Server, MatchesActiveListSeed).ConfigureAwait(false);

                Messenger.Send(new SelectMailItemContainerEvent(message.UniqueMailId, message.ScrollToItem));
                return;
            }

            if (mailCopy.AssignedAccount is null || mailCopy.FolderId == Guid.Empty)
            {
                _logger.Warning("Mail navigation target has no assigned account or folder. MailUniqueId: {MailUniqueId}",
                    message.UniqueMailId);
                return;
            }

            // The shell owns account and folder navigation. Its AccountMenuItemExtended handler
            // switches the account, waits for folder initialization, and sends this request again
            // only after the target folder's mail collection is ready.
            Messenger.Send(new AccountMenuItemExtended(mailCopy.FolderId, mailCopy));
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Failed to resolve mail navigation target. MailUniqueId: {MailUniqueId}",
                message.UniqueMailId);
        }
    }

    private async Task<bool> SelectFocusedPivotForMailAsync(bool isFocused)
    {
        FolderPivotViewModel targetPivot = null;
        var pivotChanged = false;

        await ExecuteUIThread(() =>
        {
            targetPivot = PivotFolders.FirstOrDefault(pivot => pivot.IsFocused == isFocused);
            if (targetPivot == null || ReferenceEquals(SelectedFolderPivot, targetPivot))
                return;

            // Mark this pivot as requested before updating the bound selection. The XAML
            // SelectionChanged handler will then leave this reload to the activation flow.
            lastRequestedPivot = targetPivot;
            SelectedFolderPivot = targetPivot;
            pivotChanged = true;
        }).ConfigureAwait(false);

        // A missing focused pivot means this folder does not use Focused/Other filtering.
        return !pivotChanged || await InitializeFolderAsync().ConfigureAwait(false);
    }

    #endregion

    public async void Receive(NewMailSynchronizationRequested message)
        => await ExecuteUIThread(() => { OnPropertyChanged(nameof(CanSynchronize)); });

    protected override async void OnFolderSynchronizationEnabled(IMailItemFolder mailItemFolder)
    {
        var isActiveFolder = false;

        await ExecuteUIThread(() =>
        {
            isActiveFolder = ActiveFolder?.EntityId == mailItemFolder.Id;
            if (!isActiveFolder)
                return;

            ActiveFolder.UpdateFolder(mailItemFolder);

            OnPropertyChanged(nameof(CanSynchronize));
            OnPropertyChanged(nameof(IsFolderSynchronizationEnabled));
            OnPropertyChanged(nameof(IsSynchronizationDisabledNoticeVisible));
        });

        if (isActiveFolder)
        {
            await ExecuteUIThread(() => SyncFolderCommand?.Execute(null));
        }
    }

    public async void Receive(AccountSynchronizerStateChanged message)
        => await CheckIfAccountIsSynchronizingAsync();

    private async Task CheckIfAccountIsSynchronizingAsync()
    {
        bool isAnyAccountSynchronizing = false;
        List<Guid> accountIds = null;

        // Check each account that this page is listing folders from.
        // If any of the synchronizers are synchronizing, we disable sync.

        await ExecuteUIThread(() =>
        {
            accountIds = ActiveFolder?.HandlingFolders
                .Select(a => a.MailAccountId)
                .ToList() ?? [];
        });

        foreach (var accountId in accountIds)
        {
            if (_synchronizationManager.IsAccountSynchronizing(accountId))
            {
                isAnyAccountSynchronizing = true;
                break;
            }
        }

        await ExecuteUIThread(() => { IsAccountSynchronizerInSynchronization = isAnyAccountSynchronizing; });
    }

    public async void Receive(AccountCacheResetMessage message)
    {
        var appliesToActiveFolder = false;

        await ExecuteUIThread(() =>
        {
            appliesToActiveFolder =
                message.Reason is AccountCacheResetReason.ExpiredCache or AccountCacheResetReason.MailAccessDisabled or AccountCacheResetReason.RemoteWipe &&
                ActiveFolder?.HandlingFolders.Any(a => a.MailAccountId == message.AccountId) == true;
        });

        if (!appliesToActiveFolder)
            return;

        // ClearAsync already handles UI threading internally
        await MailCollection.ClearAsync();

        // Turning the mail mode off is the user's own action, so it needs no warning.
        if (message.Reason == AccountCacheResetReason.ExpiredCache)
        {
            await ExecuteUIThread(() =>
            {
                _mailDialogService.InfoBarMessage(Translator.AccountCacheReset_Title, Translator.AccountCacheReset_Message, InfoBarMessageType.Warning);
            });
        }
    }

    protected override void OnDispatcherAssigned()
    {
        base.OnDispatcherAssigned();

        MailCollection.CoreDispatcher = Dispatcher;
        _ = RefreshMailActionResolverAsync();
    }

    public void Receive(AccountMailActionsUpdated message) => _ = RefreshMailActionResolverAsync();

    private async Task RefreshMailActionResolverAsync()
    {
        try
        {
            var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
            var resolver = MailListActionResolver.Create(PreferencesService, accounts);

            await ExecuteUIThread(() => MailActionResolver = resolver);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Failed to refresh mail list action resolver.");
        }
    }

    public void Receive(ThumbnailAdded message)
    {
        _ = MailCollection.UpdateThumbnailsForAddressAsync(message.Email);
    }

    public async void Receive(IntelligenceMetadataChanged message)
    {
        try
        {
            var visibleMails = ((IEnumerable<MailItemViewModel>)MailCollection.Items)
                .Where(item => message.Scope == IntelligenceMetadataChangeScope.DatabaseReset ||
                    item.MailCopy?.AssignedAccount?.Id == message.LocalAccountId)
                .Where(item => message.Scope != IntelligenceMetadataChangeScope.Messages ||
                    (RemoteMessageIdentity.TryCreate(item.MailCopy) is string remoteId && message.RemoteMessageIds.Contains(remoteId)))
                .Select(static item => item.MailCopy)
                .ToArray();

            if (visibleMails.Length == 0)
            {
                return;
            }

            // A local-only reset means the AI Features were turned on or off: read every row again.
            if (message.Scope == IntelligenceMetadataChangeScope.Messages || message.IsLocalOnly)
            {
                await _mailService.HydrateIntelligenceMetadataAsync(visibleMails).ConfigureAwait(false);
            }
            else
            {
                foreach (var mail in visibleMails)
                {
                    mail.IntelligenceMetadata = null;
                }
            }

            await MailCollection.UpdateMailCopiesAsync(
                visibleMails,
                EntityUpdateSource.Server,
                MailCopyChangeFlags.IntelligenceMetadata).ConfigureAwait(false);

            if (message.IsLocalOnly && message.Scope != IntelligenceMetadataChangeScope.Messages)
            {
                await ExecuteUIThread(() =>
                {
                    var canShow = CanShowIntelligenceTiles();
                    foreach (var item in MailCollection.Items)
                        item.CanShowIntelligence = canShow;
                });
            }
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Failed to refresh visible intelligence metadata.");
        }
    }

    public async void Receive(IntelligenceVisibilityChanged message)
    {
        await ExecuteUIThread(() =>
        {
            foreach (var mailItem in ((IEnumerable<MailItemViewModel>)MailCollection.Items).Where(item =>
                item.MailCopy?.AssignedAccount?.Id == message.LocalAccountId))
            {
                mailItem.ApplyIntelligenceVisibility(message.ExcludedIndicatorIds);
            }
        });
    }

    public async void Receive(LanguageChanged message)
    {
        await ExecuteUIThread(() =>
        {
            OnPropertyChanged(nameof(OtherInboxUnreadNoticeText));

            foreach (var mailItem in MailCollection.Items)
            {
                mailItem.RefreshIntelligenceTiles();
            }
        });
    }

    /// <summary>Another surface replaced the search: the search box shows <see cref="SearchQuery"/> and <see cref="CurrentSearchReach"/>.</summary>
    public event EventHandler SearchReplaced;

    /// <summary>Runs a search another surface asked for (voice control), the same way the search box does.</summary>
    public void Receive(MailSearchRequested message)
    {
        _ = ExecuteUIThread(() =>
        {
            if (message.Criteria.ExecutionMode == SearchMode.Smart)
            {
                // The page may still be reading whether Smart Search is available; the sender already knows that it is.
                IsSmartSearchAvailable = true;
                SearchFilters = MailSearchFilters.Empty;
            }

            SetSearchCriteria(message.Criteria, message.Folders);
            SearchReplaced?.Invoke(this, EventArgs.Empty);
            if (PerformSearchCommand.CanExecute(null))
                PerformSearchCommand.Execute(null);
        });
    }
    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        Messenger.Register<MailItemNavigationRequested>(this);
        Messenger.Register<MailSearchRequested>(this);
        Messenger.Register<ActiveMailFolderChangedEvent>(this);
        Messenger.Register<AccountSynchronizationCompleted>(this);
        Messenger.Register<NewMailSynchronizationRequested>(this);
        Messenger.Register<AccountSynchronizerStateChanged>(this);
        Messenger.Register<AccountCacheResetMessage>(this);
        Messenger.Register<ThumbnailAdded>(this);
        Messenger.Register<MailOperationRequested>(this);
        Messenger.Register<UndoableMailActionPackChanged>(this);
        Messenger.Register<RefreshUnreadCountsMessage>(this);
        Messenger.Register<IntelligenceMetadataChanged>(this);
        Messenger.Register<IntelligenceVisibilityChanged>(this);
        Messenger.Register<LanguageChanged>(this);
        Messenger.Register<PreferenceChangedMessage>(this);
        Messenger.Register<AccountMailActionsUpdated>(this);
        AutomaticRepliesNotice.RegisterRecipients();
        Messenger.Register<MailSnoozeChanged>(this);
        Messenger.Register<ScheduledSendChanged>(this);
        Messenger.Register<MailFollowUpChanged>(this);
        Messenger.Register<IgnoredThreadChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<MailItemNavigationRequested>(this);
        Messenger.Unregister<MailSearchRequested>(this);
        Messenger.Unregister<ActiveMailFolderChangedEvent>(this);
        Messenger.Unregister<AccountSynchronizationCompleted>(this);
        Messenger.Unregister<NewMailSynchronizationRequested>(this);
        Messenger.Unregister<AccountSynchronizerStateChanged>(this);
        Messenger.Unregister<AccountCacheResetMessage>(this);
        Messenger.Unregister<ThumbnailAdded>(this);
        Messenger.Unregister<MailOperationRequested>(this);
        Messenger.Unregister<UndoableMailActionPackChanged>(this);
        Messenger.Unregister<RefreshUnreadCountsMessage>(this);
        Messenger.Unregister<IntelligenceMetadataChanged>(this);
        Messenger.Unregister<IntelligenceVisibilityChanged>(this);
        Messenger.Unregister<LanguageChanged>(this);
        Messenger.Unregister<PreferenceChangedMessage>(this);
        Messenger.Unregister<AccountMailActionsUpdated>(this);
        AutomaticRepliesNotice.UnregisterRecipients();
        Messenger.Unregister<MailSnoozeChanged>(this);
        Messenger.Unregister<ScheduledSendChanged>(this);
        Messenger.Unregister<MailFollowUpChanged>(this);
        Messenger.Unregister<IgnoredThreadChanged>(this);
    }

    public async void Receive(MailOperationRequested message)
    {
        var mailItems = message.MailItems?.Count > 0
            ? message.MailItems
            : message.TriggerSource == MailOperationTriggerSource.Idle
                ? SelectedItems
                : [];

        if (mailItems.Count == 0)
        {
            return;
        }

        var mailCopies = mailItems.Select(static item => item.MailCopy);
        var toggleExecution = message.TriggerSource is
            MailOperationTriggerSource.Swipe or
            MailOperationTriggerSource.Idle or
            MailOperationTriggerSource.Hover;
        var package = new MailOperationPreperationRequest(
            message.Operation,
            mailCopies,
            toggleExecution);
        await ExecuteMailOperationAsync(package);
    }

    public async void Receive(UndoableMailActionPackChanged message)
    {
        if (message?.Pack == null || message.Pack.Kind != UndoableActionKind.Mail)
            return;

        await ExecuteUIThread(() =>
        {
            if (message.State == UndoableMailActionPackState.Queued)
            {
                CurrentVisibleUndoMailActionPack = message.Pack;
                UndoMailActionBarTitle = message.Pack.Title;
                UndoMailActionBarSeverity = message.Pack.Severity;
                IsUndoMailActionBarOpen = true;
                return;
            }

            if (CurrentVisibleUndoMailActionPack?.Id != message.Pack.Id)
                return;

            IsUndoMailActionBarOpen = false;
            CurrentVisibleUndoMailActionPack = null;
        });
    }

}
