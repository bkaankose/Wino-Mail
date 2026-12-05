#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.SharedMailboxes;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The shared mailboxes of one account. Adding asks the server first, so it takes a moment and can fail; removing
/// only forgets the mailbox on this device.
/// </summary>
public partial class SharedMailboxesPageViewModel : CoreBaseViewModel
{
    private readonly ISharedMailboxService _sharedMailboxService;
    private readonly IAccountService _accountService;
    private readonly IMailDialogService _dialogService;
    private readonly IMailProviderRegistry _providers;
    private readonly IWinoLogger _logger;

    private CancellationTokenSource? _addCancellation;

    public SharedMailboxesPageViewModel(IMessenger messenger,
                                        ISharedMailboxService sharedMailboxService,
                                        IAccountService accountService,
                                        IMailDialogService dialogService,
                                        IMailProviderRegistry providers,
                                        IWinoLogger logger) : base(messenger)
    {
        _sharedMailboxService = sharedMailboxService;
        _accountService = accountService;
        _dialogService = dialogService;
        _providers = providers;
        _logger = logger;
    }

    /// <summary>Raised after an add or a remove finished, so the view can put focus back on the address field.</summary>
    public event EventHandler? AddressFocusRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSupported))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial MailAccount? Account { get; set; }

    public ObservableCollection<SharedMailboxItem> Mailboxes { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string Address { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormEnabled))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    public partial bool IsAdding { get; set; }

    /// <summary>Set only around the first load, so a reload after a change never blanks the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAddError))]
    public partial string AddError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyStateVisible))]
    [NotifyPropertyChangedFor(nameof(HasMailboxes))]
    public partial int MailboxCount { get; set; }

    public bool IsSupported => Account != null && _providers.GetTraits(Account).SupportsSharedMailboxes;

    public bool IsFormEnabled => !IsAdding;

    public bool HasAddError => !string.IsNullOrEmpty(AddError);

    public bool HasMailboxes => MailboxCount > 0;

    public bool IsEmptyStateVisible => !IsLoading && MailboxCount == 0;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        try
        {
            if (parameters is Guid accountId)
                Account = await _accountService.GetAccountAsync(accountId);

            if (Account == null) return;

            IsLoading = Mailboxes.Count == 0;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(SharedMailboxesPageViewModel));
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        _addCancellation?.Cancel();
        base.OnNavigatedFrom(mode, parameters);
    }

    private async Task LoadAsync()
    {
        if (Account is not { } account) return;

        var mailboxes = await _sharedMailboxService.GetSharedMailboxesAsync(account.Id);

        await ExecuteUIThread(() =>
        {
            Mailboxes.Clear();

            foreach (var mailbox in mailboxes.OrderBy(mailbox => mailbox.DisplayName ?? mailbox.Address, StringComparer.CurrentCultureIgnoreCase))
                Mailboxes.Add(new SharedMailboxItem(mailbox));

            MailboxCount = Mailboxes.Count;
        });
    }

    private bool CanAdd() => Account != null && !IsAdding && !string.IsNullOrWhiteSpace(Address);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        if (Account is not { } account) return;

        AddError = string.Empty;
        IsAdding = true;

        _addCancellation?.Cancel();
        _addCancellation = new CancellationTokenSource();
        var cancellationToken = _addCancellation.Token;

        try
        {
            var result = await _sharedMailboxService.AddSharedMailboxAsync(account.Id, Address.Trim(), DisplayName.Trim(), cancellationToken);

            if (cancellationToken.IsCancellationRequested) return;

            if (result.Status == SharedMailboxAddStatus.Added)
            {
                var name = result.Mailbox?.DisplayName ?? result.Mailbox?.Address ?? Address.Trim();

                Address = string.Empty;
                DisplayName = string.Empty;

                _dialogService.InfoBarMessage(Translator.SharedMailboxes_AddedTitle,
                                              string.Format(Translator.SharedMailboxes_AddedMessage, name),
                                              InfoBarMessageType.Success);

                await LoadAsync();
            }
            else
            {
                AddError = GetAddErrorText(result.Status);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(AddAsync));
            AddError = Translator.SharedMailbox_AddError_Failed;
        }
        finally
        {
            IsAdding = false;
        }

        if (!cancellationToken.IsCancellationRequested)
            AddressFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool CanChangeMailbox(SharedMailboxItem? item) => item != null && !IsAdding;

    [RelayCommand(CanExecute = nameof(CanChangeMailbox))]
    private async Task RemoveAsync(SharedMailboxItem? item)
    {
        if (item == null) return;

        var isConfirmed = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.SharedMailboxes_RemoveConfirmMessage, item.DisplayName),
            Translator.SharedMailboxes_RemoveConfirmTitle,
            Translator.Buttons_Remove);

        if (!isConfirmed) return;

        try
        {
            await _sharedMailboxService.RemoveSharedMailboxAsync(item.Mailbox.Id);

            _dialogService.InfoBarMessage(Translator.SharedMailboxes_Title,
                                          string.Format(Translator.SharedMailboxes_RemovedMessage, item.DisplayName),
                                          InfoBarMessageType.Information);
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(RemoveAsync));
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }

        await LoadAsync();
        AddressFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanChangeMailbox))]
    private async Task RenameAsync(SharedMailboxItem? item)
    {
        if (item == null) return;

        var newName = await _dialogService.ShowTextInputDialogAsync(item.DisplayName,
                                                                    Translator.SharedMailboxes_RenameTitle,
                                                                    Translator.SharedMailboxes_RenameDescription,
                                                                    Translator.Buttons_Save);

        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName.Trim(), item.DisplayName, StringComparison.Ordinal)) return;

        try
        {
            await _sharedMailboxService.RenameSharedMailboxAsync(item.Mailbox.Id, newName.Trim());
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(RenameAsync));
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }

        await LoadAsync();
    }

    private static string GetAddErrorText(SharedMailboxAddStatus status) => status switch
    {
        SharedMailboxAddStatus.InvalidAddress => Translator.SharedMailbox_AddError_InvalidAddress,
        SharedMailboxAddStatus.OwnAddress => Translator.SharedMailbox_AddError_OwnAddress,
        SharedMailboxAddStatus.AlreadyAdded => Translator.SharedMailbox_AddError_AlreadyAdded,
        SharedMailboxAddStatus.NoAccess => Translator.SharedMailbox_AddError_NoAccess,
        SharedMailboxAddStatus.NotSupported => Translator.SharedMailbox_AddError_NotSupported,
        _ => Translator.SharedMailbox_AddError_Failed
    };
}
