#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Mails;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Requests;
using Wino.Mail.ViewModels.Activation;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Links;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Drives the open items panel that replaces the daily briefing while <see cref="BriefingOpenItemsSwitch"/> is on: a
/// sign-in code card, then the To do, Waiting, Good to know and Done groups of <see cref="IBriefingOpenItemsService"/>.
/// </summary>
public sealed partial class BriefingOpenItemsPanelViewModel : ObservableObject, IRecipient<BriefingOpenItemsChanged>, IDisposable
{
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(8);

    private readonly IMessenger _messenger;
    private readonly IBriefingOpenItemsService _service;
    private readonly IDispatcher _dispatcher;
    private readonly IMailDialogService _dialogService;
    private readonly IMailService _mailService;
    private readonly IMimeFileService _mimeFileService;
    private readonly IWinoRequestDelegator _requestDelegator;
    private readonly IClipboardService _clipboardService;
    private readonly ILinkBrowserService _linkBrowser;
    private readonly IApplicationShellHost _shellHost;
    private readonly INotificationResponseNavigator _mailNavigator;
    private readonly ConnectedItemsCoordinator _connectedItems;

    private CancellationTokenSource? _undoCancellation;
    private (string LineId, bool Done)? _undo;
    private bool _undoHeld;
    private bool _isRegistered;
    private bool _isLoading;
    private bool _loadAgain;

    public BriefingOpenItemsPanelViewModel(
        IMessenger messenger,
        IBriefingOpenItemsService service,
        IDispatcher dispatcher,
        IMailDialogService dialogService,
        IMailService mailService,
        IMimeFileService mimeFileService,
        IWinoRequestDelegator requestDelegator,
        IClipboardService clipboardService,
        ILinkBrowserService linkBrowser,
        IApplicationShellHost shellHost,
        INotificationResponseNavigator mailNavigator,
        ConnectedItemsCoordinator connectedItems)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _service = service;
        _dispatcher = dispatcher;
        _dialogService = dialogService;
        _mailService = mailService;
        _mimeFileService = mimeFileService;
        _requestDelegator = requestDelegator;
        _clipboardService = clipboardService;
        _linkBrowser = linkBrowser;
        _shellHost = shellHost;
        _mailNavigator = mailNavigator;
        _connectedItems = connectedItems;

        Groups =
        [
            new BriefingOpenItemGroupViewModel(BriefingLineGroup.ToDo, true),
            new BriefingOpenItemGroupViewModel(BriefingLineGroup.Waiting, true),
            new BriefingOpenItemGroupViewModel(BriefingLineGroup.GoodToKnow, true),
            new BriefingOpenItemGroupViewModel(BriefingLineGroup.Done, false),
        ];
    }

    public event EventHandler? CloseRequested;

    public ObservableCollection<BriefingOpenItemGroupViewModel> Groups { get; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool HasCode { get; set; }

    [ObservableProperty]
    public partial string Code { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CodeDetails { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsUndoVisible { get; set; }

    [ObservableProperty]
    public partial string UndoMessage { get; set; } = string.Empty;

    private string _codeMailKey = string.Empty;

    public async Task InitializeAsync()
    {
        if (!_isRegistered)
        {
            _messenger.Register(this);
            _isRegistered = true;
        }

        await LoadAsync().ConfigureAwait(false);
    }

    public void Receive(BriefingOpenItemsChanged message) => _ = LoadAsync();

    /// <summary>The panel closed: what it showed is no longer new.</summary>
    public Task MarkSeenAsync() => _service.MarkSeenAsync();

    private async Task LoadAsync()
    {
        if (_isLoading)
        {
            _loadAgain = true;
            return;
        }

        _isLoading = true;
        try
        {
            do
            {
                _loadAgain = false;
                var snapshot = await _service.GetSnapshotAsync().ConfigureAwait(false);
                await _dispatcher.ExecuteOnUIThread(() => Show(snapshot)).ConfigureAwait(false);
            }
            while (_loadAgain);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Loading the open items briefing failed.");
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void Show(BriefingOpenItemsSnapshot snapshot)
    {
        foreach (var group in Groups)
        {
            var expanded = group.Items.Where(static item => item.IsExpanded).Select(static item => item.Id).ToHashSet(StringComparer.Ordinal);
            group.Items.Clear();
            foreach (var line in snapshot.Lines.Where(line => line.Group == group.Group))
                group.Items.Add(new BriefingOpenItemViewModel(line) { IsExpanded = expanded.Contains(line.Id) });

            group.HasItems = group.Items.Count > 0;
        }

        IsEmpty = !snapshot.Lines.Any(static line => line.Group != BriefingLineGroup.Done);
        if (snapshot.Code is { } code)
        {
            _codeMailKey = code.MailKey;
            Code = code.Code;
            CodeDetails = string.Format(
                CultureInfo.CurrentCulture,
                Translator.BriefingOpenItems_CodeFrom,
                code.SenderName,
                code.ValidUntilUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture));
            HasCode = true;
        }
        else
        {
            _codeMailKey = string.Empty;
            Code = string.Empty;
            CodeDetails = string.Empty;
            HasCode = false;
        }
    }

    [RelayCommand]
    private void ToggleGroup(BriefingOpenItemGroupViewModel? group)
    {
        if (group is not null)
            group.IsExpanded = !group.IsExpanded;
    }

    [RelayCommand]
    private void ToggleDetails(BriefingOpenItemViewModel? item)
    {
        if (item is not null)
            item.IsExpanded = !item.IsExpanded;
    }

    /// <summary>The circle: Done for To do and Waiting, Dismiss for Good to know, Open again for Done. Offers Undo.</summary>
    [RelayCommand]
    private async Task ToggleDoneAsync(BriefingOpenItemViewModel? item)
    {
        if (item is null)
            return;

        var done = !item.IsDone;
        try
        {
            await _service.SetLineDoneAsync(item.Id, done).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception).ConfigureAwait(false);
            return;
        }

        var message = !done
            ? Translator.BriefingOpenItems_Reopened
            : item.Line.Group == BriefingLineGroup.GoodToKnow ? Translator.BriefingOpenItems_Dismissed : Translator.BriefingOpenItems_MarkedDone;
        await ShowUndoAsync(item.Id, done, message).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        var undo = _undo;
        _undo = null;
        _undoCancellation?.Cancel();
        await _dispatcher.ExecuteOnUIThread(() => IsUndoVisible = false).ConfigureAwait(false);
        if (undo is { } last)
            await _service.SetLineDoneAsync(last.LineId, !last.Done).ConfigureAwait(false);
    }

    private async Task ShowUndoAsync(string lineId, bool done, string message)
    {
        _undoCancellation?.Cancel();
        var cancellation = _undoCancellation = new CancellationTokenSource();
        _undo = (lineId, done);
        await _dispatcher.ExecuteOnUIThread(() =>
        {
            UndoMessage = message;
            IsUndoVisible = true;
        }).ConfigureAwait(false);

        if (!_undoHeld)
            await HideUndoLaterAsync(cancellation.Token).ConfigureAwait(false);
    }

    /// <summary>The Undo message stays while the pointer is on it; the time starts again when the pointer leaves.</summary>
    public void HoldUndo(bool hold)
    {
        _undoHeld = hold;
        _undoCancellation?.Cancel();
        if (hold || _undo is null)
            return;

        var cancellation = _undoCancellation = new CancellationTokenSource();
        _ = HideUndoLaterAsync(cancellation.Token);
    }

    private async Task HideUndoLaterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(UndoTime, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _undo = null;
        await _dispatcher.ExecuteOnUIThread(() => IsUndoVisible = false).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ExecuteActionAsync(BriefingOpenItemViewModel? item)
    {
        if (item is null)
            return;

        try
        {
            switch (item.Line.Action)
            {
                case BriefingLineActionKind.CopyCode when item.Line.Code is { } code:
                    await CopyAsync(code, Translator.DailyBriefing_CodeCopied).ConfigureAwait(false);
                    break;
                case BriefingLineActionKind.Pay or BriefingLineActionKind.Track or BriefingLineActionKind.CheckIn or BriefingLineActionKind.OpenLink:
                    if (await _service.GetActionAddressAsync(item.Id).ConfigureAwait(false) is { } address)
                        (await _linkBrowser.OpenLinkAsync(address, item.Line.ActionMailAccountId).ConfigureAwait(false)).ThrowIfNotSucceeded();
                    else
                        await OpenMailAsync(item).ConfigureAwait(false);
                    break;
                case BriefingLineActionKind.Reply:
                    await ReplyAsync(item).ConfigureAwait(false);
                    break;
                case BriefingLineActionKind.AddToCalendar:
                    await AddToCalendarAsync(item).ConfigureAwait(false);
                    break;
                default:
                    await OpenMailAsync(item).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private Task OpenMailAsync(BriefingOpenItemViewModel? item)
    {
        var mail = item?.Line.Mails.LastOrDefault(static mail => !mail.Outgoing) ?? item?.Line.Mails.LastOrDefault();
        return mail is null ? Task.CompletedTask : OpenAsync(mail.LocalAccountId, mail.FileId);
    }

    [RelayCommand]
    private Task OpenLineMailAsync(BriefingOpenItemMailViewModel? mail)
        => mail is null ? Task.CompletedTask : OpenAsync(mail.Mail.LocalAccountId, mail.Mail.FileId);

    [RelayCommand]
    private Task CopyValueAsync(BriefingOpenItemValueViewModel? value)
        => value is null ? Task.CompletedTask : CopyAsync(value.Value, Translator.BriefingOpenItems_Copied);

    [RelayCommand]
    private Task CopyCodeAsync() => Code.Length == 0 ? Task.CompletedTask : CopyAsync(Code, Translator.DailyBriefing_CodeCopied);

    [RelayCommand]
    private async Task DismissCodeAsync()
    {
        if (_codeMailKey.Length > 0)
            await _service.DismissCodeAsync(_codeMailKey).ConfigureAwait(false);
    }

    private async Task CopyAsync(string text, string message)
    {
        try
        {
            (await _clipboardService.CopyTextAsync(text).ConfigureAwait(false)).ThrowIfNotSucceeded();
            await _dispatcher.ExecuteOnUIThread(() => _dialogService.InfoBarMessage(
                Translator.DailyBriefing_Title, message, InfoBarMessageType.Success)).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The mail list answers the navigation request only while Mail is shown. From another mode the mail opens the way a
    /// notification opens it.
    /// </summary>
    private async Task OpenAsync(Guid accountId, Guid fileId)
    {
        try
        {
            var mail = await _service.GetMailAsync(accountId, fileId).ConfigureAwait(false);
            if (mail is null)
                return;

            var isMailShown = false;
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                CloseRequested?.Invoke(this, EventArgs.Empty);
                isMailShown = _shellHost.IsShellActive(WinoApplicationMode.Mail);
                if (isMailShown)
                    _messenger.Send(new MailItemNavigationRequested(mail.UniqueId, ScrollToItem: true));
            }).ConfigureAwait(false);

            if (!isMailShown && mail.FolderId != Guid.Empty)
                await _mailNavigator.OpenMailAsync(accountId, mail.FolderId, mail).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception).ConfigureAwait(false);
        }
    }

    private async Task<MailCopy?> ActionMailAsync(BriefingOpenItemViewModel item)
        => item.Line.ActionMailFileId == Guid.Empty
            ? null
            : await _service.GetMailAsync(item.Line.ActionMailAccountId, item.Line.ActionMailFileId).ConfigureAwait(false);

    /// <summary>Starts a reply draft for the line's latest mail from a person, the same way the message list does.</summary>
    private async Task ReplyAsync(BriefingOpenItemViewModel item)
    {
        var mailCopy = await ActionMailAsync(item).ConfigureAwait(false);
        if (mailCopy?.AssignedAccount is null || mailCopy.FileId == Guid.Empty)
        {
            await OpenMailAsync(item).ConfigureAwait(false);
            return;
        }

        var mimeInformation = await _mimeFileService
            .GetMimeMessageInformationAsync(mailCopy.FileId, mailCopy.AssignedAccount.Id)
            .ConfigureAwait(false);
        if (mimeInformation?.MimeMessage is null)
        {
            await OpenMailAsync(item).ConfigureAwait(false);
            return;
        }

        var options = new DraftCreationOptions
        {
            Reason = DraftCreationReason.Reply,
            ReferencedMessage = new ReferencedMessage
            {
                MimeMessage = mimeInformation.MimeMessage,
                MailCopy = mailCopy,
            },
        };

        var isMailShown = false;
        await _dispatcher.ExecuteOnUIThread(() =>
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            isMailShown = _shellHost.IsShellActive(WinoApplicationMode.Mail);
        }).ConfigureAwait(false);

        if (!isMailShown && !await _mailNavigator.ShowDraftsAsync(mailCopy.AssignedAccount.Id).ConfigureAwait(false))
            return;

        var (draftMailCopy, draftBase64MimeMessage) = await _mailService
            .CreateDraftAsync(mailCopy.AssignedAccount.Id, options)
            .ConfigureAwait(false);

        await _requestDelegator.ExecuteAsync(new DraftPreparationRequest(
            mailCopy.AssignedAccount, draftMailCopy, draftBase64MimeMessage, options.Reason, mailCopy))
            .ConfigureAwait(false);

        if (!isMailShown)
            await _mailNavigator.OpenComposerAsync(draftMailCopy).ConfigureAwait(false);
    }

    /// <summary>An all-day event on the line's date, named after the line.</summary>
    private async Task AddToCalendarAsync(BriefingOpenItemViewModel item)
    {
        var mail = await ActionMailAsync(item).ConfigureAwait(false);
        if (mail is null)
            return;

        DateTime? start = item.Line.Due is { } due ? due.ToDateTime(TimeOnly.MinValue) : null;
        await _dispatcher.ExecuteOnUIThread(() => CloseRequested?.Invoke(this, EventArgs.Empty)).ConfigureAwait(false);
        await _connectedItems.CreateEventFromMailAsync(mail, start, start?.AddDays(1), start is not null, item.Title).ConfigureAwait(false);
    }

    private Task ShowErrorAsync(Exception exception)
        => _dispatcher.ExecuteOnUIThread(() => _dialogService.InfoBarMessage(
            Translator.GeneralTitle_Error,
            $"{Translator.BriefingOpenItems_ActionFailed} {exception.Message}",
            InfoBarMessageType.Error));

    public void Dispose()
    {
        _undoCancellation?.Cancel();
        if (_isRegistered)
        {
            _messenger.UnregisterAll(this);
            _isRegistered = false;
        }
    }
}
