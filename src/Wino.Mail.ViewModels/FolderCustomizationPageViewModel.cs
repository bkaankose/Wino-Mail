using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Requests;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Presentation;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Backs the per-account Folder Customization page — lets the user reorder,
/// pin/unpin, and hide folders for a single real (non-merged) account, and place virtual folders in its list.
/// </summary>
public partial class FolderCustomizationPageViewModel : MailBaseViewModel, IRecipient<VirtualFoldersChanged>
{
    private readonly IMailDialogService _dialogService;
    private readonly IFolderService _folderService;
    private readonly IAccountService _accountService;
    private readonly WinoRequestCoordinator _requestCoordinator;
    private readonly IMailProviderRegistry _providers;
    private readonly IVirtualFolderService _virtualFolderService;
    private bool _canChangeFolderColors;
    private int _ownVirtualFolderWrites;
    private List<Guid> _storedVirtualFolderOrder = [];

    private static readonly SpecialFolderType[] GmailCategorySubTypes =
    [
        SpecialFolderType.Promotions,
        SpecialFolderType.Social,
        SpecialFolderType.Updates,
        SpecialFolderType.Forums,
        SpecialFolderType.Personal
    ];

    private Guid _accountId;
    private bool _isLoaded;
    public bool HasLoadedAccount => _isLoaded;

    [ObservableProperty]
    public partial string AccountName { get; set; }

    [ObservableProperty]
    public partial bool IsGmailAccount { get; set; }

    public ObservableCollection<FolderCustomizationItemViewModel> PinnedFolders { get; } = [];
    public ObservableCollection<FolderCustomizationItemViewModel> CategoryFolders { get; } = [];
    public ObservableCollection<FolderCustomizationItemViewModel> MoreFolders { get; } = [];
    public ObservableCollection<FolderCustomizationItemViewModel> VirtualFolders { get; } = [];

    public FolderCustomizationPageViewModel(IMessenger messenger, IMailDialogService dialogService,
                                            IFolderService folderService,
                                            IAccountService accountService,
                                            WinoRequestCoordinator requestCoordinator,
                                            IMailProviderRegistry providers,
                                            IVirtualFolderService virtualFolderService) : base(messenger)
    {
        _providers = providers;
        _virtualFolderService = virtualFolderService;
        _dialogService = dialogService;
        _folderService = folderService;
        _accountService = accountService;
        _requestCoordinator = requestCoordinator;
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeAsync(mode, parameters);

    public async Task InitializeAsync(NavigationMode mode, object? parameters)
    {
        _isLoaded = false;
        base.OnNavigatedTo(mode, parameters);

        if (parameters is not Guid accountId)
            return;

        _accountId = accountId;

        var account = await _accountService.GetAccountAsync(accountId);
        if (account == null) return;

        AccountName = account.Name;
        IsGmailAccount = account.ProviderType == MailProviderType.Gmail;

        // Folders that are labels (one message in several folders) take their colors from the server.
        _canChangeFolderColors = !_providers.GetTraits(account).StoresMessageInSeveralFolders;

        await LoadFoldersAsync();
        _isLoaded = true;
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<VirtualFoldersChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<VirtualFoldersChanged>(this);
    }

    public async void Receive(VirtualFoldersChanged message)
    {
        if (!_isLoaded || _ownVirtualFolderWrites > 0)
            return;

        await ExecuteUIThreadAsync(LoadFoldersAsync);
    }

    private async Task LoadFoldersAsync()
    {
        var allFolders = await _folderService.GetFoldersAsync(_accountId);
        var virtualFolders = await _virtualFolderService.GetAllAsync();
        var accountNames = await VirtualFoldersPageViewModel.GetAccountNamesAsync(_accountService);

        PinnedFolders.Clear();
        CategoryFolders.Clear();
        MoreFolders.Clear();
        VirtualFolders.Clear();

        // Skip the Gmail "Categories" virtual bucket entity — Categories are rendered
        // as an inline section, not as a regular folder row.
        // A namespace level the folder list skips (one shared mailbox below it) is not listed here either.
        foreach (var folder in allFolders.Where(f => f.SpecialFolderType != SpecialFolderType.Category && !(f.IsSkippedSharedLevel && !f.IsHidden)))
        {
            var item = new FolderCustomizationItemViewModel(folder, _canChangeFolderColors);

            if (IsGmailAccount && GmailCategorySubTypes.Contains(folder.SpecialFolderType))
            {
                CategoryFolders.Add(item);
            }
            else if (folder.IsSticky)
            {
                PinnedFolders.Add(item);
            }
            else
            {
                MoreFolders.Add(item);
            }
        }

        foreach (var definition in virtualFolders)
        {
            VirtualFolders.Add(new FolderCustomizationItemViewModel(definition, GetSummary(definition, accountNames), _accountId, isPlacedRow: false));
        }

        var placedFolders = virtualFolders
            .Where(definition => definition.GetAccountState(_accountId) is { IsInFolderList: true } && definition.DrawsFrom(_accountId))
            .OrderBy(definition => definition.GetAccountState(_accountId)?.PinnedIndex ?? 0)
            .ToList();

        foreach (var definition in placedFolders)
        {
            var item = new FolderCustomizationItemViewModel(definition, GetSummary(definition, accountNames), _accountId, isPlacedRow: true);
            PinnedFolders.Insert(GetPinnedListIndex(definition.GetAccountState(_accountId)?.PinnedIndex ?? 0), item);
        }

        _storedVirtualFolderOrder = VirtualFolders.Select(item => item.VirtualFolderId).ToList();
        RefreshAllMoveStates();
    }

    private static string GetSummary(VirtualFolderDefinition definition, IReadOnlyDictionary<Guid, string> accountNames)
        => VirtualFolderConditions.GetRowSummary(definition, VirtualFoldersPageViewModel.GetChosenAccountNames(definition, accountNames));

    /// <summary>
    /// A placed virtual folder stores its index among the rows the folder list shows. Hidden rows are listed here but not in
    /// the folder list, so they are skipped when the index is turned into a row of this page and back.
    /// </summary>
    private int GetPinnedListIndex(int visibleIndex)
    {
        var visibleCount = 0;

        for (var i = 0; i < PinnedFolders.Count; i++)
        {
            if (visibleCount == visibleIndex)
                return i;

            if (!PinnedFolders[i].IsHidden)
                visibleCount++;
        }

        return PinnedFolders.Count;
    }

    private int GetVisibleIndex(FolderCustomizationItemViewModel item)
        => PinnedFolders.TakeWhile(row => !ReferenceEquals(row, item)).Count(row => !row.IsHidden);

    private void RefreshAllMoveStates()
    {
        RefreshMoveStates(PinnedFolders);
        RefreshMoveStates(CategoryFolders);
        RefreshMoveStates(MoreFolders);
        RefreshMoveStates(VirtualFolders);
    }

    private static void RefreshMoveStates(ObservableCollection<FolderCustomizationItemViewModel> list)
    {
        for (var i = 0; i < list.Count; i++)
        {
            list[i].CanMoveUp = i > 0;
            list[i].CanMoveDown = i < list.Count - 1;
        }
    }

    private ObservableCollection<FolderCustomizationItemViewModel>? FindList(FolderCustomizationItemViewModel item)
    {
        if (PinnedFolders.Contains(item)) return PinnedFolders;
        if (CategoryFolders.Contains(item)) return CategoryFolders;
        if (MoreFolders.Contains(item)) return MoreFolders;
        if (VirtualFolders.Contains(item)) return VirtualFolders;

        return null;
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            Translator.FolderCustomization_ResetConfirmMessage,
            Translator.FolderCustomization_ResetConfirmTitle,
            Translator.FolderCustomization_Reset);

        if (!confirmed) return;

        await _folderService.ResetFolderCustomizationAsync(_accountId);

        _ownVirtualFolderWrites++;

        try
        {
            await _virtualFolderService.ResetAccountStatesAsync(_accountId);
        }
        finally
        {
            _ownVirtualFolderWrites--;
        }

        await LoadFoldersAsync();
    }

    /// <summary>
    /// Called by the view after a drag-reorder or pin/unpin change. Persists the
    /// complete new layout and hidden state for this account.
    /// </summary>
    public async Task PersistLayoutAsync()
    {
        if (!_isLoaded) return;

        // Reconcile IsSticky: Pinned rows become sticky, everything in More loses sticky.
        // Categories (Gmail virtual group children) keep their own rules.
        var touchedFolders = new List<MailItemFolder>();

        foreach (var item in PinnedFolders)
        {
            if (item.Folder is { IsSticky: false } folder && item.CanPin)
            {
                folder.IsSticky = true;
                touchedFolders.Add(folder);
            }
        }

        foreach (var item in MoreFolders)
        {
            if (item.Folder is { IsSticky: true } folder)
            {
                folder.IsSticky = false;
                touchedFolders.Add(folder);
            }
        }

        foreach (var folder in touchedFolders)
        {
            await _folderService.ChangeStickyStatusAsync(folder.Id, folder.IsSticky);
        }

        // Persist the new order: Pinned first, then Categories, then More. The
        // concrete number assigned is only meaningful relative to others in the
        // same account; we still number them globally for simplicity.
        var orderedIds = new List<Guid>();
        orderedIds.AddRange(GetRealFolderIds(PinnedFolders));
        orderedIds.AddRange(GetRealFolderIds(CategoryFolders));
        orderedIds.AddRange(GetRealFolderIds(MoreFolders));

        await _folderService.UpdateFolderOrdersAsync(_accountId, orderedIds);

        RefreshAllMoveStates();
        await PersistVirtualFolderLayoutAsync();
    }

    private static IEnumerable<Guid> GetRealFolderIds(IEnumerable<FolderCustomizationItemViewModel> items)
        => items.Select(item => item.Folder).OfType<MailItemFolder>().Select(folder => folder.Id);

    /// <summary>
    /// Stores the positions of the virtual folders placed in this account's list and the shared order, writing only what changed.
    /// The page keeps its rows instead of reloading on its own writes, so keyboard focus stays on the moved row.
    /// </summary>
    private async Task PersistVirtualFolderLayoutAsync()
    {
        _ownVirtualFolderWrites++;

        try
        {
            foreach (var item in PinnedFolders.Where(row => row.IsPlacedRow).ToList())
            {
                if (item.VirtualFolder == null)
                    continue;

                var visibleIndex = GetVisibleIndex(item);
                var state = item.VirtualFolder.GetAccountState(_accountId);

                if (state is { IsInFolderList: true } && state.PinnedIndex == visibleIndex)
                    continue;

                await _virtualFolderService.SetAccountStateAsync(item.VirtualFolderId, _accountId, item.IsHidden, isInFolderList: true, visibleIndex);

                if (state != null)
                    state.PinnedIndex = visibleIndex;
            }

            var order = VirtualFolders.Select(item => item.VirtualFolderId).ToList();

            if (!order.SequenceEqual(_storedVirtualFolderOrder))
            {
                await _virtualFolderService.UpdateOrderAsync(order);
                _storedVirtualFolderOrder = order;
            }
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            _ownVirtualFolderWrites--;
        }
    }

    /// <summary>Moves a row within its section and returns what a screen reader announces, or null when nothing moved.</summary>
    public async Task<string?> MoveItemAsync(FolderCustomizationItemViewModel item, int offset)
    {
        if (item == null || !_isLoaded)
            return null;

        var list = FindList(item);

        if (list == null)
            return null;

        var index = list.IndexOf(item);
        var target = index + offset;

        if (target < 0 || target >= list.Count)
            return null;

        list.Move(index, target);
        await PersistLayoutAsync();

        return string.Format(Translator.FolderCustomization_MovedAnnouncement, item.FolderName, target + 1, list.Count);
    }

    public async Task ShowInAccountListAsync(FolderCustomizationItemViewModel item)
    {
        if (item?.VirtualFolder == null || !item.HasVirtualBlockActions)
            return;

        var visibleIndex = PinnedFolders.Count(row => !row.IsHidden);
        await SetVirtualFolderStateAsync(item, isHidden: false, isInFolderList: true, visibleIndex);
    }

    public async Task MoveBackAsync(FolderCustomizationItemViewModel item)
    {
        if (item?.VirtualFolder == null || !item.IsPlacedRow)
            return;

        await SetVirtualFolderStateAsync(item, item.IsHidden, isInFolderList: false, 0);
    }

    private async Task ToggleHiddenInAccountAsync(FolderCustomizationItemViewModel item)
    {
        if (item.VirtualFolder == null)
            return;

        var state = item.VirtualFolder.GetAccountState(_accountId);
        await SetVirtualFolderStateAsync(item, !item.IsHidden, state?.IsInFolderList ?? false, state?.PinnedIndex ?? 0);
    }

    private async Task SetVirtualFolderStateAsync(FolderCustomizationItemViewModel item, bool isHidden, bool isInFolderList, int pinnedIndex)
    {
        try
        {
            await _virtualFolderService.SetAccountStateAsync(item.VirtualFolderId, _accountId, isHidden, isInFolderList, pinnedIndex);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

    public void EditVirtualFolder(FolderCustomizationItemViewModel item)
    {
        if (item?.VirtualFolder == null)
            return;

        Messenger.Send(new BreadcrumbNavigationRequested(
            item.FolderName,
            WinoPage.VirtualFolderEditorPage,
            new VirtualFolderEditorNavigationParameter(item.VirtualFolderId, null)));
    }

    public void NewVirtualFolder()
        => Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.VirtualFolderEditor_NewTitle,
            WinoPage.VirtualFolderEditorPage,
            new VirtualFolderEditorNavigationParameter(null, _accountId)));

    /// <summary>
    /// Asks for a folder color. The swatches show the stronger shade of each pair; the pair itself (a pastel
    /// background and its text color) is what the folder list draws.
    /// </summary>
    public async Task ChooseFolderColorAsync(FolderCustomizationItemViewModel item)
    {
        if (item == null || !item.CanChangeColor) return;

        var options = FolderColorOption.CreateAll();
        var current = options.FirstOrDefault(option => string.Equals(option.BackgroundColorHex, item.BackgroundColorHex, StringComparison.OrdinalIgnoreCase));
        var swatches = options.Select(option => new ColorPickerOption(option.TextColorHex, option.DisplayName)).ToList();

        var result = await _dialogService.ShowColorPickerDialogAsync(Translator.FolderCustomization_Color, swatches, current?.TextColorHex);

        switch (result.Outcome)
        {
            case ColorPickerOutcome.Picked:
                if (options.FirstOrDefault(option => string.Equals(option.TextColorHex, result.ColorHex, StringComparison.OrdinalIgnoreCase)) is { } picked)
                    await SetFolderColorAsync(item, picked);
                break;
            case ColorPickerOutcome.Reset:
                await SetFolderColorAsync(item, null);
                break;
        }
    }

    private async Task SetFolderColorAsync(FolderCustomizationItemViewModel item, FolderColorOption? option)
    {
        if (item.Folder is not { } folder)
            return;

        if (string.Equals(folder.BackgroundColorHex ?? string.Empty, option?.BackgroundColorHex ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(folder.TextColorHex ?? string.Empty, option?.TextColorHex ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            await _folderService.UpdateFolderColorAsync(folder.Id, option?.BackgroundColorHex, option?.TextColorHex);

            folder.BackgroundColorHex = option?.BackgroundColorHex;
            folder.TextColorHex = option?.TextColorHex;
            item.NotifyColorChanged();
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

    public async Task ToggleHiddenAsync(FolderCustomizationItemViewModel item)
    {
        if (item == null) return;

        if (item.IsVirtual)
        {
            await ToggleHiddenInAccountAsync(item);
            return;
        }

        if (item.Folder is not { } folder) return;

        item.IsHidden = !item.IsHidden;
        folder.IsHidden = item.IsHidden;

        await _folderService.ChangeFolderHiddenStatusAsync(folder.Id, item.IsHidden);
    }

    public async Task RenameFolderAsync(FolderCustomizationItemViewModel item)
    {
        if (item?.Folder is not { } folder || !item.CanPinAndRename) return;

        var canRenameOnServer = !folder.IsSystemFolder && (folder.Scope == MailFolderScope.Personal || folder.HasKnownRight('x'));

        var result = await _dialogService.ShowRenameFolderDialogAsync(folder.FolderName, folder.DisplayName, canRenameOnServer);
        if (result == null) return;

        var newFolderName = result.FolderName.Trim();
        string? newDisplayName = result.DisplayName.Trim();

        // A display name that repeats the folder name is not an override.
        if (newDisplayName.Length == 0 || string.Equals(newDisplayName, newFolderName, StringComparison.Ordinal))
            newDisplayName = null;

        var currentDisplayName = string.IsNullOrWhiteSpace(folder.DisplayName) ? null : folder.DisplayName;

        if (!string.Equals(newDisplayName, currentDisplayName, StringComparison.Ordinal))
        {
            await _folderService.ChangeFolderDisplayNameAsync(folder.Id, newDisplayName);

            folder.DisplayName = newDisplayName;
            Messenger.Send(new FolderRenamed(folder));
        }

        if (canRenameOnServer && newFolderName.Length > 0 && !string.Equals(newFolderName, folder.FolderName, StringComparison.Ordinal))
        {
            await _requestCoordinator.ExecuteFolderOperationAsync(new FolderOperationPreperationRequest(FolderOperation.Rename, folder, newFolderName));
        }
    }

    protected override void OnFolderRenamed(IMailItemFolder mailItemFolder)
    {
        base.OnFolderRenamed(mailItemFolder);

        if (mailItemFolder == null) return;

        _ = ExecuteUIThread(() =>
        {
            foreach (var item in PinnedFolders.Concat(CategoryFolders).Concat(MoreFolders).Where(a => a.Folder?.Id == mailItemFolder.Id))
            {
                if (item.Folder is { } folder && !ReferenceEquals(folder, mailItemFolder))
                {
                    folder.FolderName = mailItemFolder.FolderName;
                    folder.DisplayName = mailItemFolder.DisplayName;
                }

                item.NotifyFolderNameChanged();
            }
        });
    }

    public async Task TogglePinAsync(FolderCustomizationItemViewModel item)
    {
        if (item == null || !item.CanPin) return;

        // Categories sub-items cannot be pinned individually; they always travel
        // with the virtual Categories group.
        if (CategoryFolders.Contains(item)) return;

        if (PinnedFolders.Contains(item))
        {
            PinnedFolders.Remove(item);
            MoreFolders.Insert(0, item);
        }
        else if (MoreFolders.Contains(item))
        {
            MoreFolders.Remove(item);
            PinnedFolders.Add(item);
        }

        await PersistLayoutAsync();
    }
}
