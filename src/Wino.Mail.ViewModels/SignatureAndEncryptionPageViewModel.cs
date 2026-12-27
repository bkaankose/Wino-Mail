#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Common;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class SignatureAndEncryptionPageViewModel : MailBaseViewModel
{
    private const int InvalidPasswordHResult = unchecked((int)0x80070056);

    private readonly ISmimeCertificateService _smimeCertificateService;
    private readonly IMailDialogService _dialogService;
    private readonly IFileService _fileService;
    private readonly IClipboardService _clipboardService;

    public bool IsSmimeAvailable { get; }

    public SecurityItemGroupViewModel PersonalCertificates { get; }

    public SecurityItemGroupViewModel RecipientCertificates { get; }

    public SignatureAndEncryptionPageViewModel(
        IMessenger messenger,
        IMailDialogService dialogService,
        ISmimeCertificateService smimeCertificateService,
        IFileService fileService,
        IPlatformCapabilities platformCapabilities,
        IOpenPgpService openPgp,
        IAccountService accountService,
        IClipboardService clipboardService) : base(messenger)
    {
        _openPgp = openPgp;
        _accountService = accountService;
        _clipboardService = clipboardService;
        IsSmimeAvailable = platformCapabilities.Smime;
        _dialogService = dialogService;
        _fileService = fileService;
        _smimeCertificateService = smimeCertificateService;

        var certificates = new SecurityItemActions(ImportCertificatesAsync, ExportAsync, BackUpPrivateKeyAsync, CopyIdentifierAsync, RemoveAsync);
        PersonalCertificates = new SecurityItemGroupViewModel("PersonalCertificates", true, Translator.SecurityItems_YourCertificates_Title,
            Translator.SecurityItems_YourCertificates_Description, Translator.SecurityItems_YourCertificates_Empty, certificates);
        RecipientCertificates = new SecurityItemGroupViewModel("RecipientCertificates", false, Translator.SecurityItems_RecipientCertificates_Title,
            Translator.SecurityItems_RecipientCertificates_Description, Translator.SecurityItems_RecipientCertificates_Empty, certificates);

        var keys = certificates with { Import = _ => ImportOpenPgpKeysAsync() };
        OwnKeys = new SecurityItemGroupViewModel("OwnKeys", true, Translator.SecurityItems_YourKeys_Title,
            Translator.SecurityItems_YourKeys_Description, Translator.SecurityItems_YourKeys_Empty, keys);
        PublicKeys = new SecurityItemGroupViewModel("PublicKeys", false, Translator.SecurityItems_PublicKeys_Title,
            Translator.SecurityItems_PublicKeys_Description, Translator.SecurityItems_PublicKeys_Empty, keys);
    }

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        _ = RunAsync(async () =>
        {
            await LoadCertificatesAsync();
            await LoadOpenPgpKeysAsync();
        });
    }

    private async Task LoadCertificatesAsync()
    {
        if (!IsSmimeAvailable) return;

        var (personal, recipient) = await Task.Run(() => (
            ReadCertificates(PersonalCertificates, SmimeCertificatePurpose.Personal),
            ReadCertificates(RecipientCertificates, SmimeCertificatePurpose.Recipient)));

        await ExecuteUIThread(() =>
        {
            PersonalCertificates.SetItems(personal);
            RecipientCertificates.SetItems(recipient);
        });
    }

    private List<SecurityItemViewModel> ReadCertificates(SecurityItemGroupViewModel group, SmimeCertificatePurpose purpose)
    {
        var items = new List<SecurityItemViewModel>();

        foreach (var certificate in _smimeCertificateService.GetCertificates(purpose))
        {
            using (certificate) items.Add(SecurityItemViewModel.FromCertificate(group, certificate, DateTime.Now));
        }

        return items;
    }

    private Task ImportCertificatesAsync(SecurityItemGroupViewModel group) => RunAsync(async () =>
    {
        // The macOS certificate store also reads .p7b files.
        string[] extensions = OperatingSystem.IsMacOS()
            ? [".pfx", ".p12", ".cer", ".crt", ".pem", ".p7b"]
            : [".pfx", ".p12", ".cer", ".crt", ".pem"];
        var purpose = group.IsOwn ? SmimeCertificatePurpose.Personal : SmimeCertificatePurpose.Recipient;
        var failures = new List<string>();
        var imported = 0;

        foreach (var file in await _dialogService.PickFilesAsync([.. extensions]) ?? [])
        {
            try
            {
                if (await ImportCertificateFileAsync(file, purpose)) imported++;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "A certificate file could not be imported.");
                failures.Add($"{file.FileName}: {ex.Message}");
            }
        }

        if (imported > 0)
        {
            await LoadCertificatesAsync();
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.Smime_ImportCertificates_Success, InfoBarMessageType.Success);
        }

        if (failures.Count > 0)
            await _dialogService.ShowMessageAsync(string.Format(Translator.Smime_ImportCertificates_Error, "\n\n" + string.Join("\n", failures)),
                Translator.GeneralTitle_Warning, WinoCustomMessageDialogIcon.Warning);
    });

    /// <summary>Imports one file and asks for its password only when it has one. False when the user cancels.</summary>
    private async Task<bool> ImportCertificateFileAsync(SharedFile file, SmimeCertificatePurpose purpose)
    {
        var extension = file.FileExtension?.ToLowerInvariant() ?? string.Empty;
        var canHavePassword = extension is ".pfx" or ".p12";
        string? password = null;

        while (true)
        {
            try
            {
                await Task.Run(() => _smimeCertificateService.ImportCertificate(extension, file.Data, password, purpose));
                return true;
            }
            catch (Exception ex) when (canHavePassword && IsPasswordError(ex))
            {
                password = await _dialogService.ShowWinoAccountSyncSecretDialogAsync(new SyncSnapshotSecretRequest(
                    IsPassphrase: true,
                    WasRejected: password != null,
                    Title: Translator.Smime_CertificatePassword_Title,
                    Description: string.Format(Translator.SecurityItems_CertificatePassword_Message, file.FileName),
                    FieldLabel: Translator.SecurityItems_Password));

                if (password == null) return false;
            }
        }
    }

    // The platform stores report a wrong password with this code or, in Bouncy Castle, only in the message.
    private static bool IsPasswordError(Exception exception)
        => exception.HResult == InvalidPasswordHResult || exception.Message.Contains("password", StringComparison.OrdinalIgnoreCase);

    private Task ExportAsync(IReadOnlyList<SecurityItemViewModel> items) => RunAsync(async () =>
    {
        var saved = 0;

        foreach (var item in items)
        {
            var name = GetFileName(item);
            var isSaved = item.IsCertificate
                ? await SaveFileAsync($"{name}.cer", () => item.CertificateData)
                : await SaveFileAsync($"{name}.asc", () => _openPgp.ExportPublicKey(item.Identifier));

            if (isSaved) saved++;
        }

        if (saved == 0) return;

        items[0].Group.IsSelecting = false;
        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SecurityItems_Saved, InfoBarMessageType.Success);
    });

    private Task RemoveAsync(IReadOnlyList<SecurityItemViewModel> items) => RunAsync(async () =>
    {
        if (items.Count == 0) return;

        var (group, isCertificate) = (items[0].Group, items[0].IsCertificate);
        var title = (items.Count, isCertificate, group.IsOwn) switch
        {
            ( > 1, _, _) => string.Format(Translator.SecurityItems_Remove_ManyTitle, items.Count),
            (_, true, _) => Translator.SecurityItems_Remove_CertificateTitle,
            (_, _, true) => Translator.SecurityItems_Remove_KeyTitle,
            _ => Translator.SecurityItems_Remove_PublicKeyTitle
        };
        var names = string.Join("\n", items.Select(static item => item.HasAddress ? $"{item.Name} ({item.Address})" : item.Name));
        var consequence = group.IsOwn ? Translator.SecurityItems_Remove_OwnMessage : Translator.SecurityItems_Remove_OtherMessage;

        if (!await _dialogService.ShowConfirmationDialogAsync($"{names}\n\n{consequence}", title, Translator.Buttons_Remove)) return;

        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                if (isCertificate)
                    _smimeCertificateService.RemoveCertificate(item.Identifier, group.IsOwn ? SmimeCertificatePurpose.Personal : SmimeCertificatePurpose.Recipient);
                else
                    _openPgp.Remove(item.Identifier);
            }
        });

        if (isCertificate) await LoadCertificatesAsync();
        else await LoadOpenPgpKeysAsync();

        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SecurityItems_Removed, InfoBarMessageType.Success);
    });

    private Task CopyIdentifierAsync(SecurityItemViewModel item) => RunAsync(async () =>
    {
        (await _clipboardService.CopyTextAsync(item.Identifier)).ThrowIfNotSucceeded();
        _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SecurityItems_Copied, InfoBarMessageType.Success);
    });

    /// <summary>False when the user cancels the save dialog.</summary>
    private async Task<bool> SaveFileAsync(string fileName, Func<byte[]> export, bool isPrivate = false)
    {
        var path = await _dialogService.PickFilePathAsync(fileName);
        if (string.IsNullOrEmpty(path)) return false;

        var data = await Task.Run(export);

        // Write to the exact picked path; a sandboxed save panel grants no other name.
        await using var stream = await _fileService.GetFileStreamAsync(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileName(path))
            ?? throw new IOException(path);

        if (isPrivate && !OperatingSystem.IsWindows() && stream is FileStream file)
            RestrictToOwner(file);

        await stream.WriteAsync(data);
        return true;
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void RestrictToOwner(FileStream file)
    {
        try
        {
            File.SetUnixFileMode(file.SafeFileHandle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Some drives have no file permissions; the passphrase still protects the key.
            Log.Warning(ex, "The key backup file could not be limited to its owner.");
        }
    }

    private static string GetFileName(SecurityItemViewModel item)
    {
        var name = !item.IsCertificate && item.HasAddress ? item.Address : item.Name;
        var cleaned = string.Concat(name.Split([.. Path.GetInvalidFileNameChars(), ':'])).Trim();
        return cleaned.Length == 0 ? item.Identifier : cleaned;
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "A certificate or key operation failed.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }
}
