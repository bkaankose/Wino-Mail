using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>Settings › Virtual folders: every virtual folder in the one order the Mail pane shows them in.</summary>
public partial class VirtualFoldersPageViewModel : MailBaseViewModel, IRecipient<VirtualFoldersChanged>
{
    private readonly IVirtualFolderService _virtualFolderService;
    private readonly IAccountService _accountService;
    private readonly IMailDialogService _dialogService;
    private int _ownOrderWrites;

    public VirtualFoldersPageViewModel(IMessenger messenger,
                                       IVirtualFolderService virtualFolderService,
                                       IAccountService accountService,
                                       IMailDialogService dialogService) : base(messenger)
    {
        _virtualFolderService = virtualFolderService;
        _accountService = accountService;
        _dialogService = dialogService;
    }

    public ObservableCollection<VirtualFolderListItemViewModel> Folders { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        await LoadAsync();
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
        // The page already shows the order it stores; reloading would take keyboard focus off the moved row.
        if (_ownOrderWrites > 0)
            return;

        await LoadAsync();
    }

    public async Task LoadAsync()
    {
        try
        {
            var definitions = await _virtualFolderService.GetAllAsync().ConfigureAwait(false);
            var accountNames = await GetAccountNamesAsync(_accountService).ConfigureAwait(false);
            var items = definitions.Select(definition => CreateItem(definition, accountNames)).ToList();

            await ExecuteUIThread(() =>
            {
                Folders.Clear();

                foreach (var item in items)
                    Folders.Add(item);

                RefreshMoveStates();
                IsEmpty = Folders.Count == 0;
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not load the virtual folders.");
        }
    }

    internal static async Task<Dictionary<Guid, string>> GetAccountNamesAsync(IAccountService accountService)
        => (await accountService.GetAccountsAsync().ConfigureAwait(false))
            .ToDictionary(account => account.Id, account => account.Name ?? account.Address ?? string.Empty);

    internal static List<string> GetChosenAccountNames(VirtualFolderDefinition definition, IReadOnlyDictionary<Guid, string> accountNames)
        => definition.Sources
            .Where(source => source.FolderId == null)
            .Select(source => accountNames.GetValueOrDefault(source.AccountId))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();

    internal static VirtualFolderListItemViewModel CreateItem(VirtualFolderDefinition definition, IReadOnlyDictionary<Guid, string> accountNames)
        => new(definition, VirtualFolderConditions.GetRowSummary(definition, GetChosenAccountNames(definition, accountNames)));

    private void RefreshMoveStates()
    {
        for (var i = 0; i < Folders.Count; i++)
        {
            Folders[i].CanMoveUp = i > 0;
            Folders[i].CanMoveDown = i < Folders.Count - 1;
        }
    }

    public void Create()
        => Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.VirtualFolderEditor_NewTitle,
            WinoPage.VirtualFolderEditorPage,
            new VirtualFolderEditorNavigationParameter(null, null)));

    public void Edit(VirtualFolderListItemViewModel item)
    {
        if (item == null)
            return;

        Messenger.Send(new BreadcrumbNavigationRequested(
            item.Name,
            WinoPage.VirtualFolderEditorPage,
            new VirtualFolderEditorNavigationParameter(item.Id, null)));
    }

    public async Task MoveAsync(VirtualFolderListItemViewModel item, int offset)
    {
        var index = Folders.IndexOf(item);
        var target = index + offset;

        if (index < 0 || target < 0 || target >= Folders.Count)
            return;

        Folders.Move(index, target);
        await PersistOrderAsync();
    }

    /// <summary>Stores the order of <see cref="Folders"/> after a drag or a move button.</summary>
    public async Task PersistOrderAsync()
    {
        RefreshMoveStates();
        _ownOrderWrites++;

        try
        {
            await _virtualFolderService.UpdateOrderAsync(Folders.Select(item => item.Id).ToList());
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not store the order of the virtual folders.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            _ownOrderWrites--;
        }
    }

    public async Task DeleteAsync(VirtualFolderListItemViewModel item)
    {
        if (item == null)
            return;

        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.VirtualFolders_DeleteMessage, item.Name),
            Translator.VirtualFolders_DeleteTitle,
            Translator.Buttons_Delete);

        if (!confirmed)
            return;

        try
        {
            await _virtualFolderService.DeleteAsync(item.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not delete virtual folder {VirtualFolderId}.", item.Id);
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }
}
