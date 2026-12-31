using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Launch;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Requests;
using Wino.Core.Requests.Contact;
using Wino.Mail.ViewModels.Activation;
using Wino.Mail.ViewModels.Data;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class ContactsPageViewModel : MailBaseViewModel,
    IRecipient<ContactSynchronizationCompleted>,
    IRecipient<ContactStateChanged>,
    IRecipient<ContactListStateChanged>,
    IRecipient<ContactListMembershipStateChanged>,
    IRecipient<ContactAddressBookStateChanged>,
    IRecipient<AccountUpdatedMessage>,
    IRecipient<AccountLayoutChanged>,
    IRecipient<PreferenceChangedMessage>,
    IRecipient<ContactShowRequested>,
    IBackNavigationAware,
    IShellMenuOwner,
    IShellMenuProvider
{
    /// <summary>
    /// Returning from the contact editor. The list has already reconciled through
    /// <see cref="OnNavigatedTo"/>; this only brings the contact that was just saved
    /// back into view.
    /// </summary>
    public void OnNavigatedBack(object parameter, NavigationResult result)
    {
        if (result is null || result.Kind != NavigationResultKind.Saved || result.Payload is not Guid contactId)
            return;

        _ = ExecuteUIThreadAsync(() => LoadAndSelectContactAsync(contactId));
    }
    
    private const int ContactPageSize = 50;
    public static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(150);
    public const int SearchLimit = 200;
    private readonly IContactService _contactService;
    private readonly IAccountService _accountService;
    private readonly ISynchronizationManager _synchronizationManager;
    private readonly IWinoRequestDelegator _requestDelegator;
    private readonly INavigationService _navigationService;
    private readonly IMailDialogService _dialogService;
    private readonly IActivationStateService _activationStateService;
    private readonly ICardDavSynchronizationStore _cardDavSynchronizationStore;
    private readonly IPreferencesService _preferencesService;
    private readonly IMailCategoryService _mailCategoryService;
    private readonly CategoryEditor _categoryEditor;
    private readonly IContactVCardExporter _vCardExporter;
    private readonly IClipboardService _clipboardService;
    private readonly IApplicationShellHost _shellHost;
    private readonly IExternalLauncher _externalLauncher;
    private readonly SemaphoreSlim _loadSemaphore = new(1, 1);
    private readonly ContactFilterGroup _primaryFilterGroup;
    private readonly ContactFilterGroup _accountFilterGroup;
    private readonly ContactFilterGroup _addressBookFilterGroup;
    private readonly ContactFilterGroup _listFilterGroup;
    private readonly ContactFilterGroup _categoryFilterGroup;
    private CancellationTokenSource _reloadDebounceCancellationTokenSource;
    private Dictionary<Guid, MailAccount> _accounts = [];
    private HashSet<Guid> _addressBookCreationAccountIds = [];
    private IReadOnlyList<ContactCreateDestination> _listDestinations = [];
    private int _currentOffset;
    private int _currentQueryVersion;
    private int _explicitRefreshDepth;
    private int _suppressSelectedFilterReloadDepth;
    private bool _isInitialized;
    private bool _isPageActive;

    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(LoadMoreContactsCommand))][NotifyPropertyChangedFor(nameof(IsEmpty))] public partial bool IsLoading { get; set; }
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(LoadMoreContactsCommand))] public partial bool IsLoadingMore { get; set; }
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(LoadMoreContactsCommand))] public partial bool HasMoreContacts { get; set; }
    [ObservableProperty] public partial bool IsSelectionMode { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedContactsCommand))]
    [NotifyCanExecuteChangedFor(nameof(FavoriteSelectedContactsCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddSelectedToListCommand))]
    public partial int SelectedContactsCount { get; set; }
    [ObservableProperty] public partial int TotalContactsCount { get; set; }
    [ObservableProperty] public partial bool IsRefreshing { get; set; }
    [ObservableProperty] public partial ContactFilterViewModel SelectedFilter { get; set; }
    [ObservableProperty][NotifyPropertyChangedFor(nameof(IsDetailVisible))] public partial AccountContactViewModel SelectedContact { get; set; }

    /// <summary>
    /// True when at least one writable address book can receive a new contact: the same
    /// destinations the editor offers in its "Save to" picker. New contacts are only
    /// offered while this holds.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddContactCommand))]
    public partial bool HasCreateDestinations { get; set; }

    /// <summary>
    /// True when at least one account can own a list. A list is stored with its address
    /// book: on the device, as a CardDAV group or as a Google contact group. Outlook has
    /// no lists an application can reach, so its address books cannot own one.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateListCommand))]
    public partial bool HasListDestinations { get; set; }

    public bool IsEmpty => !IsLoading && Contacts.Count == 0;

    /// <summary>
    /// Blocked state while People cannot be used: no account, People turned off everywhere,
    /// a sign-in pending, or the first sync still running. Creation is already gated on
    /// <see cref="HasCreateDestinations"/>, which follows the same address books.
    /// </summary>
    public ModeReadinessViewModel Readiness { get; }
    public bool CanLoadMoreContacts => HasMoreContacts && !IsLoading && !IsLoadingMore;
    public bool HasPendingPresentationWork => IsLoading || IsLoadingMore || IsRefreshing || _loadSemaphore.CurrentCount == 0 ||
        AddContactCommand.IsRunning || CreateListCommand.IsRunning || DeleteSelectedContactsCommand.IsRunning || ToggleFavoriteCommand.IsRunning || AddSelectedToListCommand.IsRunning;

    public async Task SelectPresentationFilterAsync(ContactFilterViewModel filter)
    {
        Interlocked.Increment(ref _suppressSelectedFilterReloadDepth);
        try { SelectedFilter = filter; SelectedContact = null; }
        finally { Interlocked.Decrement(ref _suppressSelectedFilterReloadDepth); }
        await SyncShellMenuItemsAfterSelectionAsync();
        await ReloadContactsAsync();
    }
    public bool CanDeleteSelectedContacts => SelectedContactsCount > 0;
    public bool IsDetailVisible => SelectedContact is not null;
    /// <summary>The address book is created in the account selected in the pane, so only that account counts.</summary>
    public bool CanCreateAddressBook => GetActiveAccountId() is Guid accountId && _addressBookCreationAccountIds.Contains(accountId);
    public double? ListScrollOffset { get; set; }
    public ObservableCollection<AccountContactViewModel> Contacts { get; } = [];
    public ObservableCollection<AccountContactViewModel> SelectedContacts { get; } = [];

    /// <summary>Alphabetical sections over <see cref="Contacts"/>.</summary>
    public ObservableCollection<ContactGroup> ContactGroups { get; } = [];

    /// <summary>Sidebar sections: primary filters, accounts, address books, lists, then categories.</summary>
    public ObservableCollection<ContactFilterGroup> FilterGroups { get; } = [];

    /// <summary>The lists of every account. "Add to list" narrows them to the contact's address book.</summary>
    public ObservableCollection<ContactList> ContactLists { get; } = [];

    private readonly AccessibilityAnnouncements _accessibilityAnnouncements;

    public ContactsPageViewModel(IMessenger messenger, IContactService contactService, IAccountService accountService,
        AccountGroupExpansionStore accountGroupExpansion,
        ISynchronizationManager synchronizationManager, IWinoRequestDelegator requestDelegator,
        INavigationService navigationService, IMailDialogService dialogService,
        IActivationStateService activationStateService,
        ICardDavSynchronizationStore cardDavSynchronizationStore = null,
        IPreferencesService preferencesService = null,
        IAppModeReadinessService appModeReadinessService = null,
        IMailShellClient mailShell = null,
        IMailCategoryService mailCategoryService = null,
        IAppLockService appLockService = null,
        IMailProviderRegistry providers = null,
        IFolderService folderService = null,
        AccessibilityAnnouncements accessibilityAnnouncements = null,
        IContactVCardExporter vCardExporter = null,
        IClipboardService clipboardService = null,
        IApplicationShellHost shellHost = null,
        IExternalLauncher externalLauncher = null) : base(messenger)
    {
        _vCardExporter = vCardExporter;
        _clipboardService = clipboardService;
        _shellHost = shellHost;
        _externalLauncher = externalLauncher;
        _accessibilityAnnouncements = accessibilityAnnouncements;
        Readiness = new ModeReadinessViewModel(
            WinoApplicationMode.Contacts,
            appModeReadinessService,
            navigationService,
            mailShell,
            ExecuteUIThread);
        Readiness.ReadinessChanged += ReadinessChanged;
        _contactService = contactService;
        _accountService = accountService;
        _accountGroupItems = new AccountGroupPaneItems(accountGroupExpansion, () => Dispatcher);
        _synchronizationManager = synchronizationManager;
        _requestDelegator = requestDelegator;
        _navigationService = navigationService;
        _dialogService = dialogService;
        _activationStateService = activationStateService;
        _preferencesService = preferencesService;
        _cardDavSynchronizationStore = cardDavSynchronizationStore;
        _primaryFilterGroup = [];
        _accountFilterGroup = [];
        _addressBookFilterGroup = [];
        _listFilterGroup = [];
        _categoryFilterGroup = [];
        _mailCategoryService = mailCategoryService;
        _categoryEditor = mailCategoryService is null || providers is null
            ? null
            : new CategoryEditor(mailCategoryService, contactService, dialogService, requestDelegator, appLockService, providers, folderService);
        _categoriesExpander.NewCategoryRequested = () => CreateCategoryAsync(GetActiveAccountId());
        Contacts.CollectionChanged += ContactsCollectionChanged;
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters, false);

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters, bool awaitReadiness = true)
    {
        base.OnNavigatedTo(mode, parameters);
        _isPageActive = true;
        SetMenuInteractionEnabled(true);
        SelectedContacts.CollectionChanged -= SelectedContactsChanged;
        SelectedContacts.CollectionChanged += SelectedContactsChanged;
        if (awaitReadiness) await Readiness.ActivateAsync();
        else _ = Readiness.ActivateAsync();

        if (mode == NavigationMode.Back && _isInitialized)
        {
            await LoadAccountsAsync();
            await RefreshCreateDestinationAvailabilityAsync();
            await RefreshAddressBookCreationAvailabilityAsync();
            await BuildFiltersAsync();
            await ReconcileContactsAsync();

            if (parameters is ContactShowNavigationParameter backShowParameter)
                await ShowContactAsync(backShowParameter.ContactId);

            return;
        }

        await LoadAccountsAsync();

        // The title bar button is bound before this runs, so it has to be told that there
        // is now something to synchronize.
        RefreshShellSynchronizationState();

        await RefreshCreateDestinationAvailabilityAsync();
        await RefreshAddressBookCreationAvailabilityAsync();
        await BuildFiltersAsync();
        await ReloadContactsAsync();
        _isInitialized = true;

        if (parameters is ContactShowNavigationParameter showParameter)
            await ShowContactAsync(showParameter.ContactId);

        if (parameters is ContactEditNavigationParameter { ImportDraft: not null } importParameter)
        {
            var destinations = await _contactService.GetCreateDestinationsAsync();
            if (destinations.Count == 0)
            {
                await ExecuteUIThread(() => _dialogService.InfoBarMessage(
                        Translator.FileActivation_ImportFailedTitle,
                        Translator.FileActivation_NoContactDestinationMessage,
                        InfoBarMessageType.Warning));
                return;
            }

            await ExecuteUIThread(() =>
            {
                _navigationService.Navigate(WinoPage.ContactEditPage, importParameter);

                if (importParameter.ImportDraft.HasUnsupportedContent)
                {
                    _dialogService.InfoBarMessage(
                        Translator.FileActivation_ImportWarningTitle,
                        Translator.FileActivation_ContactImportWarningMessage,
                        InfoBarMessageType.Warning);
                }
            });
        }
    }

    private async Task LoadAccountsAsync()
    {
        var accounts = await _accountService.GetAccountsAsync();
        var accountGroups = await _accountService.GetAccountGroupsAsync();

        _accounts = accounts
            .Where(account => account.IsContactAccessEnabled)
            .ToDictionary(account => account.Id);
        _accountGroups = accountGroups;
    }

    /// <summary>
    /// People just became usable: a sign-in finished, an account was added or People was
    /// turned on. The account set this page loaded on arrival is stale, so load it again.
    /// </summary>
    private async void ReadinessChanged(object sender, EventArgs e)
    {
        if (!Readiness.IsReady || !_isPageActive)
            return;

        try
        {
            await LoadAccountsAsync();

            RefreshShellSynchronizationState();

            await RefreshCreateDestinationAvailabilityAsync();
            await RefreshAddressBookCreationAvailabilityAsync();
            await BuildFiltersAsync();
            await ReloadContactsAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Failed to reload People after it became available.");
        }
    }

    [RelayCommand]
    private async Task CreateAddressBookAsync()
    {
        if (!CanCreateAddressBook || GetActiveAccountId() is not Guid accountId || !_accounts.TryGetValue(accountId, out var account))
            return;
        var isLocal = IsLocalContactAccount(account);
        var name = await _dialogService.ShowTextInputDialogAsync(string.Empty,
            Translator.ContactsPage_NewAddressBook,
            isLocal ? Translator.ContactsPage_NewLocalAddressBookDescription : Translator.ContactsPage_NewAddressBookDescription,
            Translator.Buttons_Create);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            if (isLocal)
            {
                var localBook = await _contactService.CreateLocalAddressBookAsync(account.Id, name.Trim()).ConfigureAwait(false);
                Messenger.Send(new ContactAddressBookStateChanged(localBook, OptimisticEntityChange.Upsert, EntityUpdateSource.Server));
                return;
            }

            var addressBook = new ContactAddressBook
            {
                Id = Guid.NewGuid(),
                MailAccountId = account.Id,
                SourceKind = ContactSourceKind.CardDav,
                DisplayName = name.Trim(),
                IsPendingRemoteOperation = true
            };

            await _requestDelegator.ExecuteAsync(account.Id, (IRequestBase[])[new AddressBookActionRequest(
                ContactSynchronizerOperation.CreateAddressBook,
                addressBook)]).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await ExecuteUIThread(() => ShowActionError(ex, ex.Message));
        }
    }

    /// <summary>
    /// Re-reads the editor's destinations. Address books come and go with account setup,
    /// contact access changes and synchronization, so this runs on every arrival and after
    /// each address book or synchronization change.
    /// </summary>
    private async Task RefreshCreateDestinationAvailabilityAsync()
    {
        var destinations = await _contactService.GetCreateDestinationsAsync().ConfigureAwait(false);
        var hasDestinations = destinations?.Any(destination => !destination.IsReadOnly) == true;
        var listDestinations = destinations?
            .Where(destination => !destination.IsReadOnly && destination.SourceKind is not (ContactSourceKind.Outlook or ContactSourceKind.Exchange))
            .ToList() ?? [];

        await ExecuteUIThread(() =>
        {
            _listDestinations = listDestinations;
            HasCreateDestinations = hasDestinations;
            HasListDestinations = listDestinations.Count > 0;
        }).ConfigureAwait(false);
    }

    partial void OnHasCreateDestinationsChanged(bool value) => ApplyMenuInteractionState();
    partial void OnHasListDestinationsChanged(bool value) => ApplyMenuInteractionState();

    private static bool IsLocalContactAccount(MailAccount account)
        => account.ContactIntegrationSource == AccountIntegrationSource.Local;

    /// <summary>
    /// Accounts that keep contacts on this device can always add an address book; CardDAV
    /// accounts only when their server allows creating one. Gmail and Outlook cannot.
    /// </summary>
    private async Task RefreshAddressBookCreationAvailabilityAsync()
    {
        var capableAccountIds = new HashSet<Guid>(_accounts.Values.Where(IsLocalContactAccount).Select(account => account.Id));
        if (_cardDavSynchronizationStore is not null)
        {
            foreach (var account in _accounts.Values.Where(account => account.ContactIntegrationSource == AccountIntegrationSource.Dav))
            {
                var state = await _cardDavSynchronizationStore.GetAccountStateAsync(account.Id).ConfigureAwait(false);
                if (state?.SupportsAddressBookCreation == true)
                    capableAccountIds.Add(account.Id);
            }
        }

        await ExecuteUIThread(() =>
        {
            _addressBookCreationAccountIds = capableAccountIds;
            OnPropertyChanged(nameof(CanCreateAddressBook));
            ApplyMenuInteractionState();
        });
    }

    /// <summary>
    /// Reconciles the sidebar without replacing its observable groups or unchanged items.
    /// </summary>
    private async Task BuildFiltersAsync()
    {
        var books = await _contactService.GetAddressBooksAsync().ConfigureAwait(false);
        var lists = await _contactService.GetContactListsAsync().ConfigureAwait(false);
        var listCounts = await _contactService.GetContactListCountsAsync().ConfigureAwait(false);
        var favoritesCount = await _contactService.GetFavoriteContactsCountAsync().ConfigureAwait(false);
        var categories = new List<MailCategory>();

        if (_mailCategoryService is not null)
        {
            foreach (var accountId in _accounts.Keys.ToList())
                categories.AddRange(await _mailCategoryService.GetCategoriesAsync(accountId).ConfigureAwait(false));
        }

        categories = [.. categories.OrderBy(category => category.Name, StringComparer.OrdinalIgnoreCase)];

        Interlocked.Increment(ref _suppressSelectedFilterReloadDepth);
        try
        {
            await ExecuteUIThread(() =>
            {
                var previousKind = SelectedFilter?.Kind;
                var previousAccountId = SelectedFilter?.AccountId;
                var previousBookId = SelectedFilter?.AddressBookId;
                var previousListId = SelectedFilter?.ListId;
                var previousCategoryId = SelectedFilter?.CategoryId;

                ReconcilePrimaryFilters(favoritesCount);
                ReconcileAccountFilters(books);
                ReconcileAddressBookFilters(books);
                ReconcileListFilters(lists, listCounts);
                ReconcileCategoryFilters(categories);
                ReconcileFilterGroups();

                var all = FilterGroups.SelectMany(group => group).ToList();
                SelectedFilter = previousKind switch
                {
                    ContactFilterKind.Favorites => all.FirstOrDefault(item => item.Kind == ContactFilterKind.Favorites),
                    ContactFilterKind.Account => all.FirstOrDefault(item => item.Kind == ContactFilterKind.Account && item.AccountId == previousAccountId),
                    ContactFilterKind.AddressBook => all.FirstOrDefault(item => item.AddressBookId == previousBookId),
                    ContactFilterKind.List => all.FirstOrDefault(item => item.ListId == previousListId),
                    ContactFilterKind.Category => all.FirstOrDefault(item => item.IsCategory && item.CategoryId == previousCategoryId),
                    _ => null
                } ?? all.FirstOrDefault();
            });
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSelectedFilterReloadDepth);
        }
    }

    private void ReconcilePrimaryFilters(int favoritesCount)
    {
        var all = _primaryFilterGroup.FirstOrDefault(item => item.Kind == ContactFilterKind.All);
        if (all is null)
        {
            all = ContactFilterViewModel.CreateAll(Translator.ContactsPage_AllContacts);
            AttachFilterCallbacks(all);
            _primaryFilterGroup.Insert(0, all);
        }
        else
        {
            all.Name = Translator.ContactsPage_AllContacts;
            MoveToIndex(_primaryFilterGroup, all, 0);
        }

        var favorites = _primaryFilterGroup.FirstOrDefault(item => item.Kind == ContactFilterKind.Favorites);
        if (favorites is null)
        {
            favorites = ContactFilterViewModel.CreateFavorites(Translator.ContactsPage_Favorites);
            AttachFilterCallbacks(favorites);
            _primaryFilterGroup.Insert(Math.Min(1, _primaryFilterGroup.Count), favorites);
        }
        else
        {
            favorites.Name = Translator.ContactsPage_Favorites;
            MoveToIndex(_primaryFilterGroup, favorites, 1);
        }

        favorites.Count = favoritesCount;
        RemoveFiltersExcept(_primaryFilterGroup, (ContactFilterViewModel[])[all, favorites]);
    }

    /// <summary>One row per account that holds an address book.</summary>
    private void ReconcileAccountFilters(IReadOnlyList<ContactAddressBook> books)
    {
        var accounts = books
            .Select(book => book.MailAccountId)
            .Distinct()
            .Where(_accounts.ContainsKey)
            .Select(accountId => _accounts[accountId])
            .OrderBy(account => account.Order)
            .ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var desired = new List<ContactFilterViewModel>(accounts.Count);

        for (var targetIndex = 0; targetIndex < accounts.Count; targetIndex++)
        {
            var account = accounts[targetIndex];
            var filter = _accountFilterGroup.FirstOrDefault(item => item.AccountId == account.Id);

            if (filter is null)
            {
                filter = ContactFilterViewModel.CreateAccount(account);
                AttachFilterCallbacks(filter);
                _accountFilterGroup.Insert(Math.Min(targetIndex, _accountFilterGroup.Count), filter);
            }
            else
            {
                filter.UpdateAccount(account);
            }

            MoveToIndex(_accountFilterGroup, filter, targetIndex);
            desired.Add(filter);
        }

        RemoveFiltersExcept(_accountFilterGroup, desired);
    }

    private void ReconcileAddressBookFilters(IReadOnlyList<ContactAddressBook> books)
    {
        var orderedBooks = books
            .OrderBy(item => _accounts.TryGetValue(item.MailAccountId, out var account) ? account.Name : string.Empty,
                StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(item => item.IsDefault)
            .ToList();
        var desired = new List<ContactFilterViewModel>(orderedBooks.Count);

        for (var targetIndex = 0; targetIndex < orderedBooks.Count; targetIndex++)
        {
            var book = orderedBooks[targetIndex];
            _accounts.TryGetValue(book.MailAccountId, out var account);
            var filter = _addressBookFilterGroup.FirstOrDefault(item => item.AddressBookId == book.Id);

            if (filter is null || filter.AccountId != book.MailAccountId)
            {
                var replacement = ContactFilterViewModel.CreateAddressBook(book, account);
                replacement.Name = GetAddressBookName(book, account);
                AttachFilterCallbacks(replacement);
                if (filter is null)
                    _addressBookFilterGroup.Insert(Math.Min(targetIndex, _addressBookFilterGroup.Count), replacement);
                else
                    _addressBookFilterGroup[_addressBookFilterGroup.IndexOf(filter)] = replacement;
                filter = replacement;
            }
            else
            {
                filter.Name = GetAddressBookName(book, account);
            }

            MoveToIndex(_addressBookFilterGroup, filter, targetIndex);
            desired.Add(filter);
        }

        RemoveFiltersExcept(_addressBookFilterGroup, desired);
    }

    private void ReconcileListFilters(
        IReadOnlyList<ContactList> lists,
        IReadOnlyDictionary<Guid, int> listCounts)
    {
        var desiredFilters = new List<ContactFilterViewModel>(lists.Count);
        var desiredLists = new List<ContactList>(lists.Count);

        for (var targetIndex = 0; targetIndex < lists.Count; targetIndex++)
        {
            var incomingList = lists[targetIndex];
            var filter = _listFilterGroup.FirstOrDefault(item => item.ListId == incomingList.Id);
            var list = filter?.List ?? ContactLists.FirstOrDefault(item => item.Id == incomingList.Id) ?? incomingList;
            CopyContactList(incomingList, list);

            if (filter is null)
            {
                filter = ContactFilterViewModel.CreateList(list);
                AttachFilterCallbacks(filter);
                _listFilterGroup.Insert(Math.Min(targetIndex, _listFilterGroup.Count), filter);
            }
            else
            {
                filter.Name = list.Name;
            }

            filter.Count = listCounts.TryGetValue(list.Id, out var count) ? count : 0;
            MoveToIndex(_listFilterGroup, filter, targetIndex);
            desiredFilters.Add(filter);
            desiredLists.Add(list);
        }

        RemoveFiltersExcept(_listFilterGroup, desiredFilters);
        ReconcileContactLists(desiredLists);
    }

    private void ReconcileCategoryFilters(IReadOnlyList<MailCategory> categories)
    {
        var desired = new List<ContactFilterViewModel>(categories.Count);

        for (var targetIndex = 0; targetIndex < categories.Count; targetIndex++)
        {
            var category = categories[targetIndex];
            var filter = _categoryFilterGroup.FirstOrDefault(item => item.CategoryId == category.Id);

            if (filter is null)
            {
                filter = ContactFilterViewModel.CreateCategory(category);
                AttachFilterCallbacks(filter);
                _categoryFilterGroup.Insert(Math.Min(targetIndex, _categoryFilterGroup.Count), filter);
            }
            else
            {
                filter.UpdateCategory(category);
            }

            MoveToIndex(_categoryFilterGroup, filter, targetIndex);
            desired.Add(filter);
        }

        RemoveFiltersExcept(_categoryFilterGroup, desired);
    }

    /// <summary>
    /// The categories the "Categorize" menu offers. Categories belong to an account, so a
    /// selection that spans accounts is offered none.
    /// </summary>
    public IReadOnlyList<MailCategory> GetAvailableCategories(IReadOnlyList<AccountContactViewModel> contacts)
    {
        var accountIds = contacts.Select(contact => contact.SourceContact.MailAccountId).Distinct().ToList();
        return accountIds.Count == 1
            ? _categoryFilterGroup.Where(filter => filter.AccountId == accountIds[0]).Select(filter => filter.Category).ToList()
            : [];
    }

    /// <summary>
    /// Applies the category to every target, or takes it off when all of them carry it.
    /// </summary>
    public async Task ToggleContactCategoryAsync(MailCategory category, IReadOnlyList<AccountContactViewModel> contacts)
    {
        if (category is null || contacts.Count == 0)
            return;

        var isAssignedToAll = contacts.All(contact => contact.Categories.Any(item => item.Id == category.Id));
        var requests = new List<IRequestBase>();

        foreach (var contact in contacts)
        {
            var hasCategory = contact.Categories.Any(item => item.Id == category.Id);
            if (isAssignedToAll)
                requests.Add(new ContactCategoryRequest(contact.SourceContact, contact.Categories.Where(item => item.Id != category.Id)));
            else if (!hasCategory)
                requests.Add(new ContactCategoryRequest(contact.SourceContact, contact.Categories.Append(category)));
        }

        try
        {
            await _requestDelegator.ExecuteAsync(category.MailAccountId, requests).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, ex.Message);
        }
    }

    private async Task CreateCategoryAsync(Guid? accountId)
    {
        if (_categoryEditor is null || accountId is not Guid id || !_accounts.TryGetValue(id, out var account))
            return;

        if (await _categoryEditor.CreateOrUpdateAsync(account))
        {
            // Show the new category where it was asked for.
            _categoriesExpander.IsExpanded = true;

            await BuildFiltersAsync();
            await ReloadContactsAsync();
        }
    }

    private async Task EditCategoryAsync(ContactFilterViewModel filter)
    {
        if (_categoryEditor is null || !_accounts.TryGetValue(filter.AccountId ?? Guid.Empty, out var account))
            return;

        if (await _categoryEditor.CreateOrUpdateAsync(account, filter.Category))
        {
            await BuildFiltersAsync();
            await ReloadContactsAsync();
        }
    }

    private async Task DeleteCategoryAsync(ContactFilterViewModel filter)
    {
        if (_categoryEditor is null || !_accounts.TryGetValue(filter.AccountId ?? Guid.Empty, out var account))
            return;

        if (await _categoryEditor.DeleteAsync(account, filter.Category))
        {
            await BuildFiltersAsync();
            await ReloadContactsAsync();
        }
    }

    private void ReconcileFilterGroups()
    {
        var desired = new List<ContactFilterGroup> { _primaryFilterGroup };

        if (_accountFilterGroup.Count > 0)
            desired.Add(_accountFilterGroup);

        if (_addressBookFilterGroup.Count > 0)
            desired.Add(_addressBookFilterGroup);

        if (_listFilterGroup.Count > 0)
            desired.Add(_listFilterGroup);

        if (_categoryFilterGroup.Count > 0)
            desired.Add(_categoryFilterGroup);

        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var group = desired[targetIndex];
            var currentIndex = FilterGroups.IndexOf(group);
            if (currentIndex < 0)
                FilterGroups.Insert(targetIndex, group);
            else if (currentIndex != targetIndex)
                FilterGroups.Move(currentIndex, targetIndex);
        }

        for (var index = FilterGroups.Count - 1; index >= 0; index--)
            if (!desired.Contains(FilterGroups[index]))
                FilterGroups.RemoveAt(index);

        SyncShellMenuItems();
    }

    private void ReconcileContactLists(IReadOnlyList<ContactList> desired)
    {
        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var list = desired[targetIndex];
            var currentIndex = ContactLists.IndexOf(list);
            if (currentIndex < 0)
                ContactLists.Insert(targetIndex, list);
            else if (currentIndex != targetIndex)
                ContactLists.Move(currentIndex, targetIndex);
        }

        for (var index = ContactLists.Count - 1; index >= 0; index--)
            if (!desired.Contains(ContactLists[index]))
                ContactLists.RemoveAt(index);
    }

    private static void RemoveFiltersExcept(
        ContactFilterGroup group,
        IReadOnlyCollection<ContactFilterViewModel> desired)
    {
        for (var index = group.Count - 1; index >= 0; index--)
            if (!desired.Contains(group[index]))
                group.RemoveAt(index);
    }

    private static void MoveToIndex(
        ContactFilterGroup group,
        ContactFilterViewModel filter,
        int targetIndex)
    {
        var currentIndex = group.IndexOf(filter);
        if (currentIndex != targetIndex)
            group.Move(currentIndex, targetIndex);
    }

    private static string GetAddressBookName(ContactAddressBook book, MailAccount account)
    {
        var name = string.IsNullOrWhiteSpace(book.DisplayName) ? account?.Name ?? AccountContactViewModel.SourceDisplayName(book.SourceKind) : book.DisplayName;
        if (book.IsPendingRemoteOperation) return $"{name} ({Translator.ContactsPage_Pending})";
        if (book.IsReadOnly) return $"{name} ({Translator.ContactsPage_ReadOnly})";
        return name;
    }

    private static void CopyContactList(ContactList source, ContactList target)
    {
        if (ReferenceEquals(source, target))
            return;

        target.Name = source.Name;
        target.Description = source.Description;
        target.ColorHex = source.ColorHex;
        target.SortOrder = source.SortOrder;
        target.CreatedAtUtc = source.CreatedAtUtc;
        target.ModifiedAtUtc = source.ModifiedAtUtc;
        target.MailAccountId = source.MailAccountId;
        target.AddressBookId = source.AddressBookId;
        target.RemoteId = source.RemoteId;
    }

    private static ContactAddressBook CloneAddressBook(ContactAddressBook source)
        => new()
        {
            Id = source.Id,
            MailAccountId = source.MailAccountId,
            SourceKind = source.SourceKind,
            RemoteId = source.RemoteId,
            ParentRemoteId = source.ParentRemoteId,
            DisplayName = source.DisplayName,
            IsDefault = source.IsDefault,
            IsReadOnly = source.IsReadOnly,
            IsPendingRemoteOperation = source.IsPendingRemoteOperation,
            DeltaToken = source.DeltaToken,
            LastSuccessfulSyncUtc = source.LastSuccessfulSyncUtc
        };

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        _isPageActive = false;
        Readiness.Deactivate();
        SetMenuInteractionEnabled(false);
        SelectedContacts.CollectionChanged -= SelectedContactsChanged;
        CancelPendingReload();
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        Messenger.Register<ContactSynchronizationCompleted>(this);
        Messenger.Register<ContactStateChanged>(this);
        Messenger.Register<ContactListStateChanged>(this);
        Messenger.Register<ContactListMembershipStateChanged>(this);
        Messenger.Register<ContactAddressBookStateChanged>(this);
        Messenger.Register<AccountUpdatedMessage>(this);
        Messenger.Register<AccountLayoutChanged>(this);
        Messenger.Register<PreferenceChangedMessage>(this);
        Messenger.Register<ContactShowRequested>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<ContactSynchronizationCompleted>(this);
        Messenger.Unregister<ContactStateChanged>(this);
        Messenger.Unregister<ContactListStateChanged>(this);
        Messenger.Unregister<ContactListMembershipStateChanged>(this);
        Messenger.Unregister<ContactAddressBookStateChanged>(this);
        Messenger.Unregister<AccountUpdatedMessage>(this);
        Messenger.Unregister<AccountLayoutChanged>(this);
        Messenger.Unregister<PreferenceChangedMessage>(this);
        Messenger.Unregister<ContactShowRequested>(this);
    }

    void IRecipient<ContactShowRequested>.Receive(ContactShowRequested message)
        => _ = ShowContactAsync(message.ContactId);

    /// <summary>Shows a contact opened from elsewhere, for example the person hub: all contacts, with it selected.</summary>
    public async Task ShowContactAsync(Guid contactId)
    {
        var all = _primaryFilterGroup.FirstOrDefault(filter => filter.Kind == ContactFilterKind.All);

        if (all != null && !ReferenceEquals(SelectedFilter, all))
        {
            await ExecuteUIThread(() =>
            {
                Interlocked.Increment(ref _suppressSelectedFilterReloadDepth);
                try { SelectedFilter = all; SelectedContact = null; }
                finally { Interlocked.Decrement(ref _suppressSelectedFilterReloadDepth); }
            });

            await ReloadContactsAsync();
        }

        await ExecuteUIThreadAsync(() => LoadAndSelectContactAsync(contactId));
    }

    void IRecipient<ContactSynchronizationCompleted>.Receive(ContactSynchronizationCompleted message)
    {
        if (_isPageActive && Volatile.Read(ref _explicitRefreshDepth) == 0)
            DebounceReconcile();

        if (_isPageActive)
        {
            _ = RefreshCreateDestinationAvailabilityAsync();

            // A synchronization can bring lists and categories the pane does not show yet.
            _ = BuildFiltersAsync();
        }
    }

    void IRecipient<ContactStateChanged>.Receive(ContactStateChanged message)
        => _ = ExecuteUIThread(() => ApplyContactState(message));

    void IRecipient<ContactListStateChanged>.Receive(ContactListStateChanged message)
        => _ = ExecuteUIThread(() => ApplyContactListState(message));

    void IRecipient<ContactListMembershipStateChanged>.Receive(ContactListMembershipStateChanged message)
        => _ = ExecuteUIThread(() => ApplyContactListMembershipState(message));

    void IRecipient<ContactAddressBookStateChanged>.Receive(ContactAddressBookStateChanged message)
    {
        _ = ExecuteUIThread(() => ApplyContactAddressBookState(message));

        if (_isPageActive)
            _ = RefreshCreateDestinationAvailabilityAsync();
    }

    void IRecipient<AccountUpdatedMessage>.Receive(AccountUpdatedMessage message)
        => _ = ExecuteUIThread(() => ApplyAccountUpdate(message.Account));

    async void IRecipient<AccountLayoutChanged>.Receive(AccountLayoutChanged message)
    {
        if (!_isPageActive)
            return;

        try
        {
            await LoadAccountsAsync();
            await BuildFiltersAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Failed to apply the new account layout to People.");
        }
    }

    void IRecipient<PreferenceChangedMessage>.Receive(PreferenceChangedMessage message)
    {
        // Reconciliation re-queries in the new order and replaces rows built with the old format.
        if (_isPageActive &&
            message.PropertyName is nameof(IPreferencesService.ContactSortOrder) or nameof(IPreferencesService.ContactNameDisplayFormat))
        {
            DebounceReconcile();
        }
    }

    /// <summary>
    /// Keeps the account rows on the latest account copy, so a finished Fix account
    /// removes their Fix button and lets them synchronize again.
    /// </summary>
    private void ApplyAccountUpdate(MailAccount account)
    {
        if (account is null || !_accounts.ContainsKey(account.Id))
            return;

        if (account.IsContactAccessEnabled)
            _accounts[account.Id] = account;

        foreach (var filter in _accountFilterGroup.Where(item => item.AccountId == account.Id))
        {
            filter.UpdateAccount(account);
        }

        RefreshShellSynchronizationState();
    }

    private void ApplyContactState(ContactStateChanged message)
    {
        if (!_isPageActive || message?.Contact is null)
            return;

        var existing = Contacts.FirstOrDefault(item => item.Id == message.Contact.Id);

        if (message.Change == OptimisticEntityChange.Delete)
        {
            RemoveContacts(new HashSet<Guid> { message.Contact.Id });
            return;
        }

        if (existing is null)
        {
            if (!ShouldDisplayContact(message.Contact))
                return;

            var created = CreateContactViewModel(message.Contact);
            Contacts.Add(created);
            AppendToGroup(created);
            TotalContactsCount++;
            return;
        }

        var previousInitialLetter = existing.InitialLetter;
        existing.ApplySnapshot(message.Contact);

        if (SelectedFilter?.Kind == ContactFilterKind.Favorites && !existing.IsFavorite)
        {
            RemoveContacts(new HashSet<Guid> { existing.Id });
            return;
        }

        if (SelectedFilter?.CategoryId is Guid selectedCategoryId && existing.Categories.All(category => category.Id != selectedCategoryId))
        {
            RemoveContacts(new HashSet<Guid> { existing.Id });
            return;
        }

        if (!string.Equals(previousInitialLetter, existing.InitialLetter, StringComparison.Ordinal))
        {
            RemoveFromGroups(existing);
            AppendToGroup(existing);
        }
    }

    private bool ShouldDisplayContact(AccountContact contact)
        => SelectedFilter?.Kind switch
        {
            ContactFilterKind.Favorites => contact.IsFavorite,
            ContactFilterKind.Account => SelectedFilter.AccountId == contact.MailAccountId,
            ContactFilterKind.AddressBook => SelectedFilter.AddressBookId == contact.AddressBookId,
            ContactFilterKind.List => false,
            ContactFilterKind.Category => contact.Categories?.Any(category => category.Id == SelectedFilter.CategoryId) == true,
            _ => true
        };

    private void ApplyContactListState(ContactListStateChanged message)
    {
        if (!_isPageActive || message?.List is null)
            return;

        var existingFilter = _listFilterGroup.FirstOrDefault(item => item.ListId == message.List.Id);

        if (message.Change == OptimisticEntityChange.Delete)
        {
            if (existingFilter is not null)
                RemoveContactList(existingFilter, SelectedFilter?.ListId == message.List.Id);
            return;
        }

        if (existingFilter is null)
        {
            AddContactList(message.List);
            return;
        }

        CopyContactList(message.List, existingFilter.List);
        existingFilter.Name = message.List.Name;
    }

    private void ApplyContactListMembershipState(ContactListMembershipStateChanged message)
    {
        if (!_isPageActive || message is null)
            return;

        var filter = _listFilterGroup.FirstOrDefault(item => item.ListId == message.ListId);
        if (filter is not null)
            filter.Count = Math.Max(0, filter.Count + (message.IsMember ? message.ContactIds.Count : -message.ContactIds.Count));

        if (!message.IsMember && SelectedFilter?.ListId == message.ListId)
            RemoveContacts(message.ContactIds.ToHashSet());
    }

    private void ApplyContactAddressBookState(ContactAddressBookStateChanged message)
    {
        if (!_isPageActive || message?.AddressBook is null)
            return;

        var existing = _addressBookFilterGroup.FirstOrDefault(item => item.AddressBookId == message.AddressBook.Id);
        if (message.Change == OptimisticEntityChange.Delete)
        {
            if (existing is not null)
            {
                if (ReferenceEquals(SelectedFilter, existing))
                    SelectedFilter = _primaryFilterGroup.FirstOrDefault(item => item.Kind == ContactFilterKind.All);

                _addressBookFilterGroup.Remove(existing);
                ReconcileFilterGroups();
            }

            return;
        }

        if (!_accounts.TryGetValue(message.AddressBook.MailAccountId, out var account))
            return;

        var replacement = ContactFilterViewModel.CreateAddressBook(message.AddressBook, account);
        AttachFilterCallbacks(replacement);

        if (existing is null)
            _addressBookFilterGroup.Add(replacement);
        else
            _addressBookFilterGroup[_addressBookFilterGroup.IndexOf(existing)] = replacement;

        if (ReferenceEquals(SelectedFilter, existing))
            SelectedFilter = replacement;

        ReconcileFilterGroups();
    }
    private async void SelectedContactsChanged(object sender, NotifyCollectionChangedEventArgs e) => await ExecuteUIThread(() => SelectedContactsCount = SelectedContacts.Count);
    private async void ContactsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => await ExecuteUIThread(() => OnPropertyChanged(nameof(IsEmpty)));

    [RelayCommand]
    private async Task RefreshContactsAsync()
        => await SynchronizeAccountsAsync(_accounts.Values.Where(CanSynchronizeContacts)).ConfigureAwait(false);

    private Task SynchronizeAccountAsync(Guid accountId)
        => _accounts.TryGetValue(accountId, out var account) && CanSynchronizeContacts(account)
            ? SynchronizeAccountsAsync(new[] { account })
            : Task.CompletedTask;

    /// <summary>
    /// An account waiting for a sign-in is left to its Fix account entry, because
    /// synchronizing it can only fail.
    /// </summary>
    private static bool CanSynchronizeContacts(MailAccount account)
        => account.IsContactAccessGranted && !account.RequiresAttention(WinoApplicationMode.Contacts);

    private async Task SynchronizeAccountsAsync(IEnumerable<MailAccount> accounts)
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        Interlocked.Increment(ref _explicitRefreshDepth);
        CancelPendingReload();
        try
        {
            foreach (var account in accounts)
            {
                var result = await _synchronizationManager.SynchronizeContactsAsync(new() { AccountId = account.Id, Type = ContactSynchronizationType.Delta }).ConfigureAwait(false);
                if (result.CompletedState is SynchronizationCompletedState.Success or SynchronizationCompletedState.Canceled)
                    continue;

                var accountLabel = string.IsNullOrWhiteSpace(account.Name)
                    ? account.Address
                    : string.IsNullOrWhiteSpace(account.Address) || account.Name == account.Address
                        ? account.Name
                        : $"{account.Name} ({account.Address})";

                await ExecuteUIThread(() => _dialogService.InfoBarMessage(
                    Translator.ContactInfoBar_SyncFailedTitle,
                    string.Format(Translator.ContactEditor_AccountRefreshFailed, accountLabel),
                    InfoBarMessageType.Warning));
            }

            await RefreshAddressBookCreationAvailabilityAsync().ConfigureAwait(false);
            await ReconcileContactsAsync().ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _explicitRefreshDepth);
            await ExecuteUIThread(() => IsRefreshing = false);
        }
    }

    [RelayCommand]
    private async Task ReloadContactsAsync()
    {
        var queryVersion = ++_currentQueryVersion;
        _currentOffset = 0;
        await ExecuteUIThread(() => { HasMoreContacts = false; SelectedContacts.Clear(); });
        await LoadContactsPageAsync(queryVersion, true).ConfigureAwait(false);
    }

    [RelayCommand(CanExecute = nameof(CanLoadMoreContacts))]
    private Task LoadMoreContactsAsync() => LoadContactsPageAsync(_currentQueryVersion, false);

    private async Task LoadContactsPageAsync(int queryVersion, bool reset)
    {
        await _loadSemaphore.WaitAsync().ConfigureAwait(false);

        try
        {
            if (queryVersion != _currentQueryVersion)
                return;

            await ExecuteUIThread(() => { if (reset) IsLoading = true; else IsLoadingMore = true; });

            try
            {
                var filter = SelectedFilter?.ToQueryFilter(null)
                    ?? new ContactQueryFilter(ExcludeRootContacts: true);

                var page = await _contactService.GetContactsPageAsync(filter, _currentOffset, ContactPageSize, _preferencesService?.ContactSortOrder ?? ContactSortOrder.ProviderDisplayName).ConfigureAwait(false);

                if (queryVersion != _currentQueryVersion)
                    return;

                await ExecuteUIThread(() =>
                {
                    if (reset)
                    {
                        Contacts.Clear();
                        ContactGroups.Clear();
                    }

                    foreach (var contact in page.Contacts)
                    {
                        _accounts.TryGetValue(contact.MailAccountId, out var account);
                        var item = CreateContactViewModel(contact);
                        Contacts.Add(item);
                        AppendToGroup(item);
                    }

                    TotalContactsCount = page.TotalCount;
                    HasMoreContacts = page.HasMore;
                    _currentOffset = Contacts.Count;
                });
            }
            catch (Exception ex)
            {
                _dialogService.InfoBarMessage(Translator.ContactInfoBar_ErrorTitle,
                    string.Format(Translator.ContactInfoBar_FailedToLoadContacts, ex.Message), InfoBarMessageType.Error);
            }
            finally
            {
                await ExecuteUIThread(() => { if (reset) IsLoading = false; else IsLoadingMore = false; });
            }
        }
        finally
        {
            _loadSemaphore.Release();
        }
    }

    public async Task<IReadOnlyList<AccountContactViewModel>> SearchContactsAsync(string queryText, int limit)
    {
        var search = queryText?.Trim();
        if (string.IsNullOrWhiteSpace(search))
            return [];

        var filter = SelectedFilter?.ToQueryFilter(search)
            ?? new ContactQueryFilter(SearchQuery: search, ExcludeRootContacts: true);
        var page = await _contactService.GetContactsPageAsync(filter, 0, Math.Max(1, limit), _preferencesService?.ContactSortOrder ?? ContactSortOrder.ProviderDisplayName).ConfigureAwait(false);

        return page.Contacts.Select(contact =>
        {
            _accounts.TryGetValue(contact.MailAccountId, out var account);
            return CreateContactViewModel(contact);
        }).ToList();
    }

    public async Task<AccountContactViewModel> LoadAndSelectContactAsync(Guid contactId)
    {
        var queryVersion = _currentQueryVersion;
        var contact = Contacts.FirstOrDefault(item => item.Id == contactId);

        while (contact is null && HasMoreContacts && queryVersion == _currentQueryVersion)
        {
            await LoadContactsPageAsync(queryVersion, false);
            contact = Contacts.FirstOrDefault(item => item.Id == contactId);
        }

        if (contact is not null && queryVersion == _currentQueryVersion)
        {
            SelectedContact = contact;
        }

        return contact;
    }

    [RelayCommand(CanExecute = nameof(HasCreateDestinations))]
    private Task AddContactAsync()
    {
        _navigationService.Navigate(WinoPage.ContactEditPage, new ContactEditNavigationParameter());
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void EditContact(AccountContactViewModel contact)
    {
        if (contact?.IsEditable == true)
            _navigationService.Navigate(WinoPage.ContactEditPage, new ContactEditNavigationParameter(contact.Id));
    }

    [RelayCommand]
    private Task DeleteContactAsync(AccountContactViewModel contact)
        => DeleteContactsAsync(contact is null ? Array.Empty<AccountContactViewModel>() : new[] { contact });

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedContacts))]
    private Task DeleteSelectedContactsAsync() => DeleteContactsAsync(SelectedContacts);

    public async Task DeleteContactsAsync(IEnumerable<AccountContactViewModel> targets)
    {
        var contacts = targets.Where(item => item.IsEditable).Select(item => item.SourceContact).DistinctBy(item => item.Id).ToList();
        if (contacts.Count == 0)
            return;

        var message = contacts.Count == 1
            ? string.Format(Translator.ContactConfirmDialog_DeleteMessage, contacts[0].DisplayValue)
            : string.Format(Translator.ContactConfirmDialog_DeleteMultipleMessage, contacts.Count);
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            message, contacts.Count == 1 ? Translator.ContactConfirmDialog_DeleteTitle : Translator.ContactsPage_DeleteSelectedContacts,
            Translator.ContactConfirmDialog_DeleteButton);

        if (confirmed)
            await DeleteContactsInternalAsync(contacts).ConfigureAwait(false);
    }

    private async Task DeleteContactsInternalAsync(IEnumerable<AccountContact> contacts)
    {
        try
        {
            var requests = contacts
                .Select(contact => new ContactOperationPreparationRequest(ContactSynchronizerOperation.Delete, contact))
                .ToList();

            if (requests.Count == 0)
                return;

            Interlocked.Increment(ref _explicitRefreshDepth);
            try
            {
                await _requestDelegator.ExecuteAsync(requests).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref _explicitRefreshDepth);
            }

            var deletedIds = requests.Select(request => request.Contact.Id).ToHashSet();
            await ExecuteUIThread(() => RemoveContacts(deletedIds));
            _accessibilityAnnouncements?.Announce(Translator.AccessibilityMode_AnnounceContactDeleted);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, string.Format(Translator.ContactInfoBar_FailedToDeleteContacts, ex.Message));
        }
    }

    /// <summary>
    /// Appends a contact to its alphabetical section. The query is ordered by SortKey,
    /// so a page never introduces a section that is already closed.
    /// </summary>
    private void AppendToGroup(AccountContactViewModel contact)
    {
        var key = contact.InitialLetter;
        var group = ContactGroups.Count > 0 ? ContactGroups[^1] : null;

        if (group is null || !string.Equals(group.Key, key, StringComparison.Ordinal))
        {
            group = ContactGroups.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));
            if (group is null)
            {
                group = new ContactGroup(key);
                ContactGroups.Add(group);
            }
        }

        group.Add(contact);
    }

    private void RemoveFromGroups(AccountContactViewModel contact)
    {
        foreach (var group in ContactGroups.ToList())
        {
            if (!group.Remove(contact))
                continue;

            if (group.Count == 0)
                ContactGroups.Remove(group);
            break;
        }
    }

    private void RemoveContacts(IReadOnlySet<Guid> contactIds)
    {
        if (contactIds.Count == 0)
            return;

        foreach (var contact in Contacts.Where(item => contactIds.Contains(item.Id)).ToList())
        {
            Contacts.Remove(contact);
            RemoveFromGroups(contact);
            SelectedContacts.Remove(contact);
        }

        if (SelectedContact is not null && contactIds.Contains(SelectedContact.Id))
            SelectedContact = null;

        TotalContactsCount = Math.Max(0, TotalContactsCount - contactIds.Count);
        _currentOffset = Contacts.Count;
    }

    [RelayCommand]
    private Task ToggleFavoriteAsync(AccountContactViewModel contact)
        => FavoriteContactsAsync(contact is null ? Array.Empty<AccountContactViewModel>() : new[] { contact });

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedContacts))]
    private Task FavoriteSelectedContactsAsync() => FavoriteContactsAsync(SelectedContacts);

    public async Task FavoriteContactsAsync(IEnumerable<AccountContactViewModel> targets)
    {
        var contacts = targets.DistinctBy(item => item.Id).ToList();
        if (contacts.Count == 0) return;

        // Mixed selections become fully favorited rather than toggling item by item.
        var target = contacts.Any(item => !item.IsFavorite);
        try
        {
            foreach (var contact in contacts)
            {
                var original = RequestEntityCloner.Contact(contact.SourceContact);
                var desired = RequestEntityCloner.Contact(contact.SourceContact);
                desired.IsFavorite = target;

                await _requestDelegator.ExecuteLocalAsync(new ApplicationLocalContactRequest(
                    ApplicationLocalContactOperation.SetFavorite,
                    desired,
                    original)).ConfigureAwait(false);
            }

            await RefreshFavoritesCountAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, ex.Message);
        }
    }

    private async Task RefreshFavoritesCountAsync()
    {
        var count = await _contactService.GetFavoriteContactsCountAsync().ConfigureAwait(false);
        await ExecuteUIThread(() =>
        {
            var favorites = FilterGroups.SelectMany(group => group).FirstOrDefault(item => item.Kind == ContactFilterKind.Favorites);
            if (favorites is not null) favorites.Count = count;
        });
    }

    /// <summary>
    /// A list is always created for one account. It goes to that account's default
    /// address book and is stored the way the address book is.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasListDestinations))]
    private async Task CreateListAsync()
    {
        var destinations = _listDestinations;
        var accounts = destinations
            .Select(destination => destination.MailAccountId)
            .Distinct()
            .Where(_accounts.ContainsKey)
            .Select(accountId => _accounts[accountId])
            .ToList();

        if (accounts.Count == 0) return;

        var activeAccountId = GetActiveAccountId();
        var result = await _dialogService.ShowNewContactListDialogAsync(
            accounts, accounts.FirstOrDefault(account => account.Id == activeAccountId));

        if (result is null || string.IsNullOrWhiteSpace(result.Name)) return;

        var destination = destinations
            .Where(item => item.MailAccountId == result.Account.Id)
            .OrderByDescending(item => item.IsDefault)
            .First();

        // The new list shows up under its account.
        _activeAccountId = destination.MailAccountId;

        try
        {
            var now = DateTime.UtcNow;
            var list = new ContactList
            {
                Id = Guid.NewGuid(),
                Name = result.Name.Trim(),
                MailAccountId = destination.MailAccountId,
                AddressBookId = destination.AddressBookId,
                SortOrder = ContactLists.Count,
                CreatedAtUtc = now,
                ModifiedAtUtc = now
            };

            await ExecuteListRequestAsync(new ContactListRequest(ContactSynchronizerOperation.CreateList, list)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, ex.Message);
        }
    }

    [RelayCommand]
    private async Task RenameListAsync(ContactFilterViewModel filter)
    {
        if (filter?.Category is not null)
        {
            await EditCategoryAsync(filter);
            return;
        }

        if (filter?.CanManageRemoteAddressBook == true)
        {
            var remoteName = await _dialogService.ShowTextInputDialogAsync(
                filter.AddressBook.DisplayName, Translator.ContactsPage_RenameAddressBook,
                Translator.ContactList_NameHeader, Translator.Buttons_Save);
            if (string.IsNullOrWhiteSpace(remoteName) || string.Equals(remoteName.Trim(), filter.AddressBook.DisplayName, StringComparison.Ordinal)) return;
            var original = CloneAddressBook(filter.AddressBook);
            var desired = CloneAddressBook(filter.AddressBook);
            desired.DisplayName = remoteName.Trim();
            desired.IsPendingRemoteOperation = true;

            await ExecuteAddressBookRequestAsync(new AddressBookActionRequest(
                ContactSynchronizerOperation.RenameAddressBook,
                desired,
                original)).ConfigureAwait(false);
            return;
        }

        if (filter?.CanManageLocalAddressBook == true)
        {
            await RenameLocalAddressBookAsync(filter.AddressBook).ConfigureAwait(false);
            return;
        }

        if (filter?.List is null) return;

        var name = await _dialogService.ShowTextInputDialogAsync(
            filter.List.Name, Translator.ContactList_RenameTitle, Translator.ContactList_NameHeader, Translator.Buttons_Save);

        if (string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), filter.List.Name, StringComparison.Ordinal)) return;

        try
        {
            var original = RequestEntityCloner.ContactList(filter.List);
            var desired = RequestEntityCloner.ContactList(filter.List);
            desired.Name = name.Trim();

            await ExecuteListRequestAsync(new ContactListRequest(ContactSynchronizerOperation.RenameList, desired, original)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteListAsync(ContactFilterViewModel filter)
    {
        if (filter?.Category is not null)
        {
            await DeleteCategoryAsync(filter);
            return;
        }

        if (filter?.CanManageRemoteAddressBook == true)
        {
            var remoteConfirmed = await _dialogService.ShowConfirmationDialogAsync(
                string.Format(Translator.ContactsPage_DeleteAddressBookMessage, filter.AddressBook.DisplayName),
                Translator.ContactsPage_DeleteAddressBookTitle,
                Translator.ContactConfirmDialog_DeleteButton);
            if (!remoteConfirmed) return;
            await ExecuteAddressBookRequestAsync(new AddressBookActionRequest(
                ContactSynchronizerOperation.DeleteAddressBook,
                filter.AddressBook,
                filter.AddressBook)).ConfigureAwait(false);
            return;
        }

        if (filter?.CanManageLocalAddressBook == true)
        {
            if (filter.CanDelete)
                await DeleteLocalAddressBookAsync(filter.AddressBook).ConfigureAwait(false);

            return;
        }

        if (filter?.List is null) return;

        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.ContactConfirmDialog_DeleteListMessage, filter.List.Name),
            Translator.ContactConfirmDialog_DeleteListTitle,
            Translator.ContactConfirmDialog_DeleteButton);

        if (!confirmed) return;

        try
        {
            var wasSelected = SelectedFilter?.ListId == filter.List.Id;

            await ExecuteListRequestAsync(new ContactListRequest(ContactSynchronizerOperation.DeleteList, filter.List, filter.List)).ConfigureAwait(false);

            if (wasSelected)
                await ReconcileContactsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, ex.Message);
        }
    }

    private async Task RenameLocalAddressBookAsync(ContactAddressBook addressBook)
    {
        var name = await _dialogService.ShowTextInputDialogAsync(
            addressBook.DisplayName, Translator.ContactsPage_RenameAddressBook,
            Translator.ContactList_NameHeader, Translator.Buttons_Save);
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), addressBook.DisplayName, StringComparison.Ordinal)) return;

        try
        {
            var renamed = await _contactService.RenameLocalAddressBookAsync(addressBook.Id, name.Trim()).ConfigureAwait(false);
            Messenger.Send(new ContactAddressBookStateChanged(renamed, OptimisticEntityChange.Upsert, EntityUpdateSource.Server));
        }
        catch (Exception ex)
        {
            await ExecuteUIThread(() => _dialogService.InfoBarMessage(Translator.ContactInfoBar_ErrorTitle, ex.Message, InfoBarMessageType.Error));
        }
    }

    private async Task DeleteLocalAddressBookAsync(ContactAddressBook addressBook)
    {
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.ContactsPage_DeleteLocalAddressBookMessage, addressBook.DisplayName),
            Translator.ContactsPage_DeleteAddressBookTitle,
            Translator.ContactConfirmDialog_DeleteButton);
        if (!confirmed) return;

        try
        {
            await _contactService.DeleteLocalAddressBookAsync(addressBook.Id).ConfigureAwait(false);
            Messenger.Send(new ContactAddressBookStateChanged(CloneAddressBook(addressBook), OptimisticEntityChange.Delete, EntityUpdateSource.Server));

            // Its lists and contacts went with it.
            await BuildFiltersAsync().ConfigureAwait(false);
            await ReconcileContactsAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await ExecuteUIThread(() => _dialogService.InfoBarMessage(Translator.ContactInfoBar_ErrorTitle, ex.Message, InfoBarMessageType.Error));
        }
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedContacts))]
    private async Task AddSelectedToListAsync(ContactList list)
    {
        if (list is null) return;

        var ids = SelectedContacts.Select(item => item.Id).Distinct().ToList();
        await AssignContactsToListAsync(list, ids).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ContactList>> GetAssignableListsAsync(AccountContactViewModel contact)
    {
        return await GetAssignableListsAsync(contact is null ? Array.Empty<AccountContactViewModel>() : new[] { contact });
    }

    public async Task<IReadOnlyList<ContactList>> GetAssignableListsAsync(IReadOnlyList<AccountContactViewModel> contacts)
    {
        // A list only takes contacts of its own address book.
        var availableLists = ContactLists
            .Where(list => contacts.All(contact => contact.SourceContact.AddressBookId == list.AddressBookId))
            .ToList();

        try
        {
            if (contacts.Count == 0)
                return Array.Empty<ContactList>();

            HashSet<Guid> assignedListIdSet = null;
            foreach (var contact in contacts)
            {
                var assignedListIds = await _contactService.GetListIdsForContactAsync(contact.Id).ConfigureAwait(false);
                if (assignedListIdSet is null)
                    assignedListIdSet = assignedListIds.ToHashSet();
                else
                    assignedListIdSet.IntersectWith(assignedListIds);
            }

            return availableLists
                .Where(list => !assignedListIdSet.Contains(list.Id))
                .ToList();
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.ContactInfoBar_ErrorTitle, ex.Message, InfoBarMessageType.Error);
            return [];
        }
    }

    public async Task AssignContactsToListAsync(ContactList list, IEnumerable<Guid> contactIds)
    {
        if (list is null)
            return;

        var ids = contactIds?.Where(id => id != Guid.Empty).Distinct().ToList() ?? [];
        if (ids.Count == 0)
            return;

        // A list only takes contacts of its own address book.
        if (Contacts.Any(contact => ids.Contains(contact.Id) && contact.SourceContact.AddressBookId != list.AddressBookId))
        {
            _dialogService.InfoBarMessage(
                Translator.ContactInfoBar_ErrorTitle,
                Translator.ContactList_SynchronizedListForeignContact,
                InfoBarMessageType.Error);
            return;
        }

        try
        {
            await ExecuteListRequestAsync(new ContactListRequest(
                ContactSynchronizerOperation.UpdateListMembers, list, addedContactIds: ids)).ConfigureAwait(false);
            _dialogService.InfoBarMessage(
                Translator.ContactList_AddedTitle,
                string.Format(Translator.ContactList_AddedMessage, ids.Count, list.Name),
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, ex.Message);
        }
    }

    // Capture the action targets before the flyout awaits list membership queries.
    public IReadOnlyList<AccountContactViewModel> ResolveContactContextTargets(AccountContactViewModel contact)
    {
        if (contact is null)
            return Array.Empty<AccountContactViewModel>();

        var selected = SelectedContacts.DistinctBy(item => item.Id).ToList();
        return selected.Count > 1 && selected.Any(item => item.Id == contact.Id)
            ? selected
            : new[] { contact };
    }

    public IReadOnlyList<Guid> ResolveContactDragIds(IEnumerable<AccountContactViewModel> draggedContacts)
    {
        var dragged = draggedContacts?
            .Where(contact => contact is not null)
            .DistinctBy(contact => contact.Id)
            .ToList() ?? [];
        var selected = SelectedContacts.DistinctBy(contact => contact.Id).ToList();

        if (selected.Count > 1)
        {
            var selectedIds = selected.Select(contact => contact.Id).ToHashSet();
            if (dragged.Any(contact => selectedIds.Contains(contact.Id)))
                return selected.Select(contact => contact.Id).ToList();
        }

        return dragged.Select(contact => contact.Id).ToList();
    }

    [RelayCommand]
    private async Task RemoveFromCurrentListAsync(AccountContactViewModel contact)
    {
        if (contact is null || SelectedFilter?.ListId is not Guid listId) return;

        try
        {
            var list = ContactLists.FirstOrDefault(item => item.Id == listId);
            if (list is null)
                return;

            await ExecuteListRequestAsync(new ContactListRequest(
                ContactSynchronizerOperation.UpdateListMembers, list, removedContactIds: (Guid[])[contact.Id])).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ShowActionError(ex, ex.Message);
        }
    }

    private async Task ExecuteAddressBookRequestAsync(AddressBookActionRequest request)
    {
        try
        {
            await _requestDelegator.ExecuteAsync(request.MailAccountId, (IRequestBase[])[request]).ConfigureAwait(false);
        }
        catch (AppLockedException ex)
        {
            _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, ex.Message, InfoBarMessageType.Warning);
        }
    }

    private void ShowActionError(Exception ex, string message)
    {
        if (ex is AppLockedException)
            _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, ex.Message, InfoBarMessageType.Warning);
        else
            _dialogService.InfoBarMessage(Translator.ContactInfoBar_ErrorTitle, message, InfoBarMessageType.Error);
    }

    /// <summary>Hands a list change to the synchronizer of the account that owns the list.</summary>
    private Task ExecuteListRequestAsync(ContactListRequest request)
        => _requestDelegator.ExecuteAsync(request.MailAccountId, new IRequestBase[] { request });

    private void AddContactList(ContactList list)
    {
        if (ContactLists.All(item => item.Id != list.Id))
            ContactLists.Add(list);

        if (_listFilterGroup.All(item => item.ListId != list.Id))
        {
            var filter = ContactFilterViewModel.CreateList(list);
            AttachFilterCallbacks(filter);
            _listFilterGroup.Add(filter);
        }

        ReconcileFilterGroups();
    }

    private void RemoveContactList(ContactFilterViewModel filter, bool wasSelected)
    {
        if (wasSelected)
        {
            Interlocked.Increment(ref _suppressSelectedFilterReloadDepth);
            try
            {
                SelectedFilter = _primaryFilterGroup.FirstOrDefault(item => item.Kind == ContactFilterKind.All);
            }
            finally
            {
                Interlocked.Decrement(ref _suppressSelectedFilterReloadDepth);
            }
        }

        _listFilterGroup.Remove(filter);
        var list = ContactLists.FirstOrDefault(item => item.Id == filter.ListId);
        if (list is not null)
            ContactLists.Remove(list);

        ReconcileFilterGroups();
    }

    private async Task RefreshListCountsAsync()
    {
        var listCounts = await _contactService.GetContactListCountsAsync().ConfigureAwait(false);
        await ExecuteUIThread(() =>
        {
            foreach (var filter in _listFilterGroup)
                filter.Count = filter.ListId is Guid listId && listCounts.TryGetValue(listId, out var count) ? count : 0;
        });
    }

    private static bool CanComposeToContact(AccountContactViewModel contact)
        => !string.IsNullOrWhiteSpace(contact?.SourceContact?.PrimaryEmailAddress);

    [RelayCommand(CanExecute = nameof(CanComposeToContact))]
    private void ComposeToContact(AccountContactViewModel contact)
        => ComposeToContacts(contact is null ? Array.Empty<AccountContactViewModel>() : new[] { contact });

    public void ComposeToContacts(IEnumerable<AccountContactViewModel> contacts)
    {
        var addresses = contacts.Select(contact => contact.SourceContact.PrimaryEmailAddress)
            .Where(address => !string.IsNullOrWhiteSpace(address))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Uri.EscapeDataString).ToList();
        if (addresses.Count == 0)
            return;

        // Reuse the mailto activation path: the shell picks the account and creates the draft.
        _activationStateService.MailToUri = new MailToUri($"mailto:{string.Join(",", addresses)}");
        Messenger.Send(new MailtoProtocolMessageRequested());
    }

    private static bool CanCallContact(AccountContactViewModel contact) => contact?.CanCall == true;

    [RelayCommand(CanExecute = nameof(CanCallContact))]
    private async Task CallContactAsync(AccountContactViewModel contact)
    {
        if (_externalLauncher is null || PhoneNumberUri.Create(contact?.PrimaryPhoneNumber) is not { } phoneUri)
            return;

        try
        {
            (await _externalLauncher.LaunchUriAsync(phoneUri)).ThrowIfNotSucceeded();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Failed to start a call.");
            await ExecuteUIThread(() => _dialogService.InfoBarMessage(
                Translator.ContactAction_Call,
                Translator.ContactAction_CallFailed,
                InfoBarMessageType.Error));
        }
    }

    [RelayCommand] private void ClearSelectedContact() => SelectedContact = null;

    partial void OnSelectedFilterChanged(ContactFilterViewModel value)
    {
        if (value?.Kind == ContactFilterKind.Account)
            _activeAccountId = value.AccountId;

        ApplyFilterSelectionStates();

        // The navigation pane binds its selection through IShellMenuProvider.SelectedMenuItem.
        OnPropertyChanged(nameof(IShellMenuProvider.SelectedMenuItem));

        // The lists at the end of the pane follow the active account.
        _ = SyncShellMenuItemsAfterSelectionAsync();

        if (value is null || Volatile.Read(ref _suppressSelectedFilterReloadDepth) > 0) return;

        SelectedContact = null;
        _ = ReloadContactsAsync();
    }

    [RelayCommand] private async Task ToggleSelection() => await ExecuteUIThread(() => { IsSelectionMode = !IsSelectionMode; if (!IsSelectionMode) SelectedContacts.Clear(); });
    [RelayCommand] private async Task SelectAllContacts() => await ExecuteUIThread(() => { SelectedContacts.Clear(); foreach (var contact in Contacts) SelectedContacts.Add(contact); });
    [RelayCommand] private async Task ClearSelection() => await ExecuteUIThread(SelectedContacts.Clear);

    private async Task ReconcileContactsAsync()
    {
        var queryVersion = _currentQueryVersion;
        await _loadSemaphore.WaitAsync().ConfigureAwait(false);

        try
        {
            if (queryVersion != _currentQueryVersion)
                return;

            var filter = SelectedFilter?.ToQueryFilter(null)
                ?? new ContactQueryFilter(ExcludeRootContacts: true);
            var pageSize = Math.Max(ContactPageSize, Contacts.Count);
            var page = await _contactService.GetContactsPageAsync(filter, 0, pageSize, _preferencesService?.ContactSortOrder ?? ContactSortOrder.ProviderDisplayName).ConfigureAwait(false);

            if (queryVersion != _currentQueryVersion)
                return;

            var updatedContacts = page.Contacts.Select(CreateContactViewModel).ToList();
            await ExecuteUIThread(() => ReconcileContacts(updatedContacts, page));
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(
                Translator.ContactInfoBar_ErrorTitle,
                string.Format(Translator.ContactInfoBar_FailedToLoadContacts, ex.Message),
                InfoBarMessageType.Error);
        }
        finally
        {
            _loadSemaphore.Release();
        }
    }

    private AccountContactViewModel CreateContactViewModel(AccountContact contact)
    {
        _accounts.TryGetValue(contact.MailAccountId, out var account);
        return new AccountContactViewModel(
            contact,
            account?.Name,
            account is null || !account.IsContactReauthorizationRequired,
            _preferencesService?.ContactNameDisplayFormat ?? ContactNameDisplayFormat.ProviderDisplayName,
            _preferencesService?.ContactSortOrder ?? ContactSortOrder.ProviderDisplayName)
        {
            AccountLabelColorHex = account?.AccountColorHex ?? string.Empty,
            IsSourceLabelVisible = _accounts.Count > 1 && SelectedFilter is null or { Kind: ContactFilterKind.All or ContactFilterKind.Favorites }
        };
    }

    private void ReconcileContacts(
        IReadOnlyList<AccountContactViewModel> updatedContacts,
        PagedContactsResult page)
    {
        var selectedIds = SelectedContacts.Select(item => item.Id).ToHashSet();
        var selectedContactId = SelectedContact?.Id;

        for (var targetIndex = 0; targetIndex < updatedContacts.Count; targetIndex++)
        {
            var updated = updatedContacts[targetIndex];
            var existingIndex = Contacts.IndexOf(Contacts.FirstOrDefault(item => item.Id == updated.Id));

            if (existingIndex < 0)
            {
                Contacts.Insert(targetIndex, updated);
                continue;
            }

            if (existingIndex != targetIndex)
                Contacts.Move(existingIndex, targetIndex);

            if (RequiresReplacement(Contacts[targetIndex], updated))
                Contacts[targetIndex] = updated;
        }

        while (Contacts.Count > updatedContacts.Count)
            Contacts.RemoveAt(Contacts.Count - 1);

        ReconcileContactGroups();

        SelectedContacts.Clear();
        foreach (var contact in Contacts.Where(item => selectedIds.Contains(item.Id)))
            SelectedContacts.Add(contact);

        SelectedContact = selectedContactId is Guid id
            ? Contacts.FirstOrDefault(item => item.Id == id)
            : null;
        TotalContactsCount = page.TotalCount;
        HasMoreContacts = page.HasMore;
        _currentOffset = Contacts.Count;
    }

    private void ReconcileContactGroups()
    {
        var desiredGroups = Contacts
            .GroupBy(contact => contact.InitialLetter)
            .Select(group => (group.Key, Contacts: group.ToList()))
            .ToList();

        for (var targetGroupIndex = 0; targetGroupIndex < desiredGroups.Count; targetGroupIndex++)
        {
            var desired = desiredGroups[targetGroupIndex];
            var group = ContactGroups.FirstOrDefault(item => string.Equals(item.Key, desired.Key, StringComparison.Ordinal));

            if (group is null)
            {
                group = new ContactGroup(desired.Key);
                ContactGroups.Insert(targetGroupIndex, group);
            }
            else
            {
                var currentGroupIndex = ContactGroups.IndexOf(group);
                if (currentGroupIndex != targetGroupIndex)
                    ContactGroups.Move(currentGroupIndex, targetGroupIndex);
            }

            ReconcileGroup(group, desired.Contacts);
        }

        while (ContactGroups.Count > desiredGroups.Count)
            ContactGroups.RemoveAt(ContactGroups.Count - 1);
    }

    private static void ReconcileGroup(
        ContactGroup group,
        IReadOnlyList<AccountContactViewModel> desiredContacts)
    {
        for (var targetIndex = 0; targetIndex < desiredContacts.Count; targetIndex++)
        {
            var desired = desiredContacts[targetIndex];
            var currentIndex = group.IndexOf(group.FirstOrDefault(item => item.Id == desired.Id));

            if (currentIndex < 0)
            {
                group.Insert(targetIndex, desired);
                continue;
            }

            if (currentIndex != targetIndex)
                group.Move(currentIndex, targetIndex);

            if (!ReferenceEquals(group[targetIndex], desired))
                group[targetIndex] = desired;
        }

        while (group.Count > desiredContacts.Count)
            group.RemoveAt(group.Count - 1);
    }

    private static bool RequiresReplacement(
        AccountContactViewModel current,
        AccountContactViewModel updated)
    {
        var currentContact = current.SourceContact;
        var updatedContact = updated.SourceContact;

        return current.DisplayFormat != updated.DisplayFormat ||
               current.SortOrder != updated.SortOrder ||
               current.IsSourceLabelVisible != updated.IsSourceLabelVisible ||
               !string.Equals(current.AccountLabel, updated.AccountLabel, StringComparison.Ordinal) ||
               !string.Equals(current.AccountLabelColorHex, updated.AccountLabelColorHex, StringComparison.Ordinal) ||
               currentContact.ModifiedAtUtc != updatedContact.ModifiedAtUtc ||
               currentContact.IsFavorite != updatedContact.IsFavorite ||
               currentContact.ContactPictureFileId != updatedContact.ContactPictureFileId ||
               currentContact.PendingMutation != updatedContact.PendingMutation ||
               !current.Categories.Select(GetCategorySignature).SequenceEqual(updated.Categories.Select(GetCategorySignature)) ||
               !string.Equals(currentContact.RemoteVersion, updatedContact.RemoteVersion, StringComparison.Ordinal);
    }

    private static string GetCategorySignature(MailCategory category)
        => $"{category.Id:N}|{category.Name}|{category.BackgroundColorHex}|{category.TextColorHex}";

    private async void DebounceReconcile()
    {
        var source = new CancellationTokenSource();
        // Read before the exchange: another thread can replace and dispose this source at once.
        var cancellationToken = source.Token;
        var previous = Interlocked.Exchange(ref _reloadDebounceCancellationTokenSource, source);
        previous?.Cancel();
        previous?.Dispose();

        try
        {
            await Task.Delay(400, cancellationToken).ConfigureAwait(false);
            if (_isPageActive)
                await ReconcileContactsAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void CancelPendingReload()
    {
        var pendingReload = Interlocked.Exchange(ref _reloadDebounceCancellationTokenSource, null);
        pendingReload?.Cancel();
        pendingReload?.Dispose();
    }

}
