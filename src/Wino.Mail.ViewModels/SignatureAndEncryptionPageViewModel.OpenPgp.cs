#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.ViewModels.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class SignatureAndEncryptionPageViewModel
{
    private readonly IOpenPgpService _openPgp;
    private readonly IAccountService _accountService;
    private Dictionary<string, string> _senderNames = new(StringComparer.OrdinalIgnoreCase);
    private string[] _addressesWithoutKey = [];

    public SecurityItemGroupViewModel OwnKeys { get; }

    public SecurityItemGroupViewModel PublicKeys { get; }

    /// <summary>True while one of the user's addresses has no key of its own.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateOpenPgpKeyCommand))]
    public partial bool CanCreateOpenPgpKey { get; set; }

    private async Task LoadOpenPgpKeysAsync()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var account in await _accountService.GetAccountsAsync())
        {
            foreach (var alias in await _accountService.GetAccountAliasesAsync(account.Id))
            {
                if (!string.IsNullOrWhiteSpace(alias.AliasAddress))
                    names[alias.AliasAddress.Trim()] = string.IsNullOrWhiteSpace(alias.AliasSenderName) ? account.SenderName : alias.AliasSenderName;
            }
        }

        var (keys, addresses) = await Task.Run(() => (_openPgp.GetKeys(), names.Keys.Where(address => _openPgp.FindOwnKey(address) == null).Order().ToArray()));

        await ExecuteUIThread(() =>
        {
            _senderNames = names;
            _addressesWithoutKey = addresses;
            OwnKeys.SetItems(keys.Where(static key => key.HasPrivateKey).Select(key => SecurityItemViewModel.FromKey(OwnKeys, key, DateTime.Now)));
            PublicKeys.SetItems(keys.Where(static key => !key.HasPrivateKey).Select(key => SecurityItemViewModel.FromKey(PublicKeys, key, DateTime.Now)));
            CanCreateOpenPgpKey = addresses.Length > 0;
        });
    }

    [RelayCommand(CanExecute = nameof(CanCreateOpenPgpKey))]
    private Task CreateOpenPgpKeyAsync() => RunAsync(async () =>
    {
        if (await _dialogService.ShowCreateOpenPgpKeyDialogAsync(_addressesWithoutKey) is not { Length: > 0 } address) return;

        var key = await Task.Run(() => _openPgp.CreateKey(_senderNames.GetValueOrDefault(address), address));
        await LoadOpenPgpKeysAsync();

        _dialogService.InfoBarMessage(Translator.OpenPgp_KeyCreated_Title, string.Format(Translator.OpenPgp_KeyCreated_Message, address),
            InfoBarMessageType.Success, Translator.SecurityItems_BackUpPrivateKey,
            () => _ = BackUpPrivateKeyAsync(SecurityItemViewModel.FromKey(OwnKeys, key, DateTime.Now)));
    });

    private Task ImportOpenPgpKeysAsync() => RunAsync(async () =>
    {
        var imported = 0;

        foreach (var file in await _dialogService.PickFilesAsync(".asc", ".gpg", ".pgp", ".key") ?? [])
        {
            var result = await Task.Run(() => _openPgp.Import(file.Data));
            var wasRejected = false;

            while (result.Status == OpenPgpImportStatus.PassphraseRequired)
            {
                var passphrase = await _dialogService.ShowWinoAccountSyncSecretDialogAsync(new SyncSnapshotSecretRequest(
                    IsPassphrase: true,
                    WasRejected: wasRejected,
                    Title: Translator.OpenPgp_Passphrase_Title,
                    Description: string.Format(Translator.OpenPgp_Passphrase_Import, file.FileName),
                    FieldLabel: Translator.SecurityItems_Passphrase));

                if (string.IsNullOrEmpty(passphrase)) break;

                result = await Task.Run(() => _openPgp.Import(file.Data, passphrase));
                wasRejected = true;
            }

            imported += result.Keys.Count;

            if (result.Status == OpenPgpImportStatus.NoUsableKey)
                await _dialogService.ShowMessageAsync(string.Format(Translator.OpenPgp_NoUsableKey, file.FileName), Translator.GeneralTitle_Warning, WinoCustomMessageDialogIcon.Warning);
        }

        if (imported == 0) return;

        await LoadOpenPgpKeysAsync();
        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, string.Format(Translator.OpenPgp_KeysImported, imported), InfoBarMessageType.Success);
    });

    private Task BackUpPrivateKeyAsync(SecurityItemViewModel item) => RunAsync(async () =>
    {
        var passphrase = await _dialogService.ShowWinoAccountSyncSecretDialogAsync(new SyncSnapshotSecretRequest(
            IsPassphrase: true,
            WasRejected: false,
            IsNewBackup: true,
            Title: Translator.SecurityItems_BackUpPrivateKey,
            Description: Translator.SecurityItems_BackUp_Message,
            FieldLabel: Translator.SecurityItems_Passphrase,
            ConfirmLabel: Translator.SecurityItems_PassphraseAgain));

        if (string.IsNullOrEmpty(passphrase)) return;

        if (await SaveFileAsync($"{GetFileName(item)}-private.asc", () => _openPgp.ExportPrivateKey(item.Identifier, passphrase), isPrivate: true))
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SecurityItems_Saved, InfoBarMessageType.Success);
    });
}
