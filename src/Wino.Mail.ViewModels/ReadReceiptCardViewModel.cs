#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MimeKit;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Requests;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The read-receipt card of the reader: shown when the open message asks for a read receipt (RFC 8098) that may be
/// answered and was not answered yet. In "Always send" mode the receipt goes out without the card when RFC 8098 allows it.
/// </summary>
public partial class ReadReceiptCardViewModel : ObservableObject
{
    private readonly IReadReceiptResponseService? _responseService;
    private readonly IMailProviderRegistry? _providerRegistry;
    private readonly IPreferencesService _preferencesService;
    private readonly IMailDialogService _dialogService;
    private readonly WinoRequestCoordinator _requestCoordinator;
    private readonly Func<Action, Task> _executeOnUIThread;

    private int _version;
    private MailCopy? _mailCopy;
    private MimeMessage? _message;
    private ReadReceiptRequestInfo? _request;
    private MailboxAddress? _from;
    private Guid _accountId;
    private bool _isAwaitingServer;
    private bool _isAutomaticSend;

    public ReadReceiptCardViewModel(IReadReceiptResponseService? responseService,
                                    IMailProviderRegistry? providerRegistry,
                                    IPreferencesService preferencesService,
                                    IMailDialogService dialogService,
                                    WinoRequestCoordinator requestCoordinator,
                                    Func<Action, Task> executeOnUIThread)
    {
        _responseService = responseService;
        _providerRegistry = providerRegistry;
        _preferencesService = preferencesService;
        _dialogService = dialogService;
        _requestCoordinator = requestCoordinator;
        _executeOnUIThread = executeOnUIThread;
    }

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeclineCommand))]
    [NotifyCanExecuteChangedFor(nameof(NeverAskCommand))]
    public partial bool IsSending { get; set; }

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CautionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCaution { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial WinoIconGlyph HeaderGlyph { get; set; } = WinoIconGlyph.MailCheckmark;

    /// <summary>Raised after the user answered on the card, so the view can move focus back to the message.</summary>
    public event EventHandler? Answered;

    private bool CanAnswer => !IsSending && _request is not null;

    public void Reset()
    {
        _version++;
        _mailCopy = null;
        _message = null;
        _request = null;
        _from = null;
        _accountId = Guid.Empty;
        _isAwaitingServer = false;
        _isAutomaticSend = false;

        IsVisible = false;
        IsSending = false;
        IsExpanded = false;
        HasCaution = false;
        CautionText = string.Empty;
        DetailText = string.Empty;
        SummaryText = string.Empty;
        HeaderGlyph = WinoIconGlyph.MailCheckmark;
    }

    /// <summary>Checks the drawn message and shows the card, or sends at once in "Always send" mode. Never throws.</summary>
    public async Task LoadAsync(MailCopy mailCopy, MimeMessage message, IReadOnlyCollection<string> ownAddresses, CancellationToken cancellationToken)
    {
        var version = _version;

        try
        {
            var mode = _preferencesService.ReadReceiptResponseMode;
            var account = mailCopy.AssignedAccount;

            if (mode == ReadReceiptResponseMode.NeverSend || account is null || _responseService is null || _providerRegistry is null)
                return;

            if (!_providerRegistry.GetTraits(account).SendsReadReceipts)
                return;

            if (_responseService.Evaluate(message, mailCopy, ownAddresses) is not { } request)
                return;

            if (await _responseService.IsAnsweredAsync(account.Id, request.MessageId).ConfigureAwait(false))
                return;

            if (cancellationToken.IsCancellationRequested)
                return;

            var from = ResolveFrom(message, account.SenderName, account.Address, ownAddresses);
            var sendAutomatically = mode == ReadReceiptResponseMode.AlwaysSend && !request.RequiresConfirmation;

            await _executeOnUIThread(() =>
            {
                if (version != _version || cancellationToken.IsCancellationRequested)
                    return;

                _mailCopy = mailCopy;
                _message = message;
                _request = request;
                _from = from;
                _accountId = account.Id;

                ApplyTexts(message, request);

                if (!sendAutomatically)
                {
                    IsExpanded = HasCaution;
                    IsVisible = true;
                }
            }).ConfigureAwait(false);

            if (sendAutomatically)
                await _executeOnUIThread(() => _ = SendCoreAsync(version, isAutomatic: true)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Checking the read-receipt request of the open message failed.");
        }
    }

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task SendAsync() => SendCoreAsync(_version, isAutomatic: false);

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task DeclineAsync() => DeclineCoreAsync();

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private async Task NeverAskAsync()
    {
        if (!await DeclineCoreAsync())
            return;

        _preferencesService.ReadReceiptResponseMode = ReadReceiptResponseMode.NeverSend;
        _dialogService.InfoBarMessage(Translator.ReadReceipt_Card_Title, Translator.ReadReceipt_NeverAskNote, InfoBarMessageType.Information);
    }

    private async Task SendCoreAsync(int version, bool isAutomatic)
    {
        if (_responseService is null || _request is not { } request || _message is not { } message
            || _mailCopy is not { } mailCopy || _from is not { } from || IsSending)
        {
            return;
        }

        MimeMessage receipt;

        try
        {
            receipt = _responseService.BuildReceipt(message, request, from, isAutomatic);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Building a read receipt failed.");
            _dialogService.InfoBarMessage(Translator.ReadReceipt_SendFailedTitle, ex.Message, InfoBarMessageType.Error);
            return;
        }

        IsSending = true;
        SummaryText = Translator.ReadReceipt_Card_Sending;
        _isAwaitingServer = true;
        _isAutomaticSend = isAutomatic;

        if (!isAutomatic)
            Answered?.Invoke(this, EventArgs.Empty);

        var isQueued = await _requestCoordinator.SendReadReceiptAsync(mailCopy, _accountId, request.MessageId, receipt);

        if (isQueued || version != _version)
            return;

        await _executeOnUIThread(() => ShowAsking(version, isAutomatic));
    }

    private async Task<bool> DeclineCoreAsync()
    {
        if (_responseService is null || _request is not { } request)
            return false;

        var accountId = _accountId;

        IsVisible = false;
        Answered?.Invoke(this, EventArgs.Empty);

        try
        {
            await _responseService.SaveDeclinedAsync(accountId, request.MessageId);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Storing a declined read-receipt request failed.");
            return false;
        }
    }

    /// <summary>Called on the UI thread for every <see cref="ReadReceiptAnswerChanged"/>.</summary>
    public void OnAnswerChanged(ReadReceiptAnswerChanged message)
    {
        if (_request is not { } request || message.AccountId != _accountId
            || !string.Equals(message.MessageId, request.MessageId, StringComparison.Ordinal))
        {
            return;
        }

        if (message.Source == EntityUpdateSource.ClientReverted && _isAwaitingServer)
        {
            _isAwaitingServer = false;
            ShowAsking(_version, _isAutomaticSend);
            _dialogService.InfoBarMessage(Translator.ReadReceipt_SendFailedTitle, string.Empty, InfoBarMessageType.Error);
            return;
        }

        if (message.Source == EntityUpdateSource.Server && message.IsAnswered)
        {
            var wasManualSend = _isAwaitingServer && !_isAutomaticSend;

            _isAwaitingServer = false;
            IsSending = false;
            IsVisible = false;

            if (wasManualSend)
                _dialogService.InfoBarMessage(Translator.ReadReceipt_Sent, string.Empty, InfoBarMessageType.Success);
        }
    }

    // A failed automatic send shows the card, so the user can still answer.
    private void ShowAsking(int version, bool expand)
    {
        if (version != _version || _message is not { } message || _request is not { } request)
            return;

        IsSending = false;
        ApplyTexts(message, request);
        IsExpanded = expand || HasCaution;
        IsVisible = true;
    }

    private void ApplyTexts(MimeMessage message, ReadReceiptRequestInfo request)
    {
        var sender = message.From.Mailboxes.FirstOrDefault();
        var senderName = sender switch
        {
            { Name: { Length: > 0 } name } when !string.IsNullOrWhiteSpace(name) => name,
            { Address: { Length: > 0 } address } => address,
            _ => Translator.UnknownSender
        };
        var receiptAddresses = string.Join(", ", request.Addresses.Select(mailbox => mailbox.Address));

        SummaryText = Translator.ReadReceipt_Card_Summary;
        DetailText = string.Format(Translator.ReadReceipt_Card_Detail, senderName, receiptAddresses);

        CautionText = request.ConsentIssue switch
        {
            ReadReceiptConsentIssue.MultipleAddresses => string.Format(Translator.ReadReceipt_Card_MultipleAddresses, request.Addresses.Count),
            ReadReceiptConsentIssue.AddressDiffersFromReturnPath => string.Format(Translator.ReadReceipt_Card_AddressWarning, receiptAddresses),
            _ => string.Empty
        };

        HasCaution = CautionText.Length > 0;
        HeaderGlyph = HasCaution ? WinoIconGlyph.Warning : WinoIconGlyph.MailCheckmark;
    }

    // The receipt comes from the address the message was sent to, so an alias answers as that alias.
    private static MailboxAddress ResolveFrom(MimeMessage message, string? senderName, string accountAddress, IReadOnlyCollection<string> ownAddresses)
    {
        var addressedTo = message.To.Mailboxes
            .Concat(message.Cc.Mailboxes)
            .Select(mailbox => mailbox.Address?.Trim())
            .FirstOrDefault(address => !string.IsNullOrEmpty(address) && ownAddresses.Contains(address, StringComparer.OrdinalIgnoreCase));

        return new MailboxAddress(senderName ?? string.Empty, addressedTo ?? accountAddress);
    }
}