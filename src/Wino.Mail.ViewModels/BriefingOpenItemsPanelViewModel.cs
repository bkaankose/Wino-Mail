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
using Wino.Mail.Contracts.Flow;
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
    private (IReadOnlyList<string> LineIds, bool Done)? _undo;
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
    }

    public event EventHandler? CloseRequested;

    /// <summary>The time sections of the selected category.</summary>
    public ObservableCollection<BriefingOpenItemSectionViewModel> Sections { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToDoSelected), nameof(IsWaitingSelected), nameof(IsGoodToKnowSelected), nameof(IsDoneSelected))]
    public partial BriefingLineGroup SelectedGroup { get; set; }

    public bool IsToDoSelected => SelectedGroup == BriefingLineGroup.ToDo;

    public bool IsWaitingSelected => SelectedGroup == BriefingLineGroup.Waiting;

    public bool IsGoodToKnowSelected => SelectedGroup == BriefingLineGroup.GoodToKnow;

    public bool IsDoneSelected => SelectedGroup == BriefingLineGroup.Done;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToDoName))]
    public partial bool HasNewToDo { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WaitingName), nameof(IsWaitingCountNew), nameof(IsWaitingCountPlain))]
    public partial bool HasNewWaiting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoodToKnowName))]
    public partial bool HasNewGoodToKnow { get; set; }

    public string ToDoName => CategoryName(Translator.BriefingOpenItems_GroupToDo, HasNewToDo);

    public string WaitingName => CategoryName(WaitingCount switch
    {
        0 => Translator.BriefingOpenItems_GroupWaiting,
        1 => string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_CategoryItemCountOne, Translator.BriefingOpenItems_GroupWaiting),
        _ => string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_CategoryItemCount, Translator.BriefingOpenItems_GroupWaiting, WaitingCount),
    }, HasNewWaiting);

    /// <summary>Open Waiting lines; the Waiting button shows the number, in the accent colour while some are new.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WaitingName), nameof(HasWaitingCount), nameof(WaitingCountText), nameof(IsWaitingCountNew), nameof(IsWaitingCountPlain))]
    public partial int WaitingCount { get; set; }

    public bool HasWaitingCount => WaitingCount > 0;

    /// <summary>The count badge takes the place of the new-items dot on Waiting.</summary>
    public bool IsWaitingCountNew => HasWaitingCount && HasNewWaiting;

    public bool IsWaitingCountPlain => HasWaitingCount && !HasNewWaiting;

    public string WaitingCountText => WaitingCount > 99 ? "99+" : WaitingCount.ToString(CultureInfo.CurrentCulture);

    public string GoodToKnowName => CategoryName(Translator.BriefingOpenItems_GroupGoodToKnow, HasNewGoodToKnow);

    /// <summary>The selected category has no lines.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial string EmptyText { get; set; } = string.Empty;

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
    private BriefingOpenItemsSnapshot _snapshot = BriefingOpenItemsSnapshot.Empty;
    // Lines that were new when their category was shown keep the place of a new line until the panel closes, so
    // marking them seen does not move them while the user looks at them.
    private readonly HashSet<string> _shownNewIds = [];
    private bool _isOpen;
    private bool _hasChosenGroup;
    private bool _isOlderOpen;
    private CancellationTokenSource? _codeExpiry;

    public async Task InitializeAsync()
    {
        if (!_isRegistered)
        {
            _messenger.Register(this);
            _isRegistered = true;
        }

        await _dispatcher.ExecuteOnUIThread(() =>
        {
            _hasChosenGroup = false;
            _isOlderOpen = false;
            _shownNewIds.Clear();
            _isOpen = true;
        }).ConfigureAwait(false);

        await LoadAsync().ConfigureAwait(false);
    }

    public void Receive(BriefingOpenItemsChanged message) => _ = LoadAsync();

    public void OnClosed()
    {
        _isOpen = false;
        _shownNewIds.Clear();
    }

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
        _snapshot = snapshot;
        ShowCode(snapshot.Code);

        if (!_hasChosenGroup)
        {
            _hasChosenGroup = true;
            var start = StartGroup(snapshot);
            if (start != SelectedGroup)
            {
                SelectedGroup = start;
                return;
            }

            MarkSelectedGroupSeen();
            BuildSections(reset: true);
            return;
        }

        MarkSelectedGroupSeen();
        BuildSections(reset: false);
    }

    private static BriefingLineGroup StartGroup(BriefingOpenItemsSnapshot snapshot)
    {
        foreach (var group in (BriefingLineGroup[])[BriefingLineGroup.ToDo, BriefingLineGroup.Waiting, BriefingLineGroup.GoodToKnow])
        {
            if (snapshot.Lines.Any(line => line.Group == group))
                return group;
        }

        return BriefingLineGroup.ToDo;
    }

    partial void OnSelectedGroupChanged(BriefingLineGroup value)
    {
        MarkSelectedGroupSeen();
        _isOlderOpen = false;
        BuildSections(reset: true);
    }

    private void MarkSelectedGroupSeen()
    {
        var group = SelectedGroup;
        if (!_isOpen || !_snapshot.HasUnseen(group))
            return;

        foreach (var line in _snapshot.Lines)
        {
            if (line.Group == group && line.IsNew)
                _shownNewIds.Add(line.Id);
        }

        _ = MarkGroupSeenAsync(group);
    }

    private async Task MarkGroupSeenAsync(BriefingLineGroup group)
    {
        try
        {
            await _service.MarkGroupSeenAsync(group).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Marking a briefing category seen failed.");
        }
    }

    private void ShowCode(BriefingCodeCard? code)
    {
        _codeExpiry?.Cancel();
        _codeExpiry = null;
        if (code is null)
        {
            _codeMailKey = string.Empty;
            Code = string.Empty;
            CodeDetails = string.Empty;
            HasCode = false;
            return;
        }

        _codeMailKey = code.MailKey;
        Code = code.Code;
        CodeDetails = string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_CodeFrom, code.SenderName);
        HasCode = true;

        var remaining = code.ValidUntilUtc - DateTime.UtcNow;
        if (remaining > TimeSpan.Zero)
        {
            var expiry = _codeExpiry = new CancellationTokenSource();
            _ = ReloadAfterAsync(remaining + TimeSpan.FromSeconds(1), expiry.Token);
        }
    }

    private async Task ReloadAfterAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await LoadAsync().ConfigureAwait(false);
    }

    private void BuildSections(bool reset)
    {
        var group = SelectedGroup;
        var lines = _snapshot.Lines.Where(line => line.Group == group).ToList();

        HasNewToDo = HasNew(BriefingLineGroup.ToDo);
        HasNewWaiting = HasNew(BriefingLineGroup.Waiting);
        HasNewGoodToKnow = HasNew(BriefingLineGroup.GoodToKnow);
        WaitingCount = _snapshot.CountOf(BriefingLineGroup.Waiting);
        IsEmpty = lines.Count == 0;
        EmptyText = group switch
        {
            BriefingLineGroup.Waiting => Translator.BriefingOpenItems_EmptyWaiting,
            BriefingLineGroup.GoodToKnow => Translator.BriefingOpenItems_EmptyGoodToKnow,
            BriefingLineGroup.Done => Translator.BriefingOpenItems_EmptyDone,
            _ => Translator.BriefingOpenItems_EmptyToDo,
        };

        var today = DateOnly.FromDateTime(DateTime.Today);
        var built = lines
            .GroupBy(line => SectionOf(line, IsShownNew(line), today))
            .OrderBy(static section => section.Key)
            .Select(section => (Kind: section.Key, Items: Order(section.Key, section)
                .Select(line => new BriefingOpenItemViewModel(line, section.Key == BriefingOpenItemSectionKind.Today))
                .ToList()))
            .ToList();

        if (reset)
            Sections.Clear();

        for (var index = Sections.Count - 1; index >= 0; index--)
        {
            if (!built.Any(section => section.Kind == Sections[index].Kind))
                Sections.RemoveAt(index);
        }

        for (var index = 0; index < built.Count; index++)
        {
            var (kind, items) = built[index];
            var existing = -1;
            for (var search = index; search < Sections.Count; search++)
            {
                if (Sections[search].Kind == kind)
                {
                    existing = search;
                    break;
                }
            }

            if (existing < 0)
            {
                var section = new BriefingOpenItemSectionViewModel(kind, group, _isOlderOpen);
                section.Update(items);
                Sections.Insert(index, section);
                continue;
            }

            if (existing != index)
                Sections.Move(existing, index);

            Sections[index].Update(items);
        }
    }

    // The open category is marked seen as soon as it shows, so its dot goes at once instead of after the reload.
    private bool HasNew(BriefingLineGroup group)
        => _snapshot.HasUnseen(group) && !(_isOpen && group == SelectedGroup);

    private bool IsShownNew(BriefingOpenLine line) => line.IsNew || _shownNewIds.Contains(line.Id);

    private static BriefingOpenItemSectionKind SectionOf(BriefingOpenLine line, bool isNew, DateOnly today)
    {
        var activity = DateOnly.FromDateTime(line.LastActivityUtc.ToLocalTime());
        switch (line.Group)
        {
            case BriefingLineGroup.GoodToKnow:
                return isNew || activity > today.AddDays(-7) ? BriefingOpenItemSectionKind.Recent : BriefingOpenItemSectionKind.Older;
            case BriefingLineGroup.Done:
                var closed = DateOnly.FromDateTime((line.ClosedUtc ?? line.LastActivityUtc).ToLocalTime());
                return isNew || closed > today.AddDays(-7) ? BriefingOpenItemSectionKind.Recent : BriefingOpenItemSectionKind.Older;
        }

        if (line.Due is not { } due)
            return isNew || activity >= today.AddDays(-14) ? BriefingOpenItemSectionKind.NoDate : BriefingOpenItemSectionKind.Older;

        if (line.IsOverdue || due < today)
            return isNew || due >= today.AddDays(-7) ? BriefingOpenItemSectionKind.Overdue : BriefingOpenItemSectionKind.Older;

        if (due == today)
            return BriefingOpenItemSectionKind.Today;

        return due <= today.AddDays(7) ? BriefingOpenItemSectionKind.ThisWeek : BriefingOpenItemSectionKind.Later;
    }

    private static IEnumerable<BriefingOpenLine> Order(BriefingOpenItemSectionKind kind, IEnumerable<BriefingOpenLine> lines)
    {
        var important = lines.OrderByDescending(static line => line.Important);
        return kind switch
        {
            BriefingOpenItemSectionKind.Overdue => important.ThenByDescending(static line => line.Due),
            BriefingOpenItemSectionKind.ThisWeek or BriefingOpenItemSectionKind.Later => important.ThenBy(static line => line.Due),
            _ => important.ThenByDescending(static line => line.Group == BriefingLineGroup.Done ? line.ClosedUtc ?? line.LastActivityUtc : line.LastActivityUtc),
        };
    }

    private static string CategoryName(string label, bool hasNew)
        => hasNew ? string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_CategoryHasNew, label) : label;

    /// <summary>Opens or closes the Older section; the other sections have no toggle.</summary>
    [RelayCommand]
    private void ToggleSection(BriefingOpenItemSectionViewModel? section)
    {
        if (section is not { IsCollapsible: true })
            return;

        section.IsExpanded = !section.IsExpanded;
        _isOlderOpen = section.IsExpanded;
    }

    /// <summary>The Done button: Done for an open line, Open again in the Done category. Offers Undo.</summary>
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

        await ShowUndoAsync(new List<string> { item.Id }, done, done ? Translator.BriefingOpenItems_MarkedDone : Translator.BriefingOpenItems_Reopened).ConfigureAwait(false);
    }

    /// <summary>Closes every line of a section; one Undo opens them all again.</summary>
    [RelayCommand]
    private async Task MarkSectionDoneAsync(BriefingOpenItemSectionViewModel? section)
    {
        if (section is not { CanMarkAllDone: true })
            return;

        var ids = section.AllItems.Where(static item => item.IsOpen).Select(static item => item.Id).ToList();
        if (ids.Count == 0)
            return;

        var closed = new List<string>(ids.Count);
        try
        {
            foreach (var id in ids)
            {
                await _service.SetLineDoneAsync(id, true).ConfigureAwait(false);
                closed.Add(id);
            }
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception).ConfigureAwait(false);
            if (closed.Count == 0)
                return;
        }

        var message = closed.Count == 1
            ? Translator.BriefingOpenItems_MarkedDone
            : string.Format(CultureInfo.CurrentCulture, Translator.BriefingOpenItems_MarkedAllDone, closed.Count);
        await ShowUndoAsync(closed, true, message).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        var undo = _undo;
        _undo = null;
        _undoCancellation?.Cancel();
        await _dispatcher.ExecuteOnUIThread(() => IsUndoVisible = false).ConfigureAwait(false);
        if (undo is not { } last)
            return;

        foreach (var lineId in last.LineIds)
            await _service.SetLineDoneAsync(lineId, !last.Done).ConfigureAwait(false);
    }

    private async Task ShowUndoAsync(IReadOnlyList<string> lineIds, bool done, string message)
    {
        _undoCancellation?.Cancel();
        var cancellation = _undoCancellation = new CancellationTokenSource();
        _undo = (lineIds, done);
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
                case BriefingLineActionKind.CopyCode when item.Line.Source is MailFlowOneTimeCode code:
                    await CopyAsync(code.Code, Translator.DailyBriefing_CodeCopied).ConfigureAwait(false);
                    break;
                case BriefingLineActionKind.Pay or BriefingLineActionKind.Track or BriefingLineActionKind.CheckIn:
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

    /// <summary>
    /// The event of the item's calendarEvent action, with its own title, times and place. A start at midnight with no end
    /// is a whole day.
    /// </summary>
    private async Task AddToCalendarAsync(BriefingOpenItemViewModel item)
    {
        if (item.Line.Source is not MailFlowCalendarEvent calendarEvent)
        {
            await OpenMailAsync(item).ConfigureAwait(false);
            return;
        }

        var mail = await ActionMailAsync(item).ConfigureAwait(false);
        if (mail is null)
            return;

        var isAllDay = calendarEvent.End is null && calendarEvent.Start.TimeOfDay == TimeSpan.Zero;
        var end = isAllDay ? calendarEvent.Start.AddDays(1) : calendarEvent.End;
        await _dispatcher.ExecuteOnUIThread(() => CloseRequested?.Invoke(this, EventArgs.Empty)).ConfigureAwait(false);
        await _connectedItems.CreateEventFromMailAsync(
            mail, calendarEvent.Start, end, isAllDay, calendarEvent.Title, calendarEvent.Location).ConfigureAwait(false);
    }

    private Task ShowErrorAsync(Exception exception)
        => _dispatcher.ExecuteOnUIThread(() => _dialogService.InfoBarMessage(
            Translator.GeneralTitle_Error,
            $"{Translator.BriefingOpenItems_ActionFailed} {exception.Message}",
            InfoBarMessageType.Error));

    public void Dispose()
    {
        _undoCancellation?.Cancel();
        _codeExpiry?.Cancel();
        if (_isRegistered)
        {
            _messenger.UnregisterAll(this);
            _isRegistered = false;
        }
    }
}
