#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Security;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class SignatureAndEncryptionPageViewModel
{
    private readonly IOpenPgpService? _openPgp;
    private readonly IAccountService? _accountService;
    private Dictionary<string, string> _senderNames = new(StringComparer.OrdinalIgnoreCase);

    public bool IsOpenPgpAvailable => _openPgp != null;

    public ObservableCollection<OpenPgpKeyInfo> OpenPgpKeys { get; } = [];

    /// <summary>The sending addresses that have no OpenPGP key of their own yet.</summary>
    public ObservableCollection<string> AddressesWithoutOpenPgpKey { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateOpenPgpKeyCommand))]
    public partial string? SelectedOpenPgpAddress { get; set; }

    [ObservableProperty]
    public partial bool HasOpenPgpKeys { get; set; }

    [ObservableProperty]
    public partial bool CanCreateOpenPgpKey { get; set; }

    private bool HasSelectedOpenPgpAddress => !string.IsNullOrEmpty(SelectedOpenPgpAddress);

    private async Task LoadOpenPgpKeysAsync()
    {
        if (_openPgp == null || _accountService == null) return;

        try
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
                OpenPgpKeys.Clear();
                foreach (var key in keys.OrderByDescending(static key => key.HasPrivateKey))
                    OpenPgpKeys.Add(key);

                AddressesWithoutOpenPgpKey.Clear();
                foreach (var address in addresses)
                    AddressesWithoutOpenPgpKey.Add(address);

                SelectedOpenPgpAddress = AddressesWithoutOpenPgpKey.FirstOrDefault();
                HasOpenPgpKeys = OpenPgpKeys.Count > 0;
                CanCreateOpenPgpKey = AddressesWithoutOpenPgpKey.Count > 0;
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not list the OpenPGP keys.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedOpenPgpAddress))]
    private Task CreateOpenPgpKeyAsync() => RunOpenPgpAsync(async openPgp =>
    {
        if (SelectedOpenPgpAddress is not { Length: > 0 } address) return;

        await Task.Run(() => openPgp.CreateKey(_senderNames.GetValueOrDefault(address), address));
        await LoadOpenPgpKeysAsync();
        _dialogService.InfoBarMessage(Translator.OpenPgp_KeyCreated_Title, string.Format(Translator.OpenPgp_KeyCreated_Message, address), InfoBarMessageType.Success);
    });

    [RelayCommand]
    private Task ImportOpenPgpKeysAsync() => RunOpenPgpAsync(async openPgp =>
    {
        var imported = 0;

        foreach (var file in await _dialogService.PickFilesAsync(".asc", ".gpg", ".pgp", ".key") ?? [])
        {
            var result = await Task.Run(() => openPgp.Import(file.Data));

            while (result.Status == OpenPgpImportStatus.PassphraseRequired)
            {
                var passphrase = await _dialogService.ShowTextInputDialogAsync(string.Empty, Translator.OpenPgp_Passphrase_Title,
                    string.Format(Translator.OpenPgp_Passphrase_Import, file.FileName), Translator.Buttons_OK);

                if (string.IsNullOrEmpty(passphrase)) break;

                result = await Task.Run(() => openPgp.Import(file.Data, passphrase));
            }

            imported += result.Keys.Count;

            if (result.Status == OpenPgpImportStatus.NoUsableKey)
                await _dialogService.ShowMessageAsync(string.Format(Translator.OpenPgp_NoUsableKey, file.FileName), Translator.GeneralTitle_Warning, WinoCustomMessageDialogIcon.Warning);
        }

        if (imported == 0) return;

        await LoadOpenPgpKeysAsync();
        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, string.Format(Translator.OpenPgp_KeysImported, imported), InfoBarMessageType.Success);
    });

    [RelayCommand]
    private Task ExportOpenPgpPublicKeyAsync(OpenPgpKeyInfo key)
        => RunOpenPgpAsync(openPgp => SaveKeyAsync($"{GetFileName(key)}.asc", () => openPgp.ExportPublicKey(key.Fingerprint)));

    [RelayCommand]
    private Task ExportOpenPgpPrivateKeyAsync(OpenPgpKeyInfo key) => RunOpenPgpAsync(async openPgp =>
    {
        var passphrase = await _dialogService.ShowTextInputDialogAsync(string.Empty, Translator.OpenPgp_Passphrase_Title,
            Translator.OpenPgp_Passphrase_Export, Translator.Buttons_OK);

        if (!string.IsNullOrEmpty(passphrase))
            await SaveKeyAsync($"{GetFileName(key)}-private.asc", () => openPgp.ExportPrivateKey(key.Fingerprint, passphrase));
    });

    [RelayCommand]
    private Task RemoveOpenPgpKeyAsync(OpenPgpKeyInfo key) => RunOpenPgpAsync(async openPgp =>
    {
        var question = string.Format(key.HasPrivateKey ? Translator.OpenPgp_RemovePrivateKey_Question : Translator.OpenPgp_RemoveKey_Question, key.DisplayName);

        if (!await ConfirmAsync(question)) return;

        openPgp.Remove(key.Fingerprint);
        await LoadOpenPgpKeysAsync();
    });

    private async Task SaveKeyAsync(string fileName, Func<byte[]> export)
    {
        var path = await _dialogService.PickFilePathAsync(fileName);
        if (string.IsNullOrEmpty(path)) return;

        var data = await Task.Run(export);
        await using var stream = await _fileService.GetFileStreamAsync(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileName(path))
            ?? throw new IOException(path);
        await stream.WriteAsync(data);

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, string.Format(Translator.OpenPgp_KeySaved, path), InfoBarMessageType.Success);
    }

    private static string GetFileName(OpenPgpKeyInfo key) => key.Addresses.FirstOrDefault() is { Length: > 0 } address
        ? string.Concat(address.Split(Path.GetInvalidFileNameChars()))
        : key.Fingerprint;

    private async Task RunOpenPgpAsync(Func<IOpenPgpService, Task> action)
    {
        if (_openPgp == null) return;

        try
        {
            await action(_openPgp);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "An OpenPGP key operation failed.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }
}
