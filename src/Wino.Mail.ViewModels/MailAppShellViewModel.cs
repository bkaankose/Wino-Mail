using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using MoreLinq;
using MoreLinq.Extensions;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Launch;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Requests.Folder;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Requests;
using Wino.Core.Domain.Messaging.Client.Accounts;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Messages;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.ViewModels;

public partial class MailAppShellViewModel : MailBaseViewModel,
    IMailShellClient,
    IRecipient<MailtoProtocolMessageRequested>,
    IRecipient<UnreadBadgeLaunchNavigationRequested>,
    IRecipient<RefreshUnreadCountsMessage>,
    IRecipient<AccountsMenuRefreshRequested>,
    IRecipient<MergedInboxRenamed>,
    IRecipient<LanguageChanged>,
    IRecipient<AccountLayoutChanged>,
    IRecipient<AccountSynchronizationProgressUpdatedMessage>,
    IRecipient<NavigateAppPreferencesRequested>,
    IRecipient<AccountFolderConfigurationUpdated>,
    IRecipient<AccountRemovedMessage>,
    IRecipient<AccountUpdatedMessage>,
    IRecipient<MailSnoozeChanged>,
    IRecipient<PreferenceChangedMessage>,
    IRecipient<VirtualFoldersChanged>
{
    private const string MailEmptyStateNavigationParameter = IdlePageViewModel.MailEmptyStateParameter;

    #region Menu Items

    [ObservableProperty]
    public partial object SelectedMenuItem { get; set; }

    private IAccountMenuItem latestSelectedAccountMenuItem;

    public MenuItemCollection FooterItems { get; set; }
    public MenuItemCollection MenuItems { get; set; }

    /// <summary>
    /// Menu published to the shell while mail mode is active. Built once and mutated in
    /// place afterwards, so the shell never rebinds while folders come and go.
    /// </summary>
    public ShellMenu ShellMenu { get; private set; }

    private readonly SettingsItem SettingsItem = new SettingsItem();
    private readonly ContactsMenuItem ContactsMenuItem = new ContactsMenuItem();

    public IMenuItem CreateMailMenuItem = new NewMailMenuItem();

    #endregion

    private const string IsActivateStartupLaunchAskedKey = nameof(IsActivateStartupLaunchAskedKey);

    public IStatePersistanceService StatePersistenceService { get; }
    public IPreferencesService PreferencesService { get; }
    public INavigationService NavigationService { get; }
    public WinoApplicationMode Mode => WinoApplicationMode.Mail;
    public IMenuItem CreatePrimaryMenuItem => CreateMailMenuItem;

    private readonly IFolderService _folderService;
    private readonly IUnreadBadgeService _unreadBadgeService;
    private readonly IMailCategoryService _mailCategoryService;
    private readonly IConfigurationService _configurationService;
    private readonly IAccountService _accountService;
    private readonly IContextMenuItemService _contextMenuItemService;
    private readonly IMicrosoftStoreService _storeService;
    private readonly IActivationStateService _activationStateService;
    private readonly INotificationBuilder _notificationBuilder;
    private readonly IWinoRequestDelegator _winoRequestDelegator;
    private readonly WinoRequestCoordinator _requestCoordinator;
    private readonly IMailDialogService _dialogService;
    private readonly IMimeFileService _mimeFileService;
    private readonly IAccountReauthenticationService _accountReauthenticationService;

    private readonly IReaderRuntimeService _readerRuntimeService;
    private readonly IStartupIntegrationService _startupIntegrationService;
    public IPlatformCapabilities PlatformCapabilities { get; }
    private readonly IMailService _mailService;
    private bool _hasRegisteredPersistentRecipients;
    private int _isCreatingNewMail;
    private int _initialShellSynchronizationRequested;
    private readonly SemaphoreSlim _menuRefreshSemaphore = new(1, 1);
    private readonly object _folderNavigationSync = new();
    private IBaseFolderMenuItem _pendingNavigationFolder;
    private TaskCompletionSource<bool> _pendingNavigationCompletion;
    private bool _isPreparedForShellShutdown;

    private readonly SemaphoreSlim accountInitFolderUpdateSlim = new SemaphoreSlim(1);
    private readonly AccountGroupPaneItems _accountGroupItems;
    private readonly AccountTreeExpansionStore _accountTreeExpansion;

    /// <summary>Whether the published menu shows every account as a tree. It follows the preference when the menu is rebuilt.</summary>
    private bool _isTreeMenu;

    private bool IsTreeNavigation => PreferencesService.MailFolderNavigationStyle == MailFolderNavigationStyle.Tree;

    private readonly ISynchronizationManager _synchronizationManager;
    private readonly IMailTransferService _mailTransferService;
    private readonly ISharedMailboxService _sharedMailboxService;
    private readonly IVirtualFolderService _virtualFolderService;

    public MailAppShellViewModel(IMessenger messenger, ISynchronizationManager synchronizationManager, IMailDialogService dialogService,
                             INavigationService navigationService,
                             IMimeFileService mimeFileService,
                             IReaderRuntimeService readerRuntimeService,
                             IStartupIntegrationService startupIntegrationService,
                             IPlatformCapabilities platformCapabilities,
                             IMailService mailService,
                             IMailCategoryService mailCategoryService,
                             IAccountService accountService,
                             AccountGroupExpansionStore accountGroupExpansion,
                             AccountTreeExpansionStore accountTreeExpansion,
                             IContextMenuItemService contextMenuItemService,
                             IMicrosoftStoreService storeService,
                             IPreferencesService preferencesService,
                             IActivationStateService activationStateService,
                             INotificationBuilder notificationBuilder,
                             IWinoRequestDelegator winoRequestDelegator,
                             WinoRequestCoordinator requestCoordinator,
                             IFolderService folderService,
                             IUnreadBadgeService unreadBadgeService,
                             IStatePersistanceService statePersistanceService,
                             IConfigurationService configurationService,
                             IAccountReauthenticationService accountReauthenticationService,
                             IMailTransferService mailTransferService,
                             ISharedMailboxService sharedMailboxService,
                             IVirtualFolderService virtualFolderService,
                             IMailProviderRegistry providers,
                             IMailSnoozeService snoozeService = null) : base(messenger)
    {
        _providers = providers;
        _sharedMailboxService = sharedMailboxService;
        _virtualFolderService = virtualFolderService;
        _snoozeService = snoozeService;
        _synchronizationManager = synchronizationManager;
        _mailTransferService = mailTransferService;
        StatePersistenceService = statePersistanceService;

        PreferencesService = preferencesService;
        _dialogService = dialogService;
        NavigationService = navigationService;

        _configurationService = configurationService;
        _mimeFileService = mimeFileService;
        _readerRuntimeService = readerRuntimeService;
        _startupIntegrationService = startupIntegrationService;
        PlatformCapabilities = platformCapabilities;
        _mailService = mailService;
        _mailCategoryService = mailCategoryService;
        _folderService = folderService;
        _unreadBadgeService = unreadBadgeService;
        _accountService = accountService;
        _contextMenuItemService = contextMenuItemService;
        _storeService = storeService;
        _activationStateService = activationStateService;
        _notificationBuilder = notificationBuilder;
        _winoRequestDelegator = winoRequestDelegator;
        _requestCoordinator = requestCoordinator;
        _accountReauthenticationService = accountReauthenticationService;
        _accountGroupItems = new AccountGroupPaneItems(accountGroupExpansion, () => Dispatcher);
        _accountTreeExpansion = accountTreeExpansion;
    }

    protected override void OnDispatcherAssigned()
    {
        base.OnDispatcherAssigned();

        _isPreparedForShellShutdown = false;
        MenuItems = new MenuItemCollection();
        FooterItems = new MenuItemCollection();
        ShellMenu = new ShellMenu
        {
            Items = MenuItems,
            FooterItems = FooterItems,
            HandlesSelection = true
        };
    }

    public IEnumerable<FolderOperationMenuItem> GetFolderContextMenuActions(IBaseFolderMenuItem folder)
    {
        if (folder is VirtualFolderMenuItem virtualFolderMenuItem)
            return GetVirtualFolderContextMenuActions(virtualFolderMenuItem);

        if (folder == null || folder.SpecialFolderType == SpecialFolderType.Category || folder.SpecialFolderType == SpecialFolderType.More)
            return default;

        if (GetSharedMailboxContainer(folder) is { } container)
            return _contextMenuItemService.GetSharedMailboxContextMenuActions(container.IsSticky, PlatformCapabilities.SharedMailboxSettings);

        if (!folder.IsSelectable)
            return default;

        // A shared folder offers what its known rights allow (RFC 4314: x renames and deletes, k creates subfolders).
        var sharedFolders = folder.HandlingFolders.Where(handlingFolder => handlingFolder.Scope != MailFolderScope.Personal).ToList();
        var canRenameAndDelete = sharedFolders.All(sharedFolder => sharedFolder.HasKnownRight('x'));
        var canCreateSubFolder = sharedFolders.All(sharedFolder => sharedFolder.HasKnownRight('k'));
        var canEmpty = folder.HandlingFolders.All(handlingFolder => handlingFolder.MyRights == null || (handlingFolder.HasKnownRight('t') && handlingFolder.HasKnownRight('e')));

        return _contextMenuItemService.GetFolderContextMenuActions(folder.IsSticky, folder.IsSystemFolder, canRenameAndDelete, canCreateSubFolder, canEmpty);
    }

    /// <summary>The container of a shared mailbox added to the account, when the menu item is that mailbox's node.</summary>
    private static MailItemFolder GetSharedMailboxContainer(IBaseFolderMenuItem folder)
        => folder is IFolderMenuItem
           && folder.HandlingFolders?.FirstOrDefault() is MailItemFolder { IsSharedMailboxContainer: true } container
            ? container
            : null;

    private async Task CreateFooterItemsAsync(bool showNotification = false)
    {
        await ExecuteUIThread(() =>
        {
            FooterItems.Clear();
        }).ConfigureAwait(false);
    }

    private void ApplySynchronizationProgress(IAccountMenuItem accountMenuItem, SynchronizationProgressCategory category)
    {
        AccountSynchronizationProgress progress;

        try
        {
            progress = _synchronizationManager.GetSynchronizationProgress(
                accountMenuItem.HoldingAccounts.First().Id,
                category);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        accountMenuItem.ApplySynchronizationProgress(progress);
    }

    private async Task LoadAccountsAsync()
    {
        // First clear all account menu items.
        await ExecuteUIThread(() =>
            MenuItems.RemoveRange(MenuItems.Where(a => a is IAccountMenuItem or AccountGroupMenuItem).ToList()))
            .ConfigureAwait(false);

        var accounts = await GetMailEnabledAccountsAsync().ConfigureAwait(false);
        var groups = await _accountService.GetAccountGroupsAsync().ConfigureAwait(false);
        var layout = AccountLayoutBuilder.Build(accounts, groups);
        var isTree = IsTreeNavigation;

        List<IMenuItem> entries = [];
        await ExecuteUIThread(() => entries = _accountGroupItems.Build(layout, CreateAccountAreaMenuItem)).ConfigureAwait(false);

        List<IMenuItem> treeVirtualFolders = [];

        if (isTree)
        {
            var virtualFolders = await LoadVirtualFoldersAsync().ConfigureAwait(false);

            await PopulateFolderTreeAsync(entries, virtualFolders).ConfigureAwait(false);
            treeVirtualFolders = CreateTreeVirtualFolderBlock(virtualFolders);
        }

        await ExecuteUIThread(() =>
        {
            _isTreeMenu = isTree;

            if (treeVirtualFolders.Count > 0)
            {
                MenuItems.AddRange(treeVirtualFolders);
                MenuItems.Add(new SeperatorItem());
            }

            foreach (var entry in entries)
            {
                MenuItems.Add(entry);
            }

            // Re-assign latest selected account menu item for containers to reflect changes better.
            // Also , this will ensure that the latest selected account is still selected after re-creation.
            if (latestSelectedAccountMenuItem != null &&
                TryGetLoadedAccountMenuItem(
                    latestSelectedAccountMenuItem.EntityId.GetValueOrDefault(),
                    out IAccountMenuItem foundLatestSelectedAccountMenuItem))
            {
                foundLatestSelectedAccountMenuItem.IsSelected = true;
            }
        }).ConfigureAwait(false);
    }

    private IMenuItem CreateAccountAreaMenuItem(AccountLayoutEntry entry)
    {
        if (entry.Kind == AccountLayoutEntryKind.Group)
        {
            // A group that keeps folders separate is drawn as a group row holding its account rows.
            if (entry.Group is not { CombineFolders: true } mergedInbox)
                return null;

            var members = entry.GetAccounts();
            var mergedAccountMenuItem = new MergedAccountMenuItem(mergedInbox, members, null);

            foreach (var mergedAccount in members)
            {
                var accountMenuItem = new AccountMenuItem(mergedAccount, mergedAccountMenuItem);
                ApplySynchronizationProgress(accountMenuItem, SynchronizationProgressCategory.Mail);
                mergedAccountMenuItem.SubMenuItems.Add(accountMenuItem);
            }

            mergedAccountMenuItem.RefreshSynchronizationProgress();

            return mergedAccountMenuItem;
        }

        if (entry.Account is not { } account)
            return null;

        var singleAccountMenuItem = new AccountMenuItem(account, null);
        ApplySynchronizationProgress(singleAccountMenuItem, SynchronizationProgressCategory.Mail);

        return singleAccountMenuItem;
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters);

    private TaskCompletionSource _navigationInitialization = CompletedNavigationInitialization();

    private static TaskCompletionSource CompletedNavigationInitialization()
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        completed.SetResult();
        return completed;
    }

    /// <summary>
    /// Completes when the latest mode activation has rebuilt the menu and run its launch navigation. A page opened
    /// before then (a draft, a search) is replaced by the default Inbox navigation.
    /// </summary>
    public Task NavigationInitialization => _navigationInitialization.Task;

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        var initialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _navigationInitialization = initialization;
        try
        {
            await InitializeNavigationCoreAsync(parameters);
        }
        finally
        {
            initialization.TrySetResult();
        }
    }

    private async Task InitializeNavigationCoreAsync(object? parameters)
    {
        if (!_hasRegisteredPersistentRecipients)
        {
            RegisterRecipients();
            _hasRegisteredPersistentRecipients = true;
        }

        var activationContext = parameters as ShellModeActivationContext;
        var shouldRunStartupFlows = (activationContext?.IsInitialActivation ?? true) &&
                                    activationContext?.SuppressStartupFlows != true;
        var isModeReactivation = activationContext?.IsInitialActivation == false;
        var hasExistingAccountMenuItems = MenuItems?.GetAccountAreaItems().OfType<IAccountMenuItem>().Any() == true;

        await CreateFooterItemsAsync(true);

        if (!hasExistingAccountMenuItems)
        {
            await RecreateMenuItemsAsync();
        }
        else if (isModeReactivation)
        {
            // Folder navigation is changed in Settings, where this ViewModel does not listen, so the rebuild for a
            // new style happens here and keeps the selected folder like a live switch does.
            var (selectedFolderId, selectedVirtualFolderId) = _isTreeMenu != IsTreeNavigation
                ? await GetSelectedFolderIdsAsync()
                : (null, null);

            await RecreateMenuItemsAsync();
            await RestoreSelectedAccountAfterMenuRefreshAsync(true, selectedFolderId, selectedVirtualFolderId);
        }

        var shouldProcessDefaultLaunch = !isModeReactivation || !hasExistingAccountMenuItems;

        await RefreshAccountSynchronizationProgressAsync();
        await ProcessLaunchOptionsAsync(activationContext?.Parameter as MailFolderLaunchRequest, shouldProcessDefaultLaunch);
        await HandlePendingShareRequestAsync();
        await ValidateReaderRuntimeAsync();

        if (shouldRunStartupFlows &&
            !Debugger.IsAttached &&
            Interlocked.Exchange(ref _initialShellSynchronizationRequested, 1) == 0)
        {
            await ForceAllAccountSynchronizationsAsync();
        }

        if (shouldRunStartupFlows)
        {
            // Not awaited: the first synchronization of a new account and the pages an activation opens wait for this
            // initialization, and the question can stay unanswered for hours.
            _ = AskEnableStartupLaunchAsync();
        }
    }

    private async Task RefreshAccountSynchronizationProgressAsync()
    {
        await ExecuteUIThread(() =>
        {
            foreach (var accountMenuItem in MenuItems.GetAllAccountMenuItems().OfType<AccountMenuItem>().ToList())
            {
                ApplySynchronizationProgress(accountMenuItem, SynchronizationProgressCategory.Mail);
            }

            foreach (var mergedAccountMenuItem in MenuItems.GetAccountAreaItems().OfType<MergedAccountMenuItem>().ToList())
            {
                mergedAccountMenuItem.RefreshSynchronizationProgress();
            }

            RefreshShellSynchronizationState();
        });
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);

        _hasRegisteredPersistentRecipients = false;
    }

    private async Task ValidateReaderRuntimeAsync()
    {
        var isRuntimeAvailable = await _readerRuntimeService.IsAvailableAsync();

        if (!isRuntimeAvailable)
        {
            await ExecuteUIThread(() => _notificationBuilder.CreateReaderRuntimeMissingNotification());
        }
    }

    public void PrepareForShellShutdown()
    {
        if (_isPreparedForShellShutdown)
            return;

        _isPreparedForShellShutdown = true;

        lock (_folderNavigationSync)
        {
            _pendingNavigationCompletion?.TrySetResult(false);
            _pendingNavigationCompletion = null;
            _pendingNavigationFolder = null;
        }

        if (_hasRegisteredPersistentRecipients)
        {
            UnregisterRecipients();
            _hasRegisteredPersistentRecipients = false;
        }

        latestSelectedAccountMenuItem = null;
        SelectedMenuItem = null;

        MenuItems?.Clear();
        FooterItems?.Clear();
        ShellMenu = null;
    }

    private async Task AskEnableStartupLaunchAsync()
    {
        try
        {
            await MakeSureEnableStartupLaunchAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not ask to start Wino at sign-in.");
        }
    }

    private async Task MakeSureEnableStartupLaunchAsync()
    {
        if (!PlatformCapabilities.StartupIntegration)
            return;

        if (!_configurationService.Get<bool>(IsActivateStartupLaunchAskedKey, false))
        {
            var currentBehavior = await _startupIntegrationService.GetCurrentBehaviorAsync();

            // User somehow already enabled Wino before the first launch.
            if (currentBehavior == StartupBehaviorResult.Enabled)
            {
                _configurationService.Set(IsActivateStartupLaunchAskedKey, true);
                return;
            }

            bool isAccepted = await _dialogService.ShowWinoCustomMessageDialogAsync(Translator.DialogMessage_EnableStartupLaunchTitle,
                                                                                   Translator.DialogMessage_EnableLaunchAtSignInMessage,
                                                                                   Translator.Buttons_Yes,
                                                                                   WinoCustomMessageDialogIcon.Information,
                                                                                   Translator.Buttons_No);

            bool shouldDisplayLaterOnMessage = !isAccepted;

            if (isAccepted)
            {
                var behavior = await _startupIntegrationService.SetEnabledAsync(true);

                shouldDisplayLaterOnMessage = behavior != StartupBehaviorResult.Enabled;
            }

            if (shouldDisplayLaterOnMessage)
            {
                await _dialogService.ShowWinoCustomMessageDialogAsync(Translator.DialogMessage_EnableStartupLaunchTitle,
                                                                    Translator.DialogMessage_EnableStartupLaunchDeniedMessage,
                                                                    Translator.Buttons_Close,
                                                                    WinoCustomMessageDialogIcon.Information);
            }

            _configurationService.Set(IsActivateStartupLaunchAskedKey, true);
        }
    }


    private async Task ForceAllAccountSynchronizationsAsync()
    {
        // Run Inbox synchronization for all accounts on startup.
        var accounts = await GetMailEnabledAccountsAsync();

        foreach (var account in accounts)
        {
            var options = new MailSynchronizationOptions()
            {
                AccountId = account.Id,
                Type = MailSynchronizationType.FullFolders
            };

            Messenger.Send(new NewMailSynchronizationRequested(options));
        }
    }

    // Navigate to startup account's Inbox.
    private async Task ProcessLaunchOptionsAsync(MailFolderLaunchRequest mailFolderLaunchRequest = null, bool processDefaultLaunch = true)
    {
        try
        {
            if (mailFolderLaunchRequest != null &&
                await TryProcessMailFolderLaunchRequestAsync(mailFolderLaunchRequest))
            {
                return;
            }

            // Check whether we have saved navigation item from toast.

            bool hasToastActivation = _activationStateService.LaunchParameter != null;

            if (hasToastActivation)
            {
                if (_activationStateService.LaunchParameter is AccountMenuItemExtended accountExtendedMessage)
                {
                    // Find the account that this folder and mail belongs to.
                    var account = await _mailService.GetMailAccountByUniqueIdAsync(accountExtendedMessage.NavigateMailItem.UniqueId);

                    if (account != null && MenuItems.TryGetAccountMenuItem(account.Id, out IAccountMenuItem accountMenuItem))
                    {
                        await ChangeLoadedAccountAsync(accountMenuItem);

                        Messenger.Send(accountExtendedMessage);

                        _activationStateService.LaunchParameter = null;
                    }
                    else
                    {
                        await ProcessLaunchDefaultAsync();
                    }
                }
            }
            else
            {
                bool hasMailtoActivation = _activationStateService.MailToUri != null;

                if (hasMailtoActivation)
                {
                    // mailto activation. Create new mail with specific delivered address as receiver.

                    Messenger.Send(new MailtoProtocolMessageRequested());
                }
                else
                {
                    if (!processDefaultLaunch)
                    {
                        Log.Debug("Skipping default mail launch navigation during mode reactivation. Selected item: {SelectedMenuItem}, latest account: {LatestAccount}",
                            SelectedMenuItem,
                            latestSelectedAccountMenuItem);

                        return;
                    }

                    // Use default startup extending.
                    await ProcessLaunchDefaultAsync();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to process launch options.");
        }
    }

    private async Task<bool> TryProcessMailFolderLaunchRequestAsync(MailFolderLaunchRequest request)
    {
        try
        {
            if (await NavigateToMailEmptyStateIfNeededAsync())
                return true;

            var account = await _accountService.GetAccountAsync(request.AccountId);
            if (account == null || !account.IsMailAccessGranted)
                return false;

            if (!MenuItems.TryGetAccountMenuItem(request.AccountId, out IAccountMenuItem accountMenuItem))
            {
                await RecreateMenuItemsAsync();
            }

            if (!MenuItems.TryGetAccountMenuItem(request.AccountId, out accountMenuItem))
            {
                Log.Warning("Jump list account {AccountId} could not be found in menu items.", request.AccountId);
                return false;
            }

            if (latestSelectedAccountMenuItem != accountMenuItem)
            {
                await ChangeLoadedAccountAsync(accountMenuItem, false);
            }

            if (MenuItems.TryGetFolderMenuItem(request.FolderId, out IBaseFolderMenuItem folderMenuItem))
            {
                folderMenuItem.Expand();
                await NavigateFolderAsync(folderMenuItem);
                return true;
            }

            Log.Warning("Jump list folder {FolderId} could not be found for account {AccountId}.", request.FolderId, request.AccountId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to process jump list folder activation.");
        }

        return false;
    }

    private async Task ProcessLaunchDefaultAsync()
    {
        if (await NavigateToMailEmptyStateIfNeededAsync())
            return;

        if (await TryNavigateToUnreadBadgeLocationAsync())
            return;

        // The startup entity is an account, merged inbox, account group or virtual folder id kept in local settings. It is
        // missing when those settings were not carried over with the database (restored or seeded data), and
        // stale when the entity was removed; both open the first account instead of the welcome page.
        var startupEntityMenuItem = PreferencesService.StartupEntityId is { } startupEntityId
            ? MenuItems.FindAccountAreaItem(startupEntityId)
            : null;

        if (startupEntityMenuItem != null)
        {
            startupEntityMenuItem.Expand();

            if (startupEntityMenuItem is IAccountMenuItem startupAccountMenuItem)
            {
                await ChangeLoadedAccountAsync(startupAccountMenuItem);
            }

            return;
        }

        if (PreferencesService.StartupEntityId is { } startupVirtualFolderId &&
            await TryNavigateToStartupVirtualFolderAsync(startupVirtualFolderId))
            return;

        var firstMailAccountMenuItem = MenuItems.GetAccountAreaItems().OfType<IAccountMenuItem>().FirstOrDefault();
        if (firstMailAccountMenuItem != null)
        {
            firstMailAccountMenuItem.Expand();
            await ChangeLoadedAccountAsync(firstMailAccountMenuItem);
        }
        else
        {
            NavigateToWelcomeWizard();
        }
    }

    /// <summary>
    /// Opens whatever produced the taskbar badge, but only when a single account owns the whole badge.
    /// Anything ambiguous or unreachable falls back to the configured startup item.
    /// </summary>
    private async Task<bool> TryNavigateToUnreadBadgeLocationAsync()
    {
        if (!SettingAvailability.IsAvailable(PlatformSetting.BadgeLaunchNavigation, PlatformCapabilities) ||
            !PreferencesService.IsTaskbarBadgeLaunchNavigationEnabled)
            return false;

        try
        {
            var snapshot = await _unreadBadgeService.GetSnapshotAsync().ConfigureAwait(false);
            var contributors = snapshot.TaskbarContributors;

            // No unread mail, or more than one account behind the badge: there is no single destination.
            if (contributors.Count != 1)
                return false;

            var contributor = contributors[0];
            var unreadFolders = contributor.UnreadContributions;

            // One folder is the folder itself. Several folders in the same account resolve to its Inbox.
            var targetFolderId = unreadFolders.Count == 1
                ? unreadFolders[0].FolderId
                : (await _folderService.GetSpecialFolderByAccountIdAsync(contributor.AccountId, SpecialFolderType.Inbox).ConfigureAwait(false))?.Id;

            if (targetFolderId == null)
                return false;

            IAccountMenuItem accountMenuItem = null;

            await ExecuteUIThread(() => MenuItems.TryGetAccountMenuItem(contributor.AccountId, out accountMenuItem));

            if (accountMenuItem == null)
                return false;

            // The menu only holds the loaded account's folders, so the badge account must be loaded before its folder can be found.
            if (latestSelectedAccountMenuItem != accountMenuItem)
            {
                await ChangeLoadedAccountAsync(accountMenuItem, navigateInbox: false).ConfigureAwait(false);
            }

            IBaseFolderMenuItem targetFolderMenuItem = null;

            await ExecuteUIThread(() =>
            {
                accountMenuItem.Expand();

                if (_isTreeMenu)
                    RevealTreeAccount(accountMenuItem);

                MenuItems.TryGetFolderMenuItem(targetFolderId.Value, out targetFolderMenuItem);
            });

            if (targetFolderMenuItem == null)
            {
                await NavigateInboxAsync(accountMenuItem).ConfigureAwait(false);
                return true;
            }

            await ExecuteUIThread(() => targetFolderMenuItem.Expand());
            await NavigateFolderAsync(targetFolderMenuItem);

            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open the unread badge location on launch.");

            return false;
        }
    }

    public async Task NavigateFolderAsync(IBaseFolderMenuItem baseFolderMenuItem, TaskCompletionSource<bool> folderInitAwaitTask = null)
    {
        if (baseFolderMenuItem == null)
            return;

        // In the tree any account's folder can be selected; new mail, synchronization and the selected accounts follow it.
        if (_isTreeMenu)
        {
            await ExecuteUIThread(() =>
            {
                if (FindOwningAccountMenuItem(baseFolderMenuItem) is { } owningAccountMenuItem &&
                    !ReferenceEquals(owningAccountMenuItem, latestSelectedAccountMenuItem))
                {
                    SetLoadedAccount(owningAccountMenuItem);
                }
            });
        }

        Task<bool> existingNavigationTask = null;
        TaskCompletionSource<bool> supersededCompletion = null;
        lock (_folderNavigationSync)
        {
            if (ReferenceEquals(_pendingNavigationFolder, baseFolderMenuItem))
            {
                existingNavigationTask = _pendingNavigationCompletion?.Task;
            }
            else if (ReferenceEquals(SelectedMenuItem, baseFolderMenuItem) &&
                     _pendingNavigationCompletion == null)
            {
                folderInitAwaitTask?.TrySetResult(true);
                return;
            }
            else
            {
                supersededCompletion = _pendingNavigationCompletion;
                folderInitAwaitTask ??= new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingNavigationFolder = baseFolderMenuItem;
                _pendingNavigationCompletion = folderInitAwaitTask;
            }
        }

        if (existingNavigationTask != null)
        {
            var existingResult = await existingNavigationTask;
            folderInitAwaitTask?.TrySetResult(existingResult);
            return;
        }

        supersededCompletion?.TrySetResult(false);

        var navigationSucceeded = false;
        await ExecuteUIThread(() =>
        {
            SelectedMenuItem = baseFolderMenuItem;
            baseFolderMenuItem.IsSelected = true;

            var args = new NavigateMailFolderEventArgs(baseFolderMenuItem, folderInitAwaitTask);

            navigationSucceeded = NavigationService.Navigate(
                WinoPage.MailListPage,
                args,
                NavigationReferenceFrame.InnerShellFrame);

            UpdateWindowTitleForFolder(baseFolderMenuItem);
        });

        if (!navigationSucceeded)
        {
            folderInitAwaitTask.TrySetResult(false);
        }

        await folderInitAwaitTask.Task;

        lock (_folderNavigationSync)
        {
            if (ReferenceEquals(_pendingNavigationCompletion, folderInitAwaitTask))
            {
                _pendingNavigationFolder = null;
                _pendingNavigationCompletion = null;
            }
        }
    }

    private void UpdateWindowTitleForFolder(IBaseFolderMenuItem folder)
    {
        StatePersistenceService.CoreWindowTitle = string.IsNullOrEmpty(folder.AssignedAccountName)
            ? folder.FolderName
            : $"{folder.AssignedAccountName} - {folder.FolderName}";
    }

    private void UpdateWindowTitle(string title)
    {
        StatePersistenceService.CoreWindowTitle = title;
    }

    private async Task NavigateSpecialFolderAsync(MailAccount account, SpecialFolderType specialFolderType, bool extendAccountMenu)
    {
        try
        {
            if (account == null) return;

            if (!MenuItems.TryGetAccountMenuItem(account.Id, out IAccountMenuItem accountMenuItem)) return;

            // First make sure to navigate to the given accounnt.

            if (latestSelectedAccountMenuItem != accountMenuItem)
            {
                await ChangeLoadedAccountAsync(accountMenuItem, false);
            }

            // Account folders are already initialized.
            // Try to find the special folder menu item and navigate to it.

            if (latestSelectedAccountMenuItem is IMergedAccountMenuItem latestMergedAccountMenuItem)
            {
                if (MenuItems.TryGetMergedAccountSpecialFolderMenuItem(latestSelectedAccountMenuItem.EntityId.Value, specialFolderType, out IBaseFolderMenuItem mergedFolderMenuItem))
                {
                    await NavigateFolderAsync(mergedFolderMenuItem);
                }
            }
            else if (latestSelectedAccountMenuItem is IAccountMenuItem latestAccountMenuItem)
            {
                if (MenuItems.TryGetSpecialFolderMenuItem(account.Id, specialFolderType, out FolderMenuItem rootFolderMenuItem))
                {
                    await NavigateFolderAsync(rootFolderMenuItem);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to navigate to Inbox.");
        }
    }

    public List<MailCopy> GetMailsToMove(IBaseFolderMenuItem targetFolderMenuItem, IEnumerable<MailCopy> items)
        => MailDropRules.MailsFor(targetFolderMenuItem, items, _mailTransferService.MayReceiveMovedMail);

    /// <summary>
    /// Performs move operation for given items to target folder.
    /// Used with drag and drop from Shell.
    /// </summary>
    /// <param name="items">Items to move.</param>
    /// <param name="targetFolderMenuItem">Folder menu item to move to. Can be merged folder as well.</param>
    public async Task PerformMoveOperationAsync(IEnumerable<MailCopy> items, IBaseFolderMenuItem targetFolderMenuItem)
    {
        if (!items.Any() || targetFolderMenuItem == null) return;

        // User dropped mails to merged account folder.
        if (targetFolderMenuItem is IMergedAccountFolderMenuItem mergedAccountFolderMenuItem)
        {
            // Mail items must be grouped by their account and move
            // operation should be targeted towards that account's special type.
            // Multiple move packages will be created if there are multiple accounts.

            var folderSpecialType = mergedAccountFolderMenuItem.SpecialFolderType;

            var groupedByAccount = items.GroupBy(a => a.AssignedAccount.Id);

            foreach (var group in groupedByAccount)
            {
                var accountId = group.Key;

                // Find the target folder for this account.
                var handlingAccountFolder = mergedAccountFolderMenuItem.HandlingFolders.FirstOrDefault(a => a.MailAccountId == accountId);

                if (handlingAccountFolder == null)
                {
                    Log.Warning("Failed to find the account in the merged account folder menu item for account id {AccountId}", accountId);
                    continue;
                }

                var package = new MailOperationPreperationRequest(MailOperation.Move, group, false, handlingAccountFolder);
                await _requestCoordinator.ExecuteMailOperationAsync(package);
            }
        }
        else if (targetFolderMenuItem is IFolderMenuItem singleFolderMenuItem)
        {
            // User dropped mails to a single folder.
            // Create a single move package for this folder.

            var package = new MailOperationPreperationRequest(MailOperation.Move, items, false, targetFolderMenuItem.HandlingFolders.First());

            await _requestCoordinator.ExecuteMailOperationAsync(package);
        }
    }

    public List<MailCopy> GetMailsToMoveToAccount(IAccountMenuItem targetAccountMenuItem, IEnumerable<MailCopy> items)
        => MailDropRules.MailsForAccount(targetAccountMenuItem, items, _mailTransferService.MayReceiveMovedMail);

    public async Task MoveMailsToAccountAsync(IEnumerable<MailCopy> items, IAccountMenuItem targetAccountMenuItem)
    {
        var mails = GetMailsToMoveToAccount(targetAccountMenuItem, items);
        if (mails.Count == 0 || targetAccountMenuItem is not AccountMenuItem { Parameter: { } targetAccount })
            return;

        try
        {
            var moveTargets = await _mailTransferService.GetMoveTargetsAsync(mails[0].AssignedAccount.Id, displayShape: false);
            var accountFolders = moveTargets.FirstOrDefault(folder => folder.IsContainer && folder.Id == targetAccount.Id)?.ChildFolders;

            if (accountFolders == null || accountFolders.Count == 0)
            {
                _requestCoordinator.ShowMailOperationError(new InvalidMoveTargetException(InvalidMoveTargetReason.CrossAccountNotSupported));
                return;
            }

            var targetFolder = await _dialogService.ShowMoveMailFolderDialogAsync(accountFolders);
            if (targetFolder == null)
                return;

            await _requestCoordinator.ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.Move, mails, false, targetFolder));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to move mails to account {AccountId}.", targetAccount.Id);
            _requestCoordinator.ShowMailOperationError(ex);
        }
    }

    public async Task PerformFolderOperationAsync(FolderOperation operation, IBaseFolderMenuItem folderMenuItem)
    {
        if (folderMenuItem == null)
            return;

        // A virtual folder owns no folder: its actions change only the virtual folder and never reach the folder requests.
        if (folderMenuItem is VirtualFolderMenuItem virtualFolderMenuItem)
        {
            await PerformVirtualFolderOperationAsync(operation, virtualFolderMenuItem);
            return;
        }

        // The node of a shared mailbox is the mailbox, not a folder: its actions never reach the generic folder requests.
        if (GetSharedMailboxContainer(folderMenuItem) is { } container)
        {
            await PerformSharedMailboxOperationAsync(operation, container);
            return;
        }

        // Ask confirmation for cleaning up the folder.
        if (operation == FolderOperation.Empty)
        {
            var result = await _dialogService.ShowConfirmationDialogAsync(Translator.DialogMessage_CleanupFolderMessage, Translator.DialogMessage_CleanupFolderTitle, Translator.Buttons_Yes);

            if (!result) return;
        }

        foreach (var folder in folderMenuItem.HandlingFolders)
        {
            if (folder is MailItemFolder realFolder)
            {
                var folderPrepRequest = new FolderOperationPreperationRequest(operation, realFolder);

                await _requestCoordinator.ExecuteFolderOperationAsync(folderPrepRequest);
            }
        }

        // Refresh the pins.
        if (operation == FolderOperation.Pin || operation == FolderOperation.Unpin)
        {
            Messenger.Send(new AccountsMenuRefreshRequested(true));
        }
    }

    private async Task PerformSharedMailboxOperationAsync(FolderOperation operation, MailItemFolder container)
    {
        try
        {
            switch (operation)
            {
                case FolderOperation.Pin:
                case FolderOperation.Unpin:
                    var pinResult = await _requestCoordinator.ExecuteFolderOperationAsync(new FolderOperationPreperationRequest(operation, container));
                    if (pinResult.Error == null)
                        Messenger.Send(new AccountsMenuRefreshRequested(true));
                    break;
                case FolderOperation.CreateSubFolder:
                    await _requestCoordinator.ExecuteFolderOperationAsync(new FolderOperationPreperationRequest(operation, container));
                    break;
                case FolderOperation.Rename:
                    await RenameSharedMailboxAsync(container);
                    break;
                case FolderOperation.MarkAllAsRead:
                    var inbox = await _folderService.GetSpecialFolderInMailboxAsync(container, SpecialFolderType.Inbox);
                    if (inbox == null)
                    {
                        Log.Warning("Mark all as read skipped a shared mailbox of account {AccountId}: it has no Inbox yet.", container.MailAccountId);
                        return;
                    }

                    await _requestCoordinator.ExecuteFolderOperationAsync(new FolderOperationPreperationRequest(FolderOperation.MarkAllAsRead, inbox));
                    break;
                case FolderOperation.ManageSharedMailbox when PlatformCapabilities.SharedMailboxSettings:
                    var owner = await _accountService.GetAccountAsync(container.MailAccountId);
                    if (owner == null)
                        return;

                    NavigationService.ChangeApplicationMode(WinoApplicationMode.Settings, new ShellModeActivationContext
                    {
                        Parameter = new SettingsPageActivationContext(
                            WinoPage.SharedMailboxesPage,
                            Common.SettingsPageViewModel.CreateAccountPageRoute(owner, Translator.SharedMailboxes_Title, WinoPage.SharedMailboxesPage, AccountDetailsTab.Mail)),
                        SuppressStartupFlows = true
                    });
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Shared mailbox action {Operation} failed for account {AccountId}.", operation, container.MailAccountId);
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

    /// <summary>Renames the mailbox on this device only; the server's folders keep their names.</summary>
    private async Task RenameSharedMailboxAsync(MailItemFolder container)
    {
        var mailboxes = await _sharedMailboxService.GetSharedMailboxesAsync(container.MailAccountId);
        var mailbox = mailboxes.Find(item => string.Equals(item.Address?.Trim(), container.MailboxAddress.Trim(), StringComparison.OrdinalIgnoreCase));

        if (mailbox == null)
        {
            Log.Warning("Rename skipped a shared mailbox node of account {AccountId}: its mailbox is not stored.", container.MailAccountId);
            return;
        }

        var currentName = string.IsNullOrWhiteSpace(mailbox.DisplayName) ? container.ResolvedDisplayName : mailbox.DisplayName;
        var newName = await _dialogService.ShowTextInputDialogAsync(currentName,
                                                                    Translator.SharedMailboxes_RenameTitle,
                                                                    Translator.SharedMailboxes_RenameDescription,
                                                                    Translator.Buttons_Save);

        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName.Trim(), currentName, StringComparison.Ordinal))
            return;

        await _sharedMailboxService.RenameSharedMailboxAsync(mailbox.Id, newName.Trim());
    }

    public async Task MarkAccountInboxesAsReadAsync(IAccountMenuItem accountMenuItem)
    {
        if (accountMenuItem?.HoldingAccounts == null)
            return;

        foreach (var account in accountMenuItem.HoldingAccounts.ToList())
        {
            try
            {
                var inbox = await _folderService.GetSpecialFolderByAccountIdAsync(account.Id, SpecialFolderType.Inbox);
                if (inbox == null)
                {
                    Log.Warning("Mark all as read skipped account {AccountId}: no Inbox folder is configured.", account.Id);
                    continue;
                }

                await _requestCoordinator.ExecuteFolderOperationAsync(new FolderOperationPreperationRequest(FolderOperation.MarkAllAsRead, inbox));
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to mark the Inbox of account {AccountId} as read.", account.Id);
            }
        }
    }

    public async Task CreateRootFolderAsync(IAccountMenuItem accountMenuItem)
    {
        var account = accountMenuItem?.HoldingAccounts?.FirstOrDefault();
        if (account == null)
            return;

        var folderName = await _dialogService.ShowTextInputDialogAsync(
            string.Empty,
            Translator.AccountContextMenu_CreateFolder,
            Translator.DialogMessage_CreateFolderMessage,
            Translator.Buttons_Create);

        if (string.IsNullOrWhiteSpace(folderName))
            return;

        var placeholderFolder = new MailItemFolder
        {
            MailAccountId = account.Id
        };

        try
        {
            await _winoRequestDelegator.ExecuteAsync(
                account.Id,
                new IRequestBase[] { new CreateRootFolderRequest(placeholderFolder, folderName.Trim()) });
        }
        catch (AppLockedException ex)
        {
            _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, ex.Message, InfoBarMessageType.Warning);
        }
    }

    public Task HandleAccountAttentionAsync(MailAccount account)
        => FixAccountIssuesAsync(account);

    private void TriggerFullSynchronization(MailAccount account)
    {
        Messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
        {
            AccountId = account.Id,
            Type = MailSynchronizationType.FullFolders
        }));

        if (account.IsCalendarAccessGranted)
        {
            Messenger.Send(new NewCalendarSynchronizationRequested(new CalendarSynchronizationOptions
            {
                AccountId = account.Id,
                Type = CalendarSynchronizationType.CalendarEvents
            }));
        }
    }

    private async Task FixAccountIssuesAsync(MailAccount account)
    {
        try
        {
            // Expired Gmail/Outlook credentials and enabled contacts or To Do waiting for provider
            // consent share one sign-in. Sign-in alone leaves a restored account without its profile
            // picture, folders, aliases and non-mail data, so the post-authentication work of
            // account setup is replayed too.
            if (account.CanBeFixedBySigningIn())
            {
                await _accountReauthenticationService.ReauthenticateAsync(account.Id);

                _dialogService.InfoBarMessage(
                    Translator.Info_AccountIssueFixSuccessTitle,
                    Translator.Info_AccountIssueFixAppliedMessage,
                    InfoBarMessageType.Success);

                await _accountReauthenticationService.SynchronizeAfterReauthenticationAsync(account.Id);
                return;
            }

            if (account.AttentionReason == AccountAttentionReason.RemovedByAdministrator)
            {
                // Nothing on this device can undo a remote wipe; the account page offers removing the account.
                NavigationService.Navigate(WinoPage.SettingsPage, new SettingsPageActivationContext(
                    WinoPage.ManageAccountsPage,
                    new AccountDetailsNavigationContext(account.Id, AccountDetailsTab.General)));

                _dialogService.InfoBarMessage(
                    Translator.Info_AccountRemovedByAdministratorTitle,
                    Translator.Info_AccountRemovedByAdministratorMessage,
                    InfoBarMessageType.Warning);
                return;
            }

            if (account.AttentionReason is AccountAttentionReason.InvalidCredentials or AccountAttentionReason.CertificateValidationFailed)
            {
                // Settings > Accounts > account (General tab) > server settings, so back and the
                // breadcrumb lead through the account the user is fixing.
                NavigationService.Navigate(WinoPage.SettingsPage, new SettingsPageActivationContext(
                    WinoPage.ManageAccountsPage,
                    new AccountDetailsNavigationContext(account.Id, AccountDetailsTab.General, OpenServerSettings: true)));

                var usesOAuth = account.ServerInformation?.IncomingAuthenticationMethod == ImapAuthenticationMethod.OAuth2 ||
                                account.ServerInformation?.OutgoingAuthenticationMethod == ImapAuthenticationMethod.OAuth2;

                _dialogService.InfoBarMessage(
                    Translator.Info_AccountIssueFixSuccessTitle,
                    usesOAuth ? Translator.Info_AccountIssueFixOAuthMessage : Translator.Info_AccountIssueFixImapMessage,
                    InfoBarMessageType.Information);
                return;
            }
            else if (account.AttentionReason == AccountAttentionReason.MissingSystemFolderConfiguration)
            {
                await _dialogService.HandleSystemFolderConfigurationDialogAsync(account.Id, _folderService);
                await _accountService.ClearAccountAttentionAsync(account.Id);

                _dialogService.InfoBarMessage(
                    Translator.Info_AccountIssueFixSuccessTitle,
                    Translator.Info_AccountIssueFixAppliedMessage,
                    InfoBarMessageType.Success);

                TriggerFullSynchronization(account);
            }
        }
        catch (AccountSetupCanceledException)
        {
            // The user closed the sign-in; the fix entry stays in the menu for a later attempt.
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.Info_AccountIssueFixFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    public void NavigatePage(WinoPage winoPage)
    {
        NavigationService.Navigate(winoPage);

        StatePersistenceService.CoreWindowTitle = "Wino Mail";
    }

    public async Task MenuItemInvokedOrSelectedAsync(IMenuItem clickedMenuItem, object parameter = null)
    {
        if (clickedMenuItem == null) return;

        // Regular menu item clicked without page navigation.
        if (clickedMenuItem is FixAccountIssuesMenuItem fixAccountItem)
        {
            await FixAccountIssuesAsync(fixAccountItem.Account);
        }
        else if (clickedMenuItem is RateMenuItem)
        {
            if (PlatformCapabilities.MicrosoftStore || PlatformCapabilities.AppleAppStore)
                await _storeService.LaunchStorePageForReviewAsync();
        }
        else if (clickedMenuItem is NewMailMenuItem)
        {
            await HandleCreateNewMailAsync();
        }
        else if (clickedMenuItem is IBaseFolderMenuItem baseFolderMenuItem &&
                 (clickedMenuItem is IMailCategoryMenuItem or IMergedMailCategoryMenuItem || baseFolderMenuItem.HandlingFolders.All(a => a.IsSelectable)))
        {
            // Don't navigate to base folders that contain non-move target folders.
            // Theory: This is a special folder like Categories or More. Don't navigate to it.

            // Prompt user rating dialog if eligible.
            if (PlatformCapabilities.MicrosoftStore || PlatformCapabilities.AppleAppStore)
                _ = _storeService.PromptRatingDialogAsync();

            await NavigateFolderAsync(baseFolderMenuItem);
        }
        else if (_isTreeMenu && clickedMenuItem is MergedAccountMenuItem or AccountMenuItem { IsTreeNode: true })
        {
            // A tree node only expands or collapses, set before any await so the heads can neutralize their own
            // click toggle. In the compact pane the click opens the node's flyout instead.
            if (!_isPaneCompact && clickedMenuItem is MenuItemBase treeNode)
                treeNode.IsExpanded = !treeNode.IsExpanded;
        }
        else if (clickedMenuItem is MergedAccountMenuItem clickedMergedAccountMenuItem)
        {
            // The mode owns the group's expansion for this click, set before the first await so the
            // heads can neutralize their own click toggle. With the merged folders loaded the click
            // only toggles the group; otherwise it loads them and keeps the accounts visible.
            if (latestSelectedAccountMenuItem == clickedMergedAccountMenuItem)
            {
                if (!_isPaneCompact)
                    clickedMergedAccountMenuItem.IsExpanded = !clickedMergedAccountMenuItem.IsExpanded;

                return;
            }

            if (!_isPaneCompact)
                clickedMergedAccountMenuItem.IsExpanded = true;

            await ChangeLoadedAccountAsync(clickedMergedAccountMenuItem, true);
        }
        else if (clickedMenuItem is IAccountMenuItem clickedAccountMenuItem)
        {
            // Changing loaded account.
            if (latestSelectedAccountMenuItem != clickedAccountMenuItem)
            {
                await ChangeLoadedAccountAsync(clickedAccountMenuItem);
            }
            else
            {
                // Clicked on the same account. Just navigate to Inbox.
                await NavigateInboxAsync(clickedAccountMenuItem);
            }
        }
    }

    public async Task ChangeLoadedAccountAsync(IAccountMenuItem clickedBaseAccountMenuItem, bool navigateInbox = true)
    {
        if (clickedBaseAccountMenuItem == null) return;

        // The tree already holds every account's folders: loading an account only reveals it.
        if (_isTreeMenu)
        {
            await ExecuteUIThread(() =>
            {
                SetLoadedAccount(clickedBaseAccountMenuItem);
                RevealTreeAccount(clickedBaseAccountMenuItem);
            }).ConfigureAwait(false);

            if (navigateInbox)
                await NavigateInboxAsync(clickedBaseAccountMenuItem).ConfigureAwait(false);

            return;
        }

        // User clicked an account in Windows Mail style menu.
        // List folders for this account and select Inbox.

        await ExecuteUIThread(() => MenuItems.SetAccountMenuItemEnabledStatus(false)).ConfigureAwait(false);

        // Load account folder structure and replace the visible folders.
        var virtualFolders = await LoadVirtualFoldersAsync().ConfigureAwait(false);
        var folders = await MailFolderMenuBuilder
            .BuildAsync(_folderService,
                        clickedBaseAccountMenuItem,
                        virtualFolders: virtualFolders,
                        separateVirtualFolderBlock: PlatformCapabilities.VirtualFolderBlockSeparatorItem)
            .ConfigureAwait(false);

        await ExecuteUIThread(() =>
        {
            clickedBaseAccountMenuItem.IsEnabled = false;

            SetLoadedAccount(clickedBaseAccountMenuItem);
        }).ConfigureAwait(false);

        await ExecuteUIThread(() => MenuItems.ReplaceFolders(folders)).ConfigureAwait(false);
        await RefreshSnoozedMenuItemAsync().ConfigureAwait(false);

        await UpdateUnreadItemCountAsync().ConfigureAwait(false);
        await ExecuteUIThread(() => MenuItems.SetAccountMenuItemEnabledStatus(true)).ConfigureAwait(false);

        if (navigateInbox)
        {
            await NavigateInboxAsync(clickedBaseAccountMenuItem).ConfigureAwait(false);
        }
    }

    /// <summary>Makes <paramref name="accountMenuItem"/> the account the shell works on. Must run on the UI thread.</summary>
    private void SetLoadedAccount(IAccountMenuItem accountMenuItem)
    {
        if (latestSelectedAccountMenuItem != null)
        {
            latestSelectedAccountMenuItem.IsSelected = false;
        }

        if (latestSelectedAccountMenuItem?.ParentMenuItem is MergedAccountMenuItem previousParentMenuItem)
        {
            previousParentMenuItem.IsChildSelected = false;
        }

        accountMenuItem.IsSelected = true;

        if (accountMenuItem.ParentMenuItem is MergedAccountMenuItem parentMenuItem)
        {
            parentMenuItem.IsChildSelected = true;
        }

        latestSelectedAccountMenuItem = accountMenuItem;

        RefreshShellSynchronizationState();
    }

    private static IAccountMenuItem FindOwningAccountMenuItem(IMenuItem menuItem)
    {
        for (var parent = menuItem?.ParentMenuItem; parent != null; parent = parent.ParentMenuItem)
        {
            if (parent is IAccountMenuItem accountMenuItem)
                return accountMenuItem;
        }

        return null;
    }

    /// <summary>
    /// Expands a tree node and the combined group or account group holding it. Must run on the UI thread. The compact
    /// pane shows nodes as flyouts, so nothing is expanded there.
    /// </summary>
    private void RevealTreeAccount(IAccountMenuItem accountMenuItem)
    {
        if (_isPaneCompact || accountMenuItem == null)
            return;

        if (accountMenuItem is MenuItemBase accountNode)
            accountNode.IsExpanded = true;

        if (accountMenuItem.ParentMenuItem is MergedAccountMenuItem mergedAccountMenuItem)
            mergedAccountMenuItem.IsExpanded = true;

        IMenuItem areaItem = accountMenuItem.ParentMenuItem as MergedAccountMenuItem ?? (IMenuItem)accountMenuItem;

        foreach (var accountGroup in MenuItems.GetAccountGroupMenuItems())
        {
            if (accountGroup.SubMenuItems.Contains(areaItem))
                accountGroup.IsExpanded = true;
        }
    }

    /// <summary>
    /// Fills the folders of every account and combined group in <paramref name="entries"/> before the entries are
    /// published. A navigation view can fail on inserts into a nested source that is already shown.
    /// </summary>
    private async Task PopulateFolderTreeAsync(IReadOnlyList<IMenuItem> entries, IReadOnlyList<ResolvedVirtualFolder> virtualFolders)
    {
        var accountMenuItems = new List<AccountMenuItem>();
        var mergedAccountMenuItems = new List<MergedAccountMenuItem>();

        await ExecuteUIThread(() =>
        {
            foreach (var entry in entries.SelectMany(static entry => entry is AccountGroupMenuItem group ? group.SubMenuItems.ToArray() : [entry]))
            {
                if (entry is AccountMenuItem accountMenuItem)
                {
                    accountMenuItems.Add(accountMenuItem);
                }
                else if (entry is MergedAccountMenuItem mergedAccountMenuItem)
                {
                    mergedAccountMenuItems.Add(mergedAccountMenuItem);
                    accountMenuItems.AddRange(mergedAccountMenuItem.SubMenuItems.OfType<AccountMenuItem>());
                }
            }
        }).ConfigureAwait(false);

        var accountFolders = new Dictionary<AccountMenuItem, List<IMenuItem>>();
        var mergedFolders = new Dictionary<MergedAccountMenuItem, List<IMenuItem>>();

        foreach (var accountMenuItem in accountMenuItems)
        {
            accountFolders[accountMenuItem] = await BuildTreeFoldersAsync(accountMenuItem, virtualFolders).ConfigureAwait(false);
        }

        foreach (var mergedAccountMenuItem in mergedAccountMenuItems)
        {
            mergedFolders[mergedAccountMenuItem] = await BuildTreeFoldersAsync(mergedAccountMenuItem, virtualFolders).ConfigureAwait(false);
        }

        await ExecuteUIThread(() =>
        {
            foreach (var (accountMenuItem, folders) in accountFolders)
            {
                accountMenuItem.IsTreeNode = true;
                AccountGroupPaneItems.ApplyChildren(accountMenuItem.TreeItems, folders);
                accountMenuItem.IsExpanded = _accountTreeExpansion.IsExpanded(accountMenuItem.AccountId);
                accountMenuItem.PropertyChanged += TreeAccountPropertyChanged;
            }

            foreach (var (mergedAccountMenuItem, folders) in mergedFolders)
            {
                var members = mergedAccountMenuItem.SubMenuItems.OfType<AccountMenuItem>().ToList();
                AccountGroupPaneItems.ApplyChildren(mergedAccountMenuItem.SubMenuItems, folders.Concat(members).ToList());
            }
        }).ConfigureAwait(false);
    }

    private async Task<List<IMenuItem>> BuildTreeFoldersAsync(IAccountMenuItem accountMenuItem, IReadOnlyList<ResolvedVirtualFolder> virtualFolders)
    {
        try
        {
            return await MailFolderMenuBuilder
                .BuildAsync(_folderService, accountMenuItem, parentMergedFolders: true, virtualFolders, includeVirtualFolderBlock: false)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not load the folders of {AccountEntityId} for the folder tree.", accountMenuItem.EntityId);
            return [];
        }
    }

    private void TreeAccountPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MenuItemBase.IsExpanded) && sender is AccountMenuItem { IsTreeNode: true } accountMenuItem)
            _accountTreeExpansion.SetExpanded(accountMenuItem.AccountId, accountMenuItem.IsExpanded);
    }

    /// <summary>
    /// Rebuilds the folders of every tree node that shows <paramref name="accountId"/>: the account and its combined
    /// group. Expanded folders stay expanded, and a selected folder of the account is selected again.
    /// </summary>
    private async Task RefreshTreeAccountFoldersAsync(Guid accountId)
    {
        AccountMenuItem accountMenuItem = null;
        MergedAccountMenuItem mergedAccountMenuItem = null;
        IAccountMenuItem selectedOwner = null;
        Guid? selectedFolderId = null;
        Guid? selectedVirtualFolderId = null;

        await ExecuteUIThread(() =>
        {
            accountMenuItem = MenuItems.GetSpecificAccountMenuItem(accountId) is { IsTreeNode: true } treeAccount ? treeAccount : null;
            mergedAccountMenuItem = accountMenuItem?.ParentMenuItem as MergedAccountMenuItem;

            if (SelectedMenuItem is IBaseFolderMenuItem selectedFolder &&
                FindOwningAccountMenuItem(selectedFolder) is { } owner &&
                (ReferenceEquals(owner, accountMenuItem) || ReferenceEquals(owner, mergedAccountMenuItem)))
            {
                selectedOwner = owner;
                selectedVirtualFolderId = (selectedFolder as VirtualFolderMenuItem)?.VirtualFolderId;
                selectedFolderId = selectedFolder.HandlingFolders?.FirstOrDefault(folder => folder.MailAccountId == accountId)?.Id
                                   ?? selectedFolder.HandlingFolders?.FirstOrDefault()?.Id;
            }
        }).ConfigureAwait(false);

        if (accountMenuItem == null)
            return;

        var virtualFolders = await LoadVirtualFoldersAsync().ConfigureAwait(false);
        var folders = await BuildTreeFoldersAsync(accountMenuItem, virtualFolders).ConfigureAwait(false);
        var mergedFolders = mergedAccountMenuItem == null ? null : await BuildTreeFoldersAsync(mergedAccountMenuItem, virtualFolders).ConfigureAwait(false);

        await ExecuteUIThread(() =>
        {
            MenuItemCollection.CopyFolderExpansion(accountMenuItem.TreeItems, folders);
            AccountGroupPaneItems.ApplyChildren(accountMenuItem.TreeItems, folders);

            if (mergedAccountMenuItem != null && mergedFolders != null)
            {
                MenuItemCollection.CopyFolderExpansion(mergedAccountMenuItem.SubMenuItems, mergedFolders);
                var members = mergedAccountMenuItem.SubMenuItems.OfType<AccountMenuItem>().ToList();
                AccountGroupPaneItems.ApplyChildren(mergedAccountMenuItem.SubMenuItems, mergedFolders.Concat(members).ToList());
            }
        }).ConfigureAwait(false);

        await RefreshSnoozedMenuItemAsync().ConfigureAwait(false);
        await UpdateUnreadItemCountAsync().ConfigureAwait(false);

        if (selectedOwner == null)
            return;

        IBaseFolderMenuItem selectedFolderMenuItem = null;
        await ExecuteUIThread(() =>
        {
            var ownerFolders = ReferenceEquals(selectedOwner, accountMenuItem) ? accountMenuItem.TreeItems : mergedAccountMenuItem?.SubMenuItems;

            if (selectedVirtualFolderId is Guid virtualFolderId)
            {
                selectedFolderMenuItem = ownerFolders?.OfType<VirtualFolderMenuItem>().FirstOrDefault(item => item.VirtualFolderId == virtualFolderId);
            }
            else if (selectedFolderId is Guid folderId)
            {
                selectedFolderMenuItem = ownerFolders == null ? null : MenuItemCollection.FindFolderMenuItem(ownerFolders, folderId);
            }
        }).ConfigureAwait(false);

        if (selectedFolderMenuItem != null)
            await NavigateFolderAsync(selectedFolderMenuItem).ConfigureAwait(false);
        else
            await NavigateInboxAsync(selectedOwner).ConfigureAwait(false);
    }

    private async Task UpdateUnreadItemCountAsync()
    {
        // Get visible account menu items, ordered by merged accounts at the last.
        // We will update the unread counts for all single accounts and trigger UI refresh for merged menu items.
        List<IAccountMenuItem> accountMenuItems = null;

        await ExecuteUIThread(() =>
        {
            accountMenuItems = MenuItems
                .GetAllAccountMenuItems()
                .OrderBy(a => a.HoldingAccounts.Count())
                .ToList();
        });

        // Individually get all single accounts' unread counts.
        var accountIds = accountMenuItems.OfType<AccountMenuItem>().Select(a => a.AccountId).ToList();

        // The account badge counts the folders the account chose to count, which is not the same set as the
        // folders that show their own badge. Both are needed, so both are read here.
        var badgeSnapshot = await _unreadBadgeService.GetSnapshotAsync().ConfigureAwait(false);

        var folderBadgeAccountIds = new List<Guid>();

        foreach (var accountId in accountIds)
        {
            var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);

            if (account?.Preferences?.AreFolderBadgesEnabled ?? true)
            {
                folderBadgeAccountIds.Add(accountId);
            }
        }

        var unreadCountResult = await _folderService.GetUnreadItemCountResultsAsync(folderBadgeAccountIds).ConfigureAwait(false);
        var unreadCategoryCountResult = await _mailCategoryService.GetUnreadCategoryCountResultsAsync(accountIds).ConfigureAwait(false);

        // Apply the complete unread-count snapshot in one UI transaction. This avoids
        // dispatcher churn proportional to the number of accounts/folders/categories.
        await ExecuteUIThread(() =>
        {
            MenuItems.UpdateUnreadItemCountsToZero();

            foreach (var accountMenuItem in accountMenuItems)
            {
                if (accountMenuItem is MergedAccountMenuItem mergedAccountMenuItem)
                {
                    mergedAccountMenuItem.RefreshFolderItemCount();
                }
                else
                {
                    var accountBadge = badgeSnapshot.GetAccount(accountMenuItem.HoldingAccounts.First().Id);

                    accountMenuItem.UnreadItemCount = accountBadge is { IsAccountBadgeEnabled: true }
                        ? accountBadge.UnreadCount
                        : 0;
                }
            }

            foreach (var accountGroupMenuItem in MenuItems.GetAccountGroupMenuItems())
            {
                accountGroupMenuItem.RefreshUnreadItemCount();
            }

            // In the tree a folder of a combined group's account is shown twice: in the combined folders and in its account.
            foreach (var unreadCount in unreadCountResult)
            {
                foreach (var folderMenuItem in MenuItems.GetAllFolderMenuItems(unreadCount.FolderId))
                {
                    if (folderMenuItem is IMergedAccountFolderMenuItem mergedAccountFolderMenuItem)
                    {
                        folderMenuItem.UnreadItemCount = unreadCountResult
                            .Where(a => a.SpecialFolderType == unreadCount.SpecialFolderType &&
                                        mergedAccountFolderMenuItem.HandlingFolders.Select(b => b.Id).Contains(a.FolderId))
                            .Sum(a => a.UnreadItemCount);
                    }
                    else
                    {
                        folderMenuItem.UnreadItemCount = unreadCount.UnreadItemCount;
                    }
                }
            }

            foreach (var unreadCategoryCount in unreadCategoryCountResult)
            {
                if (!MenuItems.TryGetCategoryMenuItem(unreadCategoryCount.CategoryId, out var categoryMenuItem))
                    continue;

                if (categoryMenuItem is IMergedMailCategoryMenuItem mergedCategoryMenuItem)
                {
                    categoryMenuItem.UnreadItemCount = unreadCategoryCountResult
                        .Where(a => mergedCategoryMenuItem.Categories.Any(b => b.Id == a.CategoryId))
                        .Sum(a => a.UnreadItemCount);
                }
                else
                {
                    categoryMenuItem.UnreadItemCount = unreadCategoryCount.UnreadItemCount;
                }
            }
        }).ConfigureAwait(false);

        // Update unread badge after all unread counts are updated.
        await _notificationBuilder.UpdateTaskbarIconBadgeAsync().ConfigureAwait(false);

        await UpdateVirtualFolderUnreadCountsAsync().ConfigureAwait(false);
    }

    private async Task NavigateInboxAsync(IAccountMenuItem clickedBaseAccountMenuItem)
    {
        var folderInitAwaitTask = new TaskCompletionSource<bool>();
        IBaseFolderMenuItem inboxFolder = null;

        await ExecuteUIThread(() =>
        {
            if (clickedBaseAccountMenuItem is AccountMenuItem accountMenuItem)
            {
                MenuItems.TryGetWindowsStyleRootSpecialFolderMenuItem(
                    accountMenuItem.AccountId,
                    SpecialFolderType.Inbox,
                    out FolderMenuItem accountInboxFolder);
                inboxFolder = accountInboxFolder;
            }
            else if (clickedBaseAccountMenuItem is MergedAccountMenuItem mergedAccountMenuItem)
            {
                MenuItems.TryGetMergedAccountSpecialFolderMenuItem(
                    mergedAccountMenuItem.EntityId.GetValueOrDefault(),
                    SpecialFolderType.Inbox,
                    out inboxFolder);
            }
        });

        if (inboxFolder != null)
        {
            await NavigateFolderAsync(inboxFolder, folderInitAwaitTask);
            return;
        }

        await NavigateToAccountIdleStateAsync(clickedBaseAccountMenuItem);
    }

    /// <summary>
    /// An account restored from a backup has no folders until it is signed in and synced.
    /// Mail mode must still land a page: the shell publishes the account list only when a
    /// page arrives, and an empty frame keeps showing whatever the previous mode left.
    /// </summary>
    private async Task NavigateToAccountIdleStateAsync(IAccountMenuItem accountMenuItem)
    {
        var accounts = accountMenuItem.HoldingAccounts?.ToList() ?? [];
        if (accounts.Count == 0)
            return;

        var account = accounts.FirstOrDefault(a => a.AttentionReason != AccountAttentionReason.None) ?? accounts[0];
        var state = new MailAccountIdleState(
            account.Id,
            string.IsNullOrWhiteSpace(account.Name) ? account.Address : account.Name,
            account.AttentionReason != AccountAttentionReason.None);

        await ExecuteUIThread(() =>
        {
            SelectedMenuItem = null;
            NavigationService.Navigate(
                WinoPage.IdlePage,
                state,
                NavigationReferenceFrame.InnerShellFrame,
                NavigationTransitionType.None);
        }).ConfigureAwait(false);
    }

    public async Task HandleCreateNewMailAsync()
    {
        if (PlatformCapabilities.MicrosoftStore || PlatformCapabilities.AppleAppStore)
            _ = _storeService.PromptRatingDialogAsync();

        MailAccount operationAccount = null;

        // Check whether we have active folder item selected for any account.
        // We have selected account. New mail creation should be targeted for this account.

        if (SelectedMenuItem is FolderMenuItem selectedFolderMenuItem)
        {
            operationAccount = selectedFolderMenuItem.ParentAccount;
        }

        if (operationAccount?.IsMailAccessGranted == false)
        {
            operationAccount = null;
        }

        // We couldn't find any account so far.
        // If there is only 1 account to use, use it. If not,
        // send a message for flyout so user can pick from it.

        if (operationAccount == null)
        {
            // No selected account.
            // List all accounts and let user pick one.

            var accounts = await GetMailEnabledAccountsAsync();

            if (!accounts.Any())
            {
                var isManageAccountClicked = await _dialogService.ShowWinoCustomMessageDialogAsync(Translator.DialogMessage_NoAccountsForCreateMailTitle,
                                                                                                  Translator.DialogMessage_NoAccountsForCreateMailMessage,
                                                                                                  Translator.MenuManageAccounts,
                                                                                                  WinoCustomMessageDialogIcon.Information,
                                                                                                  string.Empty);



                if (isManageAccountClicked)
                {
                    NavigationService.Navigate(WinoPage.SettingsPage, WinoPage.ManageAccountsPage);
                }

                return;
            }

            if (accounts.Count() == 1)
                operationAccount = accounts.FirstOrDefault();
            else
            {
                if (latestSelectedAccountMenuItem is MergedAccountMenuItem selectedMergedAccountMenuItem)
                {
                    // There are multiple accounts and there is no selection.
                    // Don't list all accounts, but only accounts that belong to Merged Inbox.

                    var mergedAccounts = accounts.Where(a => a.MergedInboxId == selectedMergedAccountMenuItem.EntityId);

                    if (!mergedAccounts.Any()) return;

                    operationAccount = await PickNewMailAccountAsync(mergedAccounts.ToList());
                }
                else if (latestSelectedAccountMenuItem is AccountMenuItem selectedAccountMenuItem)
                {
                    operationAccount = selectedAccountMenuItem.HoldingAccounts.ElementAt(0);
                }
                else
                {
                    // User is at some other page. List all accounts.
                    operationAccount = await PickNewMailAccountAsync(accounts);
                }
            }
        }

        if (operationAccount != null)
            await CreateNewMailForAsync(operationAccount);
    }

    private async Task<MailAccount> PickNewMailAccountAsync(List<MailAccount> accounts)
    {
        Messenger.Send(new CreateNewMailWithMultipleAccountsRequested(accounts));

        if (_dialogService.HandlesMultipleAccountNewMailPicker)
            return null;

        return await _dialogService.PickAccountAsync(accounts, Translator.MailShell_PickAccountForNewMail);
    }

    public async Task CreateNewMailForAsync(MailAccount account)
        => await CreateNewMailForAsync(account, null);

    public async Task CreateNewMailForAsync(MailAccount account, MailShareRequest shareRequest)
    {
        if (account == null) return;
        if (Interlocked.Exchange(ref _isCreatingNewMail, 1) != 0) return;

        try
        {
            // Find draft folder.
            var draftFolder = await _folderService.GetSpecialFolderByAccountIdAsync(account.Id, SpecialFolderType.Draft);

            if (draftFolder == null)
            {
                // An account restored from a backup, or one whose sign-in expired, has no
                // folders yet. Configuring special folders cannot help there; signing in can.
                if (Wino.Core.Domain.Models.Accounts.AppModeReadiness.NeedsSignIn(account, WinoApplicationMode.Mail))
                {
                    var accountName = string.IsNullOrWhiteSpace(account.Name) ? account.Address : account.Name;
                    _dialogService.InfoBarMessage(string.Format(Translator.MailAccountIdle_SignInTitle, accountName),
                                                 Translator.AppModeReadiness_Mail_SignInMessage,
                                                 InfoBarMessageType.Warning,
                                                 Translator.MailAccountIdle_SignIn,
                                                 () => _ = HandleAccountAttentionAsync(account));
                    return;
                }

                var accountFolders = await _folderService.GetFoldersAsync(account.Id);
                if (accountFolders == null || accountFolders.Count == 0)
                {
                    _dialogService.InfoBarMessage(Translator.AppModeReadiness_Mail_WaitingTitle,
                                                 Translator.AppModeReadiness_Mail_WaitingMessage,
                                                 InfoBarMessageType.Information);
                    return;
                }

                _dialogService.InfoBarMessage(Translator.Info_DraftFolderMissingTitle,
                                             Translator.Info_DraftFolderMissingMessage,
                                             InfoBarMessageType.Error,
                                             Translator.SettingConfigureSpecialFolders_Button,
                                             () =>
                                             {
                                                 _dialogService.HandleSystemFolderConfigurationDialogAsync(account.Id, _folderService);
                                             });
                return;
            }

            // Creating a draft doesn't switch the user's folder anymore. The mail list page hosts the
            // composer for the new draft in place, keeping the currently listed folder untouched.
            // Only when there is no folder listed at all we fall back to the Draft folder, so the
            // composer has a host page to be rendered in.
            if (SelectedMenuItem is not IBaseFolderMenuItem)
            {
                await NavigateSpecialFolderAsync(account, SpecialFolderType.Draft, true);
            }

            // Generate empty mime message.
            var draftOptions = new DraftCreationOptions
            {
                Reason = DraftCreationReason.Empty,
                MailToUri = _activationStateService.MailToUri
            };

            try
            {
                var (draftMailCopy, draftBase64MimeMessage) = await _mailService.CreateDraftAsync(account.Id, draftOptions).ConfigureAwait(false);

                if (shareRequest?.Files?.Count > 0)
                {
                    _activationStateService.StagePendingComposeShareRequest(draftMailCopy.UniqueId, shareRequest);
                }

                var draftPreparationRequest = new DraftPreparationRequest(account, draftMailCopy, draftBase64MimeMessage, draftOptions.Reason);
                await _winoRequestDelegator.ExecuteAsync(draftPreparationRequest);
            }
            catch (AppLockedException ex)
            {
                _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, ex.Message, InfoBarMessageType.Warning);
            }
            catch (MimePersistenceException ex)
            {
                _dialogService.InfoBarMessage(Translator.Info_DraftCreationFailed, ex.Message, InfoBarMessageType.Error);
            }
            catch (MissingAliasException)
            {
                // The service repairs accounts without aliases from the account address; this remains only
                // when the account has no usable address at all.
                _dialogService.InfoBarMessage(Translator.Info_DraftCreationFailed,
                                             Translator.Info_DraftMissingAliasMessage,
                                             InfoBarMessageType.Error);
            }
            catch (Exception ex)
            {
                // Any other failure (a storage or synchronizer error) used to reach only the caller's
                // logger, so New Message did nothing visible. Every head shows it through its info bar.
                Log.Error(ex, "Creating a new draft for account {AccountId} failed.", account.Id);
                _dialogService.InfoBarMessage(Translator.Info_DraftCreationFailed, ex.Message, InfoBarMessageType.Error);
            }
        }
        finally
        {
            Volatile.Write(ref _isCreatingNewMail, 0);
        }
    }

    public override async Task KeyboardShortcutHook(KeyboardShortcutTriggerDetails args)
    {
        if (args.Handled || args.Mode != WinoApplicationMode.Mail)
            return;

        if (args.Action == KeyboardShortcutAction.NewMail)
        {
            await HandleCreateNewMailAsync();
            args.Handled = true;
        }
    }



    // TODO: Handle by messaging.
    private async Task SetAccountAttentionAsync(Guid accountId, AccountAttentionReason reason)
    {
        if (!MenuItems.TryGetAccountMenuItem(accountId, out IAccountMenuItem accountMenuItem)) return;

        var accountModel = accountMenuItem.HoldingAccounts.First(a => a.Id == accountId);

        accountModel.AttentionReason = reason;

        await _accountService.UpdateAccountAsync(accountModel);

        accountMenuItem.UpdateAccount(accountModel);
    }

    public void Receive(MailtoProtocolMessageRequested message)
        => _ = ExecuteUIThreadAsync(HandleMailToProtocolMessageAsync);

    public void Receive(UnreadBadgeLaunchNavigationRequested message)
        => _ = TryNavigateToUnreadBadgeLocationAsync();

    private async Task HandleMailToProtocolMessageAsync()
    {
        var mailToUri = _activationStateService.MailToUri;
        if (mailToUri == null)
            return;

        var accounts = await GetMailEnabledAccountsAsync();

        MailAccount targetAccount = null;

        try
        {
            if (!accounts.Any())
            {
                await _dialogService.ShowMessageAsync(Translator.DialogMessage_NoAccountsForCreateMailMessage,
                                                     Translator.DialogMessage_NoAccountsForCreateMailTitle,
                                                     WinoCustomMessageDialogIcon.Warning);
            }
            else if (accounts.Count == 1)
            {
                targetAccount = accounts[0];
            }
            else
            {
                // User must pick an account.

                targetAccount = await _dialogService.ShowAccountPickerDialogAsync(accounts);
            }

            if (targetAccount == null) return;

            await CreateNewMailForAsync(targetAccount);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to handle mailto protocol activation.");
        }
        finally
        {
            if (ReferenceEquals(_activationStateService.MailToUri, mailToUri))
            {
                _activationStateService.MailToUri = null;
            }
        }
    }

    public async Task HandlePendingShareRequestAsync()
    {
        var shareRequest = _activationStateService.ConsumePendingShareRequest();

        if (shareRequest?.Files == null || shareRequest.Files.Count == 0)
            return;

        var accounts = await GetMailEnabledAccountsAsync();

        if (!accounts.Any())
            return;

        MailAccount targetAccount = null;

        if (accounts.Count == 1)
        {
            targetAccount = accounts[0];
        }
        else
        {
            targetAccount = await _dialogService.ShowAccountPickerDialogAsync(accounts);
        }

        if (targetAccount == null)
            return;

        await CreateNewMailForAsync(targetAccount, shareRequest);
    }

    private async Task RecreateMenuItemsAsync()
    {
        // The menu only exists once a shell assigned this provider its dispatcher. Until the
        // mail mode is shown there is nothing to rebuild; activation loads the accounts.
        if (MenuItems == null)
            return;

        await _menuRefreshSemaphore.WaitAsync().ConfigureAwait(false);
        try
        {
            await ExecuteUIThread(() =>
            {
                MenuItems.Clear();
                MenuItems.Add(CreateMailMenuItem);
            }).ConfigureAwait(false);

            await LoadAccountsAsync().ConfigureAwait(false);
        }
        finally
        {
            _menuRefreshSemaphore.Release();
        }

        // Loading an account fills these in the one-account layout; the tree has every folder from the start.
        if (_isTreeMenu)
        {
            await RefreshSnoozedMenuItemAsync().ConfigureAwait(false);
            await UpdateUnreadItemCountAsync().ConfigureAwait(false);
        }
    }

    private async Task RestoreSelectedAccountAfterMenuRefreshAsync(bool automaticallyNavigateFirstItem, Guid? preferredFolderId = null, Guid? preferredVirtualFolderId = null)
    {
        IAccountMenuItem validSelectedMenuItem = null;
        var hasPreviousSelection = false;

        await ExecuteUIThread(() =>
        {
            hasPreviousSelection = latestSelectedAccountMenuItem != null;

            if (hasPreviousSelection)
            {
                var selectedEntityId = latestSelectedAccountMenuItem.EntityId.GetValueOrDefault();

                if (selectedEntityId != Guid.Empty &&
                    TryGetLoadedAccountMenuItem(selectedEntityId, out IAccountMenuItem foundSelectedMenuItem))
                {
                    validSelectedMenuItem = foundSelectedMenuItem;
                }
                else
                {
                    latestSelectedAccountMenuItem = null;
                }
            }

            if (validSelectedMenuItem == null)
            {
                validSelectedMenuItem = MenuItems.GetAccountAreaItems().OfType<IAccountMenuItem>().FirstOrDefault();
                hasPreviousSelection = false;
            }
        }).ConfigureAwait(false);

        if (validSelectedMenuItem != null && hasPreviousSelection && (preferredFolderId.HasValue || preferredVirtualFolderId.HasValue))
        {
            await ChangeLoadedAccountAsync(validSelectedMenuItem, navigateInbox: false).ConfigureAwait(false);

            IBaseFolderMenuItem preferredFolderMenuItem = null;
            await ExecuteUIThread(() =>
            {
                if (preferredVirtualFolderId is Guid virtualFolderId)
                {
                    var candidates = MenuItems.GetVirtualFolderMenuItems().Where(item => item.VirtualFolderId == virtualFolderId).ToList();
                    preferredFolderMenuItem = candidates.FirstOrDefault(item => ReferenceEquals(item.ParentMenuItem, latestSelectedAccountMenuItem)) ?? candidates.FirstOrDefault();
                }
                else if (preferredFolderId is Guid folderId)
                {
                    MenuItems.TryGetFolderMenuItem(folderId, out preferredFolderMenuItem);
                }
            }).ConfigureAwait(false);

            if (preferredFolderMenuItem != null)
            {
                if (_isTreeMenu)
                    await ExecuteUIThread(preferredFolderMenuItem.Expand).ConfigureAwait(false);

                await NavigateFolderAsync(preferredFolderMenuItem).ConfigureAwait(false);
            }
            else
            {
                await NavigateInboxAsync(validSelectedMenuItem).ConfigureAwait(false);
            }
        }
        else if (validSelectedMenuItem != null)
        {
            await ChangeLoadedAccountAsync(
                validSelectedMenuItem,
                hasPreviousSelection || automaticallyNavigateFirstItem)
                .ConfigureAwait(false);
        }
        else
        {
            await ExecuteUIThread(() => SelectedMenuItem = null).ConfigureAwait(false);
            if (!await NavigateToMailEmptyStateIfNeededAsync().ConfigureAwait(false))
            {
                NavigateToWelcomeWizard();
            }
        }
    }

    private bool TryGetLoadedAccountMenuItem(Guid entityId, out IAccountMenuItem accountMenuItem)
    {
        accountMenuItem = MenuItems.FindAccountAreaItem(entityId);
        accountMenuItem ??= MenuItems.GetAllAccountMenuItems().FirstOrDefault(a => a.EntityId == entityId);
        accountMenuItem ??= MenuItems.TryGetAccountMenuItem(entityId, out var foundAccountMenuItem) ? foundAccountMenuItem : null;

        return accountMenuItem != null;
    }

    private void NavigateToWelcomeWizard()
        => _ = ExecuteUIThread(() =>
            NavigationService.Navigate(
                WinoPage.WelcomeHostPage,
                null,
                NavigationReferenceFrame.ShellFrame,
                NavigationTransitionType.None));

    private Task<List<MailAccount>> GetMailEnabledAccountsAsync()
        => GetAccountsByCapabilityAsync(requireMail: true);

    private async Task<List<MailAccount>> GetAccountsByCapabilityAsync(bool requireMail = false, bool requireCalendar = false)
    {
        var accounts = await _accountService.GetAccountsAsync();

        return accounts
            .Where(account => (!requireMail || account.IsMailAccessGranted) &&
                              (!requireCalendar || account.IsCalendarAccessEnabled))
            .ToList();
    }

    private async Task<bool> NavigateToMailEmptyStateIfNeededAsync()
    {
        var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
        if (!accounts.Any() || accounts.Any(account => account.IsMailAccessGranted))
            return false;

        await ExecuteUIThread(() =>
        {
            latestSelectedAccountMenuItem = null;
            SelectedMenuItem = null;
            NavigationService.Navigate(
                WinoPage.IdlePage,
                MailEmptyStateNavigationParameter,
                NavigationReferenceFrame.InnerShellFrame,
                NavigationTransitionType.None);
        }).ConfigureAwait(false);

        return true;
    }

    private bool IsAccountCurrentlyLoaded(Guid accountId)
    {
        return latestSelectedAccountMenuItem?.HoldingAccounts?.Any(a => a.Id == accountId) == true;
    }

    private async Task RefreshLoadedAccountFolderStructureAsync(Guid accountId)
    {
        if (_isTreeMenu)
        {
            await RefreshTreeAccountFoldersAsync(accountId).ConfigureAwait(false);
            return;
        }

        IAccountMenuItem loadedAccountMenuItem = null;
        Guid? selectedFolderId = null;
        Guid? selectedVirtualFolderId = null;

        await ExecuteUIThread(() =>
        {
            if (!IsAccountCurrentlyLoaded(accountId) || latestSelectedAccountMenuItem == null)
                return;

            loadedAccountMenuItem = latestSelectedAccountMenuItem;
            selectedVirtualFolderId = (SelectedMenuItem as VirtualFolderMenuItem)?.VirtualFolderId;
            selectedFolderId = (SelectedMenuItem as IBaseFolderMenuItem)?.HandlingFolders
                ?.FirstOrDefault(a => a.MailAccountId == accountId)?.Id;
        }).ConfigureAwait(false);

        if (loadedAccountMenuItem == null)
            return;

        var virtualFolders = await LoadVirtualFoldersAsync().ConfigureAwait(false);
        var folders = await MailFolderMenuBuilder
            .BuildAsync(_folderService, loadedAccountMenuItem, virtualFolders: virtualFolders)
            .ConfigureAwait(false);

        await ExecuteUIThread(() => MenuItems.ReplaceFolders(folders, keepExpansion: latestSelectedAccountMenuItem == loadedAccountMenuItem)).ConfigureAwait(false);
        await RefreshSnoozedMenuItemAsync().ConfigureAwait(false);
        await UpdateUnreadItemCountAsync().ConfigureAwait(false);

        IBaseFolderMenuItem selectedFolderMenuItem = null;
        await ExecuteUIThread(() =>
        {
            if (selectedVirtualFolderId is Guid virtualFolderId)
            {
                selectedFolderMenuItem = MenuItems.GetVirtualFolderMenuItems().FirstOrDefault(item => item.VirtualFolderId == virtualFolderId);
            }
            else if (selectedFolderId.HasValue)
            {
                MenuItems.TryGetFolderMenuItem(selectedFolderId.Value, out selectedFolderMenuItem);
            }
        }).ConfigureAwait(false);

        if (selectedFolderMenuItem != null)
        {
            await NavigateFolderAsync(selectedFolderMenuItem).ConfigureAwait(false);
        }
        else
        {
            await NavigateInboxAsync(loadedAccountMenuItem).ConfigureAwait(false);
        }
    }

    public async void Receive(RefreshUnreadCountsMessage message)
        => await UpdateUnreadItemCountAsync();

    public async void Receive(AccountsMenuRefreshRequested message)
    {
        await RecreateMenuItemsAsync();
        await RestoreSelectedAccountAfterMenuRefreshAsync(message.AutomaticallyNavigateFirstItem);
    }

    public async void Receive(AccountFolderConfigurationUpdated message)
    {
        await RefreshLoadedAccountFolderStructureAsync(message.AccountId);
    }

    public async void Receive(MergedInboxRenamed message)
    {
        await ExecuteUIThread(() =>
        {
            if (MenuItems.FindAccountAreaItem(message.MergedInboxId) is MergedAccountMenuItem mergedAccountMenuItem)
            {
                mergedAccountMenuItem.MergedAccountName = message.NewName;
            }
        });
    }

    public async void Receive(LanguageChanged message)
    {
        await CreateFooterItemsAsync(true);
        await RecreateMenuItemsAsync();
        await RestoreSelectedAccountAfterMenuRefreshAsync(false);
    }

    /// <summary>
    /// Groups or the account order changed. The account area is rebuilt and the loaded account and folder stay selected.
    /// </summary>
    public async void Receive(AccountLayoutChanged message)
    {
        if (MenuItems == null)
            return;

        var (selectedFolderId, selectedVirtualFolderId) = await GetSelectedFolderIdsAsync();

        await RecreateMenuItemsAsync();
        await RestoreSelectedAccountAfterMenuRefreshAsync(false, selectedFolderId, selectedVirtualFolderId);
    }

    private async void UpdateFolderCollection(IMailItemFolder updatedMailItemFolder)
    {
        await ExecuteUIThread(() =>
        {
            foreach (var item in MenuItems.GetAllFolderMenuItems(updatedMailItemFolder.Id))
            {
                item.UpdateFolder(updatedMailItemFolder);
            }
        });
    }

    protected override void OnFolderRenamed(IMailItemFolder mailItemFolder)
    {
        base.OnFolderRenamed(mailItemFolder);

        UpdateFolderCollection(mailItemFolder);
    }

    protected override async void OnFolderDeleted(MailItemFolder folder)
    {
        base.OnFolderDeleted(folder);

        if (_isTreeMenu)
        {
            await RefreshLoadedAccountFolderStructureAsync(folder.MailAccountId);
            return;
        }

        var wasSelected = false;
        IAccountMenuItem accountToNavigate = null;

        await ExecuteUIThread(() =>
        {
            wasSelected = SelectedMenuItem is IBaseFolderMenuItem selectedFolder and not VirtualFolderMenuItem &&
                selectedFolder.HandlingFolders.Any(a => a.Id == folder.Id);
            accountToNavigate = latestSelectedAccountMenuItem;
            MenuItems.RemoveFolderMenuItem(folder.Id);
        });

        if (wasSelected && accountToNavigate != null)
        {
            await NavigateInboxAsync(accountToNavigate);
            return;
        }

        await RefreshLoadedAccountFolderStructureAsync(folder.MailAccountId);
    }

    protected override void OnFolderSynchronizationEnabled(IMailItemFolder mailItemFolder)
    {
        base.OnFolderSynchronizationEnabled(mailItemFolder);

        UpdateFolderCollection(mailItemFolder);
    }

    public async void Receive(AccountSynchronizationProgressUpdatedMessage message)
    {
        var progress = message.Progress;
        if (progress.Category != SynchronizationProgressCategory.Mail)
            return;

        await ExecuteUIThread(() =>
        {
            var accountMenuItem = MenuItems.GetSpecificAccountMenuItem(progress.AccountId);
            if (accountMenuItem == null)
                return;

            accountMenuItem.ApplySynchronizationProgress(progress);

            // If this account is part of a merged inbox, update the merged inbox progress as well
            if (accountMenuItem.ParentMenuItem is MergedAccountMenuItem mergedAccountMenuItem)
            {
                mergedAccountMenuItem.RefreshSynchronizationProgress();
            }

            // The title bar button reads the manager itself, so it only needs to be told
            // that something moved.
            RefreshShellSynchronizationState();
        });
    }

    public async void Receive(PreferenceChangedMessage message)
    {
        if (message.PropertyName != nameof(IPreferencesService.MailFolderNavigationStyle) || MenuItems == null)
            return;

        var (selectedFolderId, selectedVirtualFolderId) = await GetSelectedFolderIdsAsync();

        await RecreateMenuItemsAsync();
        await RestoreSelectedAccountAfterMenuRefreshAsync(false, selectedFolderId, selectedVirtualFolderId);
    }

    private async Task<(Guid? FolderId, Guid? VirtualFolderId)> GetSelectedFolderIdsAsync()
    {
        Guid? selectedFolderId = null;
        Guid? selectedVirtualFolderId = null;
        await ExecuteUIThread(() =>
        {
            selectedVirtualFolderId = (SelectedMenuItem as VirtualFolderMenuItem)?.VirtualFolderId;
            if (selectedVirtualFolderId == null)
                selectedFolderId = (SelectedMenuItem as IBaseFolderMenuItem)?.HandlingFolders?.FirstOrDefault()?.Id;
        });

        return (selectedFolderId, selectedVirtualFolderId);
    }

    public async void Receive(NavigateAppPreferencesRequested message)
    {
        await ExecuteUIThread(() =>
            NavigationService.Navigate(WinoPage.SettingsPage, WinoPage.AppPreferencesPage));
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        Messenger.Register<AccountRemovedMessage>(this);
        Messenger.Register<AccountMenuItemExtended>(this);
        Messenger.Register<NavigateMailFolderEvent>(this);
        Messenger.Register<AccountUpdatedMessage>(this);
        Messenger.Register<MailtoProtocolMessageRequested>(this);
        Messenger.Register<UnreadBadgeLaunchNavigationRequested>(this);
        Messenger.Register<RefreshUnreadCountsMessage>(this);
        Messenger.Register<AccountsMenuRefreshRequested>(this);
        Messenger.Register<MergedInboxRenamed>(this);
        Messenger.Register<LanguageChanged>(this);
        Messenger.Register<AccountLayoutChanged>(this);
        Messenger.Register<AccountSynchronizationProgressUpdatedMessage>(this);
        Messenger.Register<NavigateAppPreferencesRequested>(this);
        Messenger.Register<AccountFolderConfigurationUpdated>(this);
        Messenger.Register<MailSnoozeChanged>(this);
        Messenger.Register<PreferenceChangedMessage>(this);
        Messenger.Register<VirtualFoldersChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<AccountRemovedMessage>(this);
        Messenger.Unregister<AccountMenuItemExtended>(this);
        Messenger.Unregister<NavigateMailFolderEvent>(this);
        Messenger.Unregister<AccountUpdatedMessage>(this);
        Messenger.Unregister<MailtoProtocolMessageRequested>(this);
        Messenger.Unregister<UnreadBadgeLaunchNavigationRequested>(this);
        Messenger.Unregister<RefreshUnreadCountsMessage>(this);
        Messenger.Unregister<AccountsMenuRefreshRequested>(this);
        Messenger.Unregister<MergedInboxRenamed>(this);
        Messenger.Unregister<LanguageChanged>(this);
        Messenger.Unregister<AccountLayoutChanged>(this);
        Messenger.Unregister<AccountSynchronizationProgressUpdatedMessage>(this);
        Messenger.Unregister<NavigateAppPreferencesRequested>(this);
        Messenger.Unregister<AccountFolderConfigurationUpdated>(this);
        Messenger.Unregister<MailSnoozeChanged>(this);
        Messenger.Unregister<PreferenceChangedMessage>(this);
        Messenger.Unregister<VirtualFoldersChanged>(this);
    }

    public async void Receive(AccountRemovedMessage message)
    {
        var remainingAccounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
        var remainingMailAccounts = remainingAccounts.Where(account => account.IsMailAccessGranted).ToList();
        await _notificationBuilder.UpdateTaskbarIconBadgeAsync().ConfigureAwait(false);

        if (!remainingMailAccounts.Any())
        {
            await ExecuteUIThread(() =>
            {
                latestSelectedAccountMenuItem = null;
                SelectedMenuItem = null;
                MenuItems?.Clear();
                MenuItems?.Add(CreateMailMenuItem);
                RefreshShellSynchronizationState();
            });

            if (remainingAccounts.Any())
            {
                await NavigateToMailEmptyStateIfNeededAsync();
            }

            return;
        }

        var removedAccountWasSelected = false;
        await ExecuteUIThread(() =>
        {
            removedAccountWasSelected =
                latestSelectedAccountMenuItem?.HoldingAccounts?.Any(a => a.Id == message.Account.Id) == true;
            if (removedAccountWasSelected)
            {
                latestSelectedAccountMenuItem = null;
                SelectedMenuItem = null;
                RefreshShellSynchronizationState();
            }
        });

        await RecreateMenuItemsAsync();
        await RestoreSelectedAccountAfterMenuRefreshAsync(false);
    }

    public async Task HandleAccountCreatedAsync(MailAccount createdAccount)
    {
        latestSelectedAccountMenuItem = null;

        // An account created while the mail mode was never shown in this window (for example
        // from Settings) has no menu to refresh yet. The mode switch that follows activates
        // the mail menu, which lists the new account.
        if (MenuItems == null)
            return;

        await RecreateMenuItemsAsync();

        if (!createdAccount.IsMailAccessGranted)
        {
            await NavigateToMailEmptyStateIfNeededAsync();
        }

        if (!MenuItems.TryGetAccountMenuItem(createdAccount.Id, out IAccountMenuItem createdMenuItem))
        {
            Log.Warning("Created account {AccountId} could not be found in menu items after refresh.", createdAccount.Id);

            if (!createdAccount.IsMailAccessGranted)
                return;

            return;
        }

        await ChangeLoadedAccountAsync(createdMenuItem);
    }

    public async void Receive(AccountUpdatedMessage message)
    {
        var updatedAccount = message.Account;
        var isListed = false;

        await ExecuteUIThread(() =>
            isListed = MenuItems.TryGetAccountMenuItem(updatedAccount.Id, out _));

        if (!updatedAccount.IsMailAccessGranted || !isListed)
        {
            await RecreateMenuItemsAsync();
            await RestoreSelectedAccountAfterMenuRefreshAsync(false);
            return;
        }

        await ExecuteUIThread(() =>
        {
            if (MenuItems.TryGetAccountMenuItem(updatedAccount.Id, out IAccountMenuItem foundAccountMenuItem))
            {
                foundAccountMenuItem.UpdateAccount(updatedAccount);
            }
        });
    }

    /// <summary>
    /// Every mail pane entry renders through the navigation item icon slot, so the collapsed
    /// pane shows them all correctly and nothing has to be dropped. A click on a combined group
    /// in the compact pane opens its flyout and leaves the group's remembered expansion alone.
    /// </summary>
    public void SetPaneCompact(bool isCompact) => _isPaneCompact = isCompact;

    private bool _isPaneCompact;

    public void ActivateShellMenu(ShellModeActivationContext activationContext)
        => OnNavigatedTo(NavigationMode.New, activationContext);

    public void ReleaseShellMenu()
        => OnNavigatedFrom(NavigationMode.New, null!);

    public Task OnMenuItemInvokedAsync(IMenuItem menuItem)
        => MenuItemInvokedOrSelectedAsync(menuItem);

    public Task OnMenuSelectionChangedAsync(IMenuItem menuItem)
        => menuItem == null ? Task.CompletedTask : MenuItemInvokedOrSelectedAsync(menuItem);
}




