#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Security;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.ViewModels;

public partial class MailRenderingPageViewModel
{
    private readonly IOpenPgpService? _openPgp;
    private (MimeMessageInformation Source, OpenPgpMessage Message)? _openedMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpenPgpSigned))]
    [NotifyPropertyChangedFor(nameof(IsOpenPgpSignatureValid))]
    [NotifyPropertyChangedFor(nameof(IsOpenPgpSignatureInvalid))]
    [NotifyPropertyChangedFor(nameof(OpenPgpSignatureText))]
    [NotifyPropertyChangedFor(nameof(IsOpenPgpEncrypted))]
    [NotifyPropertyChangedFor(nameof(OpenPgpEncryptionText))]
    public partial OpenPgpMessage? CurrentOpenPgpMessage { get; set; }

    public bool IsOpenPgpSigned => CurrentOpenPgpMessage?.Signatures.Count > 0;
    public bool IsOpenPgpSignatureValid => MainSignature?.Status == OpenPgpSignatureStatus.Valid;
    public bool IsOpenPgpSignatureInvalid => MainSignature?.Status is OpenPgpSignatureStatus.Invalid or OpenPgpSignatureStatus.DifferentSender or OpenPgpSignatureStatus.KeyNotValid;
    public string OpenPgpSignatureText => MainSignature is { } signature ? GetSignatureText(signature) : string.Empty;
    public bool IsOpenPgpEncrypted => CurrentOpenPgpMessage?.IsEncrypted == true;
    public string OpenPgpEncryptionText => CurrentOpenPgpMessage?.IsDecrypted == true ? Translator.OpenPgp_Encrypted : Translator.OpenPgp_EncryptedNotOpened;

    private OpenPgpSignatureInfo? MainSignature
        => CurrentOpenPgpMessage?.Signatures.FirstOrDefault(static signature => signature.Status == OpenPgpSignatureStatus.Valid)
            ?? CurrentOpenPgpMessage?.Signatures.FirstOrDefault();

    /// <summary>The message as the reader shows it. A second render of the same message gets the same instance.</summary>
    private async Task<OpenPgpMessage> OpenMessageAsync(MimeMessageInformation information)
    {
        if (_openedMessage is { } opened && ReferenceEquals(opened.Source, information))
            return opened.Message;

        var message = _openPgp == null
            ? new OpenPgpMessage(information.MimeMessage, false, OpenPgpOpenFailure.None, [])
            : await Task.Run(() => _openPgp.Open(information.MimeMessage)).ConfigureAwait(false);

        _openedMessage = (information, message);
        return message;
    }

    [RelayCommand]
    private async Task ShowOpenPgpSignatureInfoAsync()
    {
        if (_openPgp == null || MainSignature is not { } signature || CurrentOpenPgpMessage is not { } message)
            return;

        var details = new List<string> { GetSignatureText(signature) };

        if (signature.Key is { } key)
            details.Add(string.Format(Translator.OpenPgp_KeyDetails, key.DisplayName, key.DisplayFingerprint, key.ExpiresText));
        else
            details.Add(string.Format(Translator.OpenPgp_UnknownKeyDetails, signature.KeyId));

        details.Add(string.Format(Translator.OpenPgp_SignedOn, signature.CreatedUtc.ToLocalTime().ToString("g")));

        if (signature.Status == OpenPgpSignatureStatus.UnknownKey && FindSenderKey(message) is { } senderKey)
        {
            details.Add(string.Format(Translator.OpenPgp_ImportSenderKey_Question, senderKey.Key.DisplayName, senderKey.Key.DisplayFingerprint));

            if (!await _dialogService.ShowConfirmationDialogAsync(string.Join("\n\n", details), Translator.OpenPgp_Signature_Title, Translator.OpenPgp_ImportSenderKey_Button))
                return;

            try
            {
                if (_openPgp.ImportPublicKey(senderKey.Data, senderKey.Key.Fingerprint))
                {
                    _openedMessage = null;
                    await RerenderForPrivacyAsync();
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not import the OpenPGP key of a sender.");
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
            }

            return;
        }

        await _dialogService.ShowMessageAsync(string.Join("\n\n", details), Translator.OpenPgp_Signature_Title,
            IsOpenPgpSignatureInvalid ? WinoCustomMessageDialogIcon.Warning : WinoCustomMessageDialogIcon.Information);
    }

    /// <summary>A key the message carries for its own sender. A key for any other address is not offered.</summary>
    private (byte[] Data, OpenPgpKeyInfo Key)? FindSenderKey(OpenPgpMessage message)
    {
        var sender = message.Message.From.Mailboxes.FirstOrDefault()?.Address;

        if (_openPgp == null || string.IsNullOrEmpty(sender))
            return null;

        foreach (var data in message.CarriedKeys)
        {
            if (_openPgp.ReadPublicKeys(data).FirstOrDefault(key => key.IsFor(sender)) is { } key)
                return (data, key);
        }

        return null;
    }

    private static string GetSignatureText(OpenPgpSignatureInfo signature) => signature.Status switch
    {
        OpenPgpSignatureStatus.Valid => Translator.OpenPgp_Signature_Valid,
        OpenPgpSignatureStatus.UnknownKey => Translator.OpenPgp_Signature_UnknownKey,
        OpenPgpSignatureStatus.DifferentSender => Translator.OpenPgp_Signature_DifferentSender,
        OpenPgpSignatureStatus.KeyNotValid => Translator.OpenPgp_Signature_KeyNotValid,
        _ => Translator.OpenPgp_Signature_Invalid
    };
}
