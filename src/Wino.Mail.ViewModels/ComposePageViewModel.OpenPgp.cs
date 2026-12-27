#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using MimeKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.ViewModels;

/// <summary>
/// OpenPGP: the choice is kept in the draft, a draft that will be encrypted is stored encrypted for the sender alone,
/// and the message is signed and encrypted for its recipients only when it is sent.
/// </summary>
public partial class ComposePageViewModel
{
    private readonly IOpenPgpService? _openPgp;

    /// <summary>The sending address has its own OpenPGP key and the account sends the message as Wino builds it.</summary>
    [ObservableProperty]
    public partial bool IsOpenPgpAvailable { get; set; }

    [ObservableProperty]
    public partial bool CanSignWithOpenPgp { get; set; }

    [ObservableProperty]
    public partial bool IsOpenPgpSignatureEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsOpenPgpEncryptionEnabled { get; set; }

    partial void OnIsOpenPgpSignatureEnabledChanged(bool value) => TurnOffSmime(value);

    partial void OnIsOpenPgpEncryptionEnabledChanged(bool value) => TurnOffSmime(value);

    partial void OnIsSmimeSignatureEnabledChanged(bool value) => TurnOffOpenPgp(value);

    partial void OnIsSmimeEncryptionEnabledChanged(bool value) => TurnOffOpenPgp(value);

    private void TurnOffSmime(bool isOpenPgpOn)
    {
        if (!isOpenPgpOn) return;

        IsSmimeSignatureEnabled = false;
        IsSmimeEncryptionEnabled = false;
    }

    private void TurnOffOpenPgp(bool isSmimeOn)
    {
        if (!isSmimeOn) return;

        IsOpenPgpSignatureEnabled = false;
        IsOpenPgpEncryptionEnabled = false;
    }

    private void RefreshOpenPgpAvailability()
    {
        var key = _openPgp != null && ComposingAccount is { } account && _providerRegistry?.GetTraits(account).SendsRawMime == true
            ? _openPgp.FindOwnKey(SelectedAlias?.AliasAddress)
            : null;

        IsOpenPgpAvailable = key != null;
        CanSignWithOpenPgp = key?.CanSign == true;

        // The other address has no key, and the user must know that the text is no longer protected.
        if (IsOpenPgpEncryptionEnabled && !IsOpenPgpAvailable && SelectedAlias != null)
        {
            _dialogService.InfoBarMessage(Translator.OpenPgp_EncryptionOff_Title,
                string.Format(Translator.OpenPgp_NoOwnKey, SelectedAlias.AliasAddress), InfoBarMessageType.Warning);
        }

        IsOpenPgpSignatureEnabled &= CanSignWithOpenPgp;
        IsOpenPgpEncryptionEnabled &= IsOpenPgpAvailable;
    }

    /// <summary>
    /// The draft with its text readable. Null when it is encrypted and cannot be opened: the composer must then stay
    /// closed, because its first save would replace the encrypted draft.
    /// </summary>
    private async Task<MimeMessage?> OpenDraftAsync(MimeMessage stored)
    {
        var options = OpenPgpDraftOptions.Read(stored);
        var readable = stored;

        if (_openPgp != null)
        {
            var opened = await Task.Run(() => _openPgp.Open(stored)).ConfigureAwait(false);

            if (opened.IsEncrypted)
            {
                if (!opened.IsDecrypted)
                {
                    _dialogService.InfoBarMessage(Translator.OpenPgp_DraftNotOpened_Title,
                        opened.Message.TextBody?.Trim() ?? string.Empty, InfoBarMessageType.Error);
                    return null;
                }

                readable = opened.Message;
                options ??= new OpenPgpDraftOptions(opened.Signatures.Count > 0, true);
            }
        }

        await ExecuteUIThread(() =>
        {
            IsOpenPgpSignatureEnabled = options?.Sign == true;
            IsOpenPgpEncryptionEnabled = options?.Encrypt == true;
            RefreshOpenPgpAvailability();
        });

        return readable;
    }

    /// <summary>The message a save writes: encrypted for the sender when it will be sent encrypted.</summary>
    private MimeMessage GetDraftToStore(MimeMessage draft)
    {
        new OpenPgpDraftOptions(IsOpenPgpSignatureEnabled, IsOpenPgpEncryptionEnabled).Write(draft);

        if (!IsOpenPgpEncryptionEnabled || _openPgp == null)
            return draft;

        return _openPgp.EncryptDraft(draft) ?? throw new InvalidOperationException(Translator.OpenPgp_OwnKeyCannotEncrypt);
    }

    private async Task<bool> ValidateOpenPgpAsync()
    {
        if (!IsOpenPgpEncryptionEnabled || _openPgp == null)
            return true;

        if (BCCItems.Count > 0)
        {
            await _dialogService.ShowMessageAsync(Translator.OpenPgp_BccNotSupported, Translator.DialogMessage_ComposerValidationFailedTitle, WinoCustomMessageDialogIcon.Warning);
            return false;
        }

        var missing = _openPgp.GetAddressesWithoutKey(ToItems.Concat(CCItems).Select(static item => item.Address));

        if (missing.Count == 0)
            return true;

        await _dialogService.ShowMessageAsync(string.Format(Translator.OpenPgp_MissingKeys_Message, string.Join(", ", missing)),
            Translator.OpenPgp_MissingKeys_Title, WinoCustomMessageDialogIcon.Warning);
        return false;
    }
}
