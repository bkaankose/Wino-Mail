#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Serilog;
using Wino.Core.Domain.Entities.Intelligence;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Intelligence.Keys;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.SemanticIndexing;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Content;
using Wino.Mail.Contracts.Flow;
using Wino.Mail.Contracts.Intelligence;
using Wino.Services.ContentProcessing;
using Wino.Services.Interfaces;

namespace Wino.Services.Briefing;

/// <summary>
/// The mail flow on the device (docs/mail-intelligence.md, "Mail flow"). Mail of the accounts set up for Wino Intelligence
/// is sent to the server once, one mail per request: new mail first, then the older mail from the setup's start date,
/// oldest to newest. The checked result gives the mail's labels, priority and note, and the operations on the briefing
/// items the device keeps. <see cref="MailFlowActionMap"/> turns an item's action type into its category and button.
/// </summary>
public sealed class BriefingOpenItemsService : IBriefingOpenItemsService, IMailFlowProcessor, IStartupInitializer, IDisposable
{
    private const int MaxFailures = 3;
    private const int SeeDaysAfterDate = 3;
    private const int SeeDaysWithoutDate = 14;
    private const int DoneDays = 14;
    private const int BatchSize = MailFlowBatchLimits.MaxMails;
    private const int MaxFollowUpMails = 20;
    private const int MaxFollowUpMailsPerItem = 5;
    private const int MaxSenderChainMails = 8;
    private static readonly TimeSpan OfflineWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan QuotaWait = TimeSpan.FromHours(1);
    private static readonly TimeSpan FailureWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleWait = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DefaultCodeValidity = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan DeleteCheckDelay = TimeSpan.FromSeconds(20);
    private const char Field = '\u001f';
    private const char Entry = '\u001e';

    private static readonly ILogger Logger = Log.ForContext<BriefingOpenItemsService>();
    private static readonly MailContentProfile ContentProfile = MailContentProfile.Default;

    private readonly MailIntelligenceStore _store;
    private readonly IDatabaseService _database;
    private readonly IAccountService _accounts;
    private readonly IMailService _mails;
    private readonly IMimeFileService _mimeFiles;
    private readonly IIntelligenceMessageContextResolver _resolver;
    private readonly MailFlowClient _client;
    private readonly IIntelligenceResultKeyStore _resultKeys;
    private readonly ITranslationService _translation;
    private readonly IBrandIndicatorService _senderCheck;
    private readonly IMessenger _messenger;
    private readonly IServiceProvider _services;
    private readonly IWinoAccountIntelligenceSnapshotService? _entitlement;
    private readonly IPlatformCapabilities? _capabilities;
    private readonly MailContentProcessor _contentProcessor = new();

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly CancellationTokenSource _lifetime = new();

    private readonly Dictionary<string, BriefingLineRow> _lines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<BriefingLineHistoryRow>> _history = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BriefingMailRow> _mailRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BriefingQueueRow> _queue = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _state = new(StringComparer.Ordinal);
    private readonly HashSet<string> _requested = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, MailFlowBackfillProgress> _progress = new();

    private bool _loaded;
    private Task? _worker;
    private DateTime _quotaUntilUtc;

    public BriefingOpenItemsService(
        MailIntelligenceStore store,
        IDatabaseService database,
        IAccountService accounts,
        IMailService mails,
        IMimeFileService mimeFiles,
        IIntelligenceMessageContextResolver resolver,
        MailFlowClient client,
        IIntelligenceResultKeyStore resultKeys,
        ITranslationService translation,
        IBrandIndicatorService senderCheck,
        IMessenger messenger,
        IServiceProvider services,
        IWinoAccountIntelligenceSnapshotService? entitlement = null,
        IPlatformCapabilities? capabilities = null)
    {
        _store = store;
        _database = database;
        _accounts = accounts;
        _mails = mails;
        _mimeFiles = mimeFiles;
        _resolver = resolver;
        _client = client;
        _resultKeys = resultKeys;
        _translation = translation;
        _senderCheck = senderCheck;
        _messenger = messenger;
        _services = services;
        _entitlement = entitlement;
        _capabilities = capabilities;
    }

    /// <summary>The panel shows the items while the hidden switch is on; the mail flow runs either way.</summary>
    public bool IsEnabled => BriefingOpenItemsSwitch.IsOn;

    private bool IsProcessing => _capabilities?.IntelligenceAccountSetup == true;

    public Task InitializeAsync()
    {
        if (!IsProcessing)
            return Task.CompletedTask;

        _messenger.Register<MailAddedMessage>(this, static (recipient, message) =>
            ((BriefingOpenItemsService)recipient).MailsAdded([message.AddedMail], message.Source));
        _messenger.Register<BulkMailAddedMessage>(this, static (recipient, message) =>
            ((BriefingOpenItemsService)recipient).MailsAdded(message.AddedMails, message.Source));
        _messenger.Register<MailRemovedMessage>(this, static (recipient, message) =>
            ((BriefingOpenItemsService)recipient).MailsRemoved([message.RemovedMail]));
        _messenger.Register<BulkMailRemovedMessage>(this, static (recipient, message) =>
            ((BriefingOpenItemsService)recipient).MailsRemoved(message.RemovedMails));
        _messenger.Register<AccountRemovedMessage>(this, static (recipient, message) =>
            _ = ((BriefingOpenItemsService)recipient).AccountRemovedAsync(message.Account.Id));
        _messenger.Register<IntelligenceMetadataChanged>(this, static (recipient, message) =>
        {
            if (message.Scope == IntelligenceMetadataChangeScope.MailboxReset)
                _ = ((BriefingOpenItemsService)recipient).ReloadAsync();
        });
        _messenger.Register<WinoIntelligenceEntitlementChanged>(this, static (recipient, _) =>
        {
            var service = (BriefingOpenItemsService)recipient;
            service._quotaUntilUtc = DateTime.MinValue;
            service.Wake();
        });

        _worker = Task.Run(RunAsync);
        return Task.CompletedTask;
    }

    // ---- setup ------------------------------------------------------------------------------------------------------

    public async Task SetupChangedAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var account = await _accounts.GetAccountAsync(accountId).ConfigureAwait(false);
        if (account?.Preferences?.IsIntelligenceSetUp != true)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
                var changes = new BriefingChanges();
                foreach (var row in _queue.Values.Where(row => row.LocalAccountId == accountId).ToList())
                {
                    _queue.Remove(row.Key);
                    changes.QueueDeletes.Add(row.Key);
                }

                if (_state.Remove(BriefingStateKeys.Backfill(accountId)))
                    changes.StateDeletes.Add(BriefingStateKeys.Backfill(accountId));

                await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
                RefreshProgress();
            }
            finally
            {
                _gate.Release();
            }
        }

        Wake();
    }

    public async Task<bool> RequestAsync(Guid accountId, Guid mailUniqueId, CancellationToken cancellationToken = default)
    {
        var account = await _accounts.GetAccountAsync(accountId).ConfigureAwait(false);
        if (!IsProcessing || account?.Preferences?.IsIntelligenceSetUp != true)
            return false;

        var mail = await _mails.GetSingleMailItemAsync(mailUniqueId).ConfigureAwait(false);
        if (mail is null || mail.FileId == Guid.Empty)
            return false;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var key = BriefingMailRow.BuildKey(accountId, mail.FileId);
            if (_mailRows.ContainsKey(key))
                return true;

            if (!_queue.TryGetValue(key, out var row))
            {
                row = new BriefingQueueRow
                {
                    Key = key,
                    LocalAccountId = accountId,
                    MailUniqueId = mail.UniqueId,
                    FileId = mail.FileId,
                    TimeUtc = ToUtc(mail.CreationDate),
                };
                _queue[key] = row;
                var changes = new BriefingChanges();
                changes.Queue.Add(row);
                await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
            }

            _requested.Add(key);
        }
        finally
        {
            _gate.Release();
        }

        Wake();
        return true;
    }

    public MailFlowBackfillProgress GetBackfillProgress(Guid accountId)
        => _progress.TryGetValue(accountId, out var progress) ? progress : default;

    // ---- panel ------------------------------------------------------------------------------------------------------

    public async Task<BriefingOpenItemsSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return BriefingOpenItemsSnapshot.Empty;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            await PersistAsync(ExpireLines(now), cancellationToken).ConfigureAwait(false);
            return BuildSnapshot(now);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetLineDoneAsync(string lineId, bool done, CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (!_lines.TryGetValue(lineId, out var line) || line.IsOpen != done)
                return;

            var now = DateTime.UtcNow;
            var changes = new BriefingChanges();
            line.IsOpen = !done;
            line.ClosedBy = done ? "me" : string.Empty;
            line.ClosedUtc = done ? now : null;
            line.IsNew = false;
            if (!done)
                line.LastActivityUtc = now;

            changes.Lines.Add(line);
            changes.History.Add(AddHistory(line, now, done ? "done" : "reopen", string.Empty, string.Empty));
            await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        NotifyChanged();
    }

    public async Task DismissCodeAsync(string mailKey, CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var changes = new BriefingChanges();
            SetState(changes, BriefingStateKeys.CodeDismissed(mailKey), "1");
            await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        NotifyChanged();
    }

    public async Task<Uri?> GetActionAddressAsync(string lineId, CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return null;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            return _lines.TryGetValue(lineId, out var line) ? WebAction(line) : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<List<BriefingMailAction>> GetMailActionsAsync(Guid localAccountId, Guid fileId, CancellationToken cancellationToken = default)
    {
        if (localAccountId == Guid.Empty || fileId == Guid.Empty)
            return [];

        // Without the account setup nothing was processed; reading would create the mail flow tables on a device that never used them.
        if (!IsProcessing && !_loaded)
            return [];

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (!_mailRows.TryGetValue(BriefingMailRow.BuildKey(localAccountId, fileId), out var mail) || mail.IsDeleted || mail.ActionsJson.Length == 0)
                return [];

            var links = ReadActionLinks(mail.ActionLinksJson);
            var actions = new List<BriefingMailAction>();
            foreach (var action in ReadActions(mail.ActionsJson))
            {
                (Uri? Address, string Site) found = (null, string.Empty);
                if (links is null)
                    found = LineLinkOf(mail, action);
                else if (links.TryGetValue(action.Id, out var link) && VerifiedAddressOf(mail, link) is { } stored)
                    found = (stored, link.Site);

                actions.Add(new BriefingMailAction(action, found.Address, found.Address is null ? string.Empty : found.Site));
            }

            return actions;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Mail processed before links were kept per mail: the link of the briefing line the action opened, with the line's
    /// own check. Must run under the gate.
    /// </summary>
    private (Uri? Address, string Site) LineLinkOf(BriefingMailRow mail, MailFlowAction action)
    {
        foreach (var line in _lines.Values)
        {
            if (line.ActionMailKey == mail.Key && ReadAction(line.ActionJson) is { } source && source.Id == action.Id && WebAction(line) is { } address)
                return (address, line.ActionSite);
        }

        return (null, string.Empty);
    }

    public async Task<MailCopy?> GetMailAsync(Guid localAccountId, Guid fileId, CancellationToken cancellationToken = default)
    {
        var rows = await _database.Connection.QueryAsync<MailIdProjection>(
            """
            SELECT m.UniqueId, f.SpecialFolderType
            FROM MailCopy m INNER JOIN MailItemFolder f ON f.Id = m.FolderId
            WHERE f.MailAccountId = ? AND m.FileId = ?
            """, localAccountId, fileId).ConfigureAwait(false);
        var best = rows.OrderBy(static row => row.SpecialFolderType is SpecialFolderType.Deleted or SpecialFolderType.Junk ? 1 : 0).FirstOrDefault();
        return best is null ? null : await _mails.GetSingleMailItemAsync(best.UniqueId).ConfigureAwait(false);
    }

    public async Task MarkGroupSeenAsync(BriefingLineGroup group, CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var changes = new BriefingChanges();
            foreach (var line in _lines.Values.Where(line => line.IsNew && GroupOf(line) == group))
            {
                line.IsNew = false;
                changes.Lines.Add(line);
            }

            if (changes.Lines.Count == 0)
                return;

            await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        NotifyChanged();
    }

    public async Task<bool> HasUnseenAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return false;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            await PersistAsync(ExpireLines(now), cancellationToken).ConfigureAwait(false);
            return BuildSnapshot(now).HasAnyUnseen;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static BriefingLineGroup? GroupOf(BriefingLineRow line)
    {
        if (TypeOf(line) is not { } type || MailFlowActionMap.GroupOf(type) is not { } openGroup)
            return null;

        return line.IsOpen ? openGroup : BriefingLineGroup.Done;
    }

    private BriefingOpenItemsSnapshot BuildSnapshot(DateTime now)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var lines = new List<BriefingOpenLine>();
        foreach (var line in _lines.Values)
        {
            if (!line.IsOpen && (line.ClosedBy == "deleted" || line.ClosedUtc is { } closed && now - closed > TimeSpan.FromDays(DoneDays)))
                continue;

            if (TypeOf(line) is not { } type || MailFlowActionMap.GroupOf(type) is not { } openGroup || ReadAction(line.ActionJson) is not { } source)
                continue;

            var group = line.IsOpen ? openGroup : BriefingLineGroup.Done;
            DateOnly? due = DateOnly.TryParseExact(line.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
            _mailRows.TryGetValue(line.OpeningMailKey, out var opening);
            var threadMails = MailsOfThread(line.ThreadKey, opening);
            var address = WebAction(line);
            var button = line.IsOpen ? MailFlowActionMap.ButtonOf(type, address is not null) : BriefingLineActionKind.None;
            lines.Add(new BriefingOpenLine(
                line.Id,
                type,
                source,
                group,
                line.Text,
                line.OpenedByName.Length > 0 ? line.OpenedByName : line.OpenedByAddress,
                line.OpenedByAddress,
                due,
                line.IsOpen && group != BriefingLineGroup.GoodToKnow && due is { } d && d < today,
                line.IsNew,
                line.Important,
                line.ClosedBy,
                line.ClosedUtc,
                line.LastActivityUtc,
                button,
                address is not null && MailFlowActionMap.OpensLink(button) ? line.ActionSite : string.Empty,
                opening?.LocalAccountId ?? Guid.Empty,
                opening?.FileId ?? Guid.Empty,
                ValuesOf(source),
                threadMails.Select(static mail => new BriefingLineMail(
                    mail.LocalAccountId,
                    mail.FileId,
                    mail.Outgoing ? string.Empty : (mail.FromName.Length > 0 ? mail.FromName : mail.FromAddress),
                    mail.TimeUtc,
                    mail.Note,
                    mail.Outgoing)).ToList()));
        }

        var ordered = lines
            .OrderBy(static line => line.Group)
            .ThenByDescending(line => line.Group == BriefingLineGroup.Done ? line.ClosedUtc ?? line.LastActivityUtc : DateTime.MinValue)
            .ThenByDescending(static line => line.IsOverdue)
            .ThenBy(static line => line.Due ?? DateOnly.MaxValue)
            .ThenByDescending(static line => line.Important)
            .ThenByDescending(static line => line.LastActivityUtc)
            .ToList();
        return new BriefingOpenItemsSnapshot(ordered, CodeCard(now));
    }

    private static List<BriefingCopyValue> ValuesOf(MailFlowAction action)
    {
        var values = new List<BriefingCopyValue>(1);
        switch (action)
        {
            case MailFlowShipment shipment:
                values.Add(new BriefingCopyValue(BriefingCopyValueKind.TrackingNumber, shipment.TrackingNumber));
                break;
            case MailFlowOrder { OrderNumber: { Length: > 0 } number }:
                values.Add(new BriefingCopyValue(BriefingCopyValueKind.OrderNumber, number));
                break;
            case MailFlowBooking { Reference: { Length: > 0 } reference }:
                values.Add(new BriefingCopyValue(BriefingCopyValueKind.BookingReference, reference));
                break;
        }

        return values;
    }

    /// <summary>The newest one-time code of an incoming mail that is still valid and was not dismissed.</summary>
    private BriefingCodeCard? CodeCard(DateTime now)
    {
        BriefingCodeCard? best = null;
        foreach (var mail in _mailRows.Values)
        {
            if (mail.Outgoing || mail.IsDeleted || mail.ActionsJson.Length == 0 || now < mail.TimeUtc.AddMinutes(-5)
                || _state.ContainsKey(BriefingStateKeys.CodeDismissed(mail.Key)))
            {
                continue;
            }

            foreach (var code in ReadActions(mail.ActionsJson).OfType<MailFlowOneTimeCode>())
            {
                var validUntil = mail.TimeUtc + (code.ExpiresInMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : DefaultCodeValidity);
                if (validUntil <= now || best is not null && best.ValidUntilUtc >= validUntil)
                    continue;

                best = new BriefingCodeCard(mail.Key, code.Code, mail.FromName.Length > 0 ? mail.FromName : mail.FromAddress, validUntil);
            }
        }

        return best;
    }

    /// <summary>The https address of the item's link, shown only when the sender passed its check.</summary>
    private Uri? WebAction(BriefingLineRow line)
    {
        if (line.ActionUrl.Length == 0
            || !Uri.TryCreate(line.ActionUrl, UriKind.Absolute, out var address)
            || address.Scheme != Uri.UriSchemeHttps
            || !_mailRows.TryGetValue(line.ActionMailKey, out var mail)
            || !mail.SenderVerified)
        {
            return null;
        }

        return address;
    }

    private List<BriefingMailRow> MailsOfThread(string threadKey, BriefingMailRow? opening)
    {
        var mails = threadKey.Length == 0
            ? []
            : _mailRows.Values.Where(mail => !mail.IsDeleted && mail.ThreadId == threadKey).OrderBy(static mail => mail.TimeUtc).ToList();
        if (mails.Count == 0 && opening is { IsDeleted: false })
            mails.Add(opening);

        return mails;
    }

    // ---- queue ------------------------------------------------------------------------------------------------------

    /// <summary>Only mail the server delivered counts; a copy the app made itself arrives again from the server.</summary>
    private void MailsAdded(IEnumerable<MailCopy> mails, EntityUpdateSource source)
    {
        if (source != EntityUpdateSource.Server)
            return;

        var added = mails.Where(static mail => mail is { IsDraft: false } && mail.FileId != Guid.Empty).ToList();
        if (added.Count == 0)
            return;

        _ = EnqueueAsync(added);
    }

    /// <summary>New mail of a set-up account in a folder of its setup goes in front of the older mail.</summary>
    private async Task EnqueueAsync(IReadOnlyList<MailCopy> mails)
    {
        try
        {
            var candidates = new List<BriefingQueueRow>();
            var accounts = new Dictionary<Guid, MailAccount?>();
            foreach (var mail in mails)
            {
                var folder = mail.AssignedFolder;
                var accountId = mail.AssignedAccount?.Id ?? folder?.MailAccountId ?? Guid.Empty;
                if (folder is null || accountId == Guid.Empty || string.IsNullOrWhiteSpace(folder.RemoteFolderId))
                    continue;

                if (!accounts.TryGetValue(accountId, out var account))
                    accounts[accountId] = account = await _accounts.GetAccountAsync(accountId).ConfigureAwait(false);

                if (account?.Preferences is not { IsIntelligenceSetUp: true } preferences
                    || !preferences.IntelligenceFolderChoices.ContainsKey(folder.RemoteFolderId))
                {
                    continue;
                }

                candidates.Add(new BriefingQueueRow
                {
                    Key = BriefingMailRow.BuildKey(accountId, mail.FileId),
                    LocalAccountId = accountId,
                    MailUniqueId = mail.UniqueId,
                    FileId = mail.FileId,
                    TimeUtc = ToUtc(mail.CreationDate),
                });
            }

            if (candidates.Count == 0)
                return;

            await _gate.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            try
            {
                await EnsureLoadedAsync(_lifetime.Token).ConfigureAwait(false);
                var changes = new BriefingChanges();
                foreach (var row in candidates)
                {
                    if (_mailRows.ContainsKey(row.Key))
                        continue;

                    if (_queue.TryGetValue(row.Key, out var queued))
                    {
                        if (!queued.IsBackfill)
                            continue;

                        queued.IsBackfill = false;
                        changes.Queue.Add(queued);
                        continue;
                    }

                    _queue[row.Key] = row;
                    changes.Queue.Add(row);
                }

                await PersistAsync(changes, _lifetime.Token).ConfigureAwait(false);
                RefreshProgress();
            }
            finally
            {
                _gate.Release();
            }

            Wake();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.Warning(exception, "Queuing new mail for the mail flow failed.");
        }
    }

    private void MailsRemoved(IEnumerable<MailCopy> mails)
    {
        var removed = mails
            .Where(static mail => mail is not null && mail.FileId != Guid.Empty)
            .Select(static mail => (AccountId: mail.AssignedAccount?.Id ?? mail.AssignedFolder?.MailAccountId ?? Guid.Empty, mail.FileId))
            .Where(static mail => mail.AccountId != Guid.Empty)
            .Distinct()
            .ToList();
        if (removed.Count > 0)
            _ = CheckRemovedAsync(removed);
    }

    /// <summary>
    /// A move removes one copy and adds another with the same file, so a removed mail counts as deleted only when, after a
    /// short wait, no copy of it is left outside Deleted and Junk.
    /// </summary>
    private async Task CheckRemovedAsync(IReadOnlyList<(Guid AccountId, Guid FileId)> removed)
    {
        try
        {
            await Task.Delay(DeleteCheckDelay, _lifetime.Token).ConfigureAwait(false);
            var gone = new List<string>();
            foreach (var (accountId, fileId) in removed)
            {
                var copies = await _database.Connection.QueryAsync<MailIdProjection>(
                    """
                    SELECT m.UniqueId, f.SpecialFolderType
                    FROM MailCopy m INNER JOIN MailItemFolder f ON f.Id = m.FolderId
                    WHERE f.MailAccountId = ? AND m.FileId = ?
                    """, accountId, fileId).ConfigureAwait(false);
                if (!copies.Any(static copy => copy.SpecialFolderType is not (SpecialFolderType.Deleted or SpecialFolderType.Junk)))
                    gone.Add(BriefingMailRow.BuildKey(accountId, fileId));
            }

            if (gone.Count == 0)
                return;

            var changed = false;
            await _gate.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            try
            {
                await EnsureLoadedAsync(_lifetime.Token).ConfigureAwait(false);
                var changes = new BriefingChanges();
                var now = DateTime.UtcNow;
                foreach (var key in gone)
                {
                    if (_queue.Remove(key))
                        changes.QueueDeletes.Add(key);

                    if (!_mailRows.TryGetValue(key, out var mail) || mail.IsDeleted)
                        continue;

                    mail.IsDeleted = true;
                    changes.Mails.Add(mail);
                    changed = true;
                }

                // An item whose every mail is deleted is closed: its opening mail and the mails that changed it.
                foreach (var line in _lines.Values.Where(static line => line.IsOpen).ToList())
                {
                    var keys = (_history.TryGetValue(line.Id, out var history) ? history.Select(static change => change.MailKey) : [])
                        .Append(line.OpeningMailKey)
                        .Where(static key => key.Length > 0)
                        .Distinct(StringComparer.Ordinal)
                        .ToList();
                    if (keys.Count == 0 || !keys.Any(gone.Contains) || keys.Any(key => _mailRows.TryGetValue(key, out var mail) && !mail.IsDeleted))
                        continue;

                    line.IsOpen = false;
                    line.ClosedBy = "deleted";
                    line.ClosedUtc = now;
                    changes.Lines.Add(line);
                    changes.History.Add(AddHistory(line, now, "close", string.Empty, string.Empty));
                }

                await PersistAsync(changes, _lifetime.Token).ConfigureAwait(false);
                RefreshProgress();
            }
            finally
            {
                _gate.Release();
            }

            if (changed)
                NotifyChanged();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.Warning(exception, "Checking removed mail for the mail flow failed.");
        }
    }

    private async Task AccountRemovedAsync(Guid accountId)
    {
        try
        {
            await _gate.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            try
            {
                await _store.DeleteBriefingAccountAsync(accountId, _lifetime.Token).ConfigureAwait(false);
                _loaded = false;
            }
            finally
            {
                _gate.Release();
            }

            Logger.Information("Mail flow data of a removed account deleted");
            NotifyChanged();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.Warning(exception, "Deleting the mail flow data of a removed account failed.");
        }
    }

    private async Task ReloadAsync()
    {
        try
        {
            await _gate.WaitAsync(_lifetime.Token).ConfigureAwait(false);
            _loaded = false;
            _gate.Release();
            NotifyChanged();
            Wake();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Wake() => _wake.Release();

    private async Task RunAsync()
    {
        var token = _lifetime.Token;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            Logger.Information("Mail flow started");
            while (!token.IsCancellationRequested)
            {
                TimeSpan wait;
                try
                {
                    wait = await StepAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    Logger.Warning(exception, "A mail flow step failed.");
                    wait = FailureWait;
                }

                if (wait > TimeSpan.Zero)
                    await _wake.WaitAsync(wait, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>One batch of one account's queued mails; returns how long to wait before the next step.</summary>
    private async Task<TimeSpan> StepAsync(CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow < _quotaUntilUtc)
            return _quotaUntilUtc - DateTime.UtcNow;

        if (!await CanSubmitAsync(cancellationToken).ConfigureAwait(false))
            return IdleWait;

        var eligible = await GetEligibleAccountsAsync().ConfigureAwait(false);
        await BackfillAsync(eligible, cancellationToken).ConfigureAwait(false);

        List<BriefingQueueRow> picked;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var ordered = _queue.Values
                .Where(row => eligible.ContainsKey(row.LocalAccountId))
                .OrderByDescending(row => _requested.Contains(row.Key))
                .ThenBy(static row => row.IsBackfill)
                .ThenBy(static row => row.TimeUtc)
                .ThenBy(static row => row.Key, StringComparer.Ordinal)
                .ToList();
            picked = ordered.Count == 0
                ? []
                : ordered.Where(row => row.LocalAccountId == ordered[0].LocalAccountId).Take(BatchSize).ToList();
        }
        finally
        {
            _gate.Release();
        }

        if (picked.Count == 0)
            return IdleWait;

        if (!NetworkInterface.GetIsNetworkAvailable())
            return OfflineWait;

        return await RunBatchAsync(picked, eligible[picked[0].LocalAccountId], eligible.Values.ToList(), cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> CanSubmitAsync(CancellationToken cancellationToken)
    {
        if (_entitlement is null)
            return false;

        var entitlement = _entitlement.CurrentEntitlement;
        if (!entitlement.CanConsumeQuota || entitlement.WinoAccountId is not { } winoAccountId)
            return false;

        var snapshot = await _entitlement.GetCachedAsync(winoAccountId, cancellationToken).ConfigureAwait(false);
        return snapshot is null ||
               snapshot.Consent is { } consent &&
               consent.Status == ConsentStatuses.Active &&
               consent.AcceptedPolicyVersion == consent.CurrentPolicyVersion;
    }

    private async Task<Dictionary<Guid, MailAccount>> GetEligibleAccountsAsync()
    {
        var result = new Dictionary<Guid, MailAccount>();
        foreach (var account in await _accounts.GetAccountsAsync().ConfigureAwait(false))
        {
            if (account.Preferences?.IsIntelligenceSetUp == true)
                result[account.Id] = account;
        }

        return result;
    }

    /// <summary>Queues once per start date the account's older mail in the folders of its setup, from the start date on.</summary>
    private async Task BackfillAsync(Dictionary<Guid, MailAccount> eligible, CancellationToken cancellationToken)
    {
        List<(MailAccount Account, DateTime Start)> pending;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            pending = [];
            foreach (var account in eligible.Values)
            {
                if (account.Preferences.IntelligenceStartDateUtc is not { } start)
                    continue;

                var mark = start.ToString("O", CultureInfo.InvariantCulture);
                if (!_state.TryGetValue(BriefingStateKeys.Backfill(account.Id), out var stored) || !stored.StartsWith(mark + "|", StringComparison.Ordinal))
                    pending.Add((account, start));
            }
        }
        finally
        {
            _gate.Release();
        }

        foreach (var (account, start) in pending)
        {
            var folderIds = account.Preferences.IntelligenceFolderChoices.Keys.ToList();
            var rows = new List<BackfillProjection>();
            foreach (var batch in SqliteVariableLimit.Batch(folderIds, fixedParameters: 2))
            {
                rows.AddRange(await _database.Connection.QueryAsync<BackfillProjection>(
                    $"""
                    SELECT m.UniqueId, m.FileId, m.CreationDate
                    FROM MailCopy m INNER JOIN MailItemFolder f ON f.Id = m.FolderId
                    WHERE f.MailAccountId = ? AND m.IsDraft = 0 AND m.CreationDate >= ?
                      AND f.RemoteFolderId IN ({string.Join(", ", batch.Select(static _ => "?"))})
                    """, [account.Id, start, .. batch]).ConfigureAwait(false));
            }

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var changes = new BriefingChanges();
                foreach (var row in rows.Where(static row => row.FileId != Guid.Empty).DistinctBy(static row => row.FileId))
                {
                    var key = BriefingMailRow.BuildKey(account.Id, row.FileId);
                    if (_mailRows.ContainsKey(key) || _queue.ContainsKey(key))
                        continue;

                    var queued = new BriefingQueueRow
                    {
                        Key = key,
                        LocalAccountId = account.Id,
                        MailUniqueId = row.UniqueId,
                        FileId = row.FileId,
                        TimeUtc = ToUtc(row.CreationDate),
                        IsBackfill = true,
                    };
                    _queue[key] = queued;
                    changes.Queue.Add(queued);
                }

                var total = _queue.Values.Count(row => row.LocalAccountId == account.Id && row.IsBackfill);
                SetState(changes, BriefingStateKeys.Backfill(account.Id), $"{start.ToString("O", CultureInfo.InvariantCulture)}|{total}");
                await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
                RefreshProgress();
                Logger.Information("Mail flow queued {Count} older mails of an account", changes.Queue.Count);
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    /// <summary>
    /// Sends one batch: the mails are read, grouped into chains (<see cref="BuildChains"/>) and sent in one request; each
    /// result is saved and shown as it arrives. Then, once, the mails that should have seen an item this batch opened are
    /// sent again (<see cref="FollowUpsOf"/>).
    /// </summary>
    private async Task<TimeSpan> RunBatchAsync(List<BriefingQueueRow> picked, MailAccount account, IReadOnlyList<MailAccount> accounts, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var own = await GetOwnAddressesAsync(accounts).ConfigureAwait(false);
        var mails = new List<FlowMail>(picked.Count);
        foreach (var queued in picked)
        {
            if (await PrepareMailAsync(queued, account, own, cancellationToken).ConfigureAwait(false) is { } mail)
                mails.Add(mail);
        }

        if (mails.Count == 0)
            return TimeSpan.Zero;

        Guid winoUserId;
        Guid mailboxId;
        try
        {
            var winoAccount = await _database.Connection.Table<WinoAccount>().FirstOrDefaultAsync().ConfigureAwait(false)
                ?? throw new InvalidOperationException("A Wino account is required for the mail flow.");
            winoUserId = winoAccount.Id;
            mailboxId = await GetMailboxIdAsync(account.Id, winoUserId, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return IdleWait;
        }

        var run = new BatchRun();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            await PersistAsync(ExpireLines(DateTime.UtcNow), cancellationToken).ConfigureAwait(false);
            mails.RemoveAll(mail => !_queue.ContainsKey(mail.Row.Key));
            BuildChains(mails, own);
            foreach (var mail in mails)
                mail.Input = BuildInput(mail, []);
        }
        finally
        {
            _gate.Release();
        }

        mails = mails.OrderBy(static mail => mail.Chain).ThenBy(static mail => mail.Row.TimeUtc).ToList();
        var wait = await SendAsync(account.Id, winoUserId, mailboxId, mails, run, followUp: false, cancellationToken).ConfigureAwait(false);
        var unfinished = run.Failed + run.NotProcessed;
        var chains = mails.Select(static mail => mail.Chain).Distinct().Count();
        var longest = mails.GroupBy(static mail => mail.Chain).Max(static group => group.Count());

        var resent = 0;
        if (wait == TimeSpan.Zero && run.Opened.Count > 0)
        {
            List<FollowUp> followUps;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                followUps = FollowUpsOf(run.Opened, mails);
            }
            finally
            {
                _gate.Release();
            }

            var ready = new List<FlowMail>(followUps.Count);
            foreach (var followUp in followUps)
            {
                var queued = new BriefingQueueRow
                {
                    Key = followUp.Row.Key,
                    LocalAccountId = followUp.Row.LocalAccountId,
                    MailUniqueId = followUp.Row.MailUniqueId,
                    FileId = followUp.Row.FileId,
                    TimeUtc = followUp.Row.TimeUtc,
                };
                if (await PrepareMailAsync(queued, account, own, cancellationToken).ConfigureAwait(false) is not { Folder.Briefing: true } mail)
                    continue;

                mail.Chain = followUp.Chain;
                mail.FollowUpItems = followUp.Items;
                ready.Add(mail);
            }

            if (ready.Count > 0)
            {
                await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    foreach (var mail in ready)
                        mail.Input = BuildInput(mail, mail.FollowUpItems ?? []);
                }
                finally
                {
                    _gate.Release();
                }

                var threads = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var mail in ready)
                {
                    if (!threads.TryGetValue(mail.Row.ThreadId, out var thread))
                        threads[mail.Row.ThreadId] = thread = threads.Count;
                    mail.Thread = thread;
                }

                ready = ready.OrderBy(static mail => mail.Chain).ThenBy(static mail => mail.Row.TimeUtc).ToList();
                resent = ready.Count;
                wait = await SendAsync(account.Id, winoUserId, mailboxId, ready, run, followUp: true, cancellationToken).ConfigureAwait(false);
            }
        }

        // Mails the server failed or skipped are sent again after a wait, so a busy provider does not use up their tries at once.
        if (wait == TimeSpan.Zero && unfinished > 0)
            wait = FailureWait;

        Logger.Information(
            "Mail flow batch: {Mails} mails, {Chains} chains (longest {Longest}), done {Done}, not processed {NotProcessed}, failed {Failed}, rejected {Rejected}, resent {Resent} (changed {FollowUpChanges}), opened {Opened}, {Elapsed} ms",
            mails.Count, chains, longest, run.Done, run.NotProcessed, run.Failed, run.Rejected, resent, run.FollowUpChanges, run.Opened.Count,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return wait;
    }

    /// <summary>Reads one queued mail for the flow. Null when it is gone, in no folder of the setup, or could not be read.</summary>
    private async Task<FlowMail?> PrepareMailAsync(BriefingQueueRow queued, MailAccount account, HashSet<string> own, CancellationToken cancellationToken)
    {
        var candidate = await _resolver.FindCandidateByFileAsync(account.Id, queued.FileId, cancellationToken).ConfigureAwait(false);
        var mail = candidate is null ? null : await GetMailAsync(account.Id, queued.FileId, cancellationToken).ConfigureAwait(false);
        if (candidate is null || mail is null)
        {
            await DropAsync(queued, "gone", cancellationToken).ConfigureAwait(false);
            return null;
        }

        var choices = account.Preferences.IntelligenceFolderChoices;
        var folder = new MailFlowFolder(
            candidate.RemoteFolderIds.Any(id => choices.TryGetValue(id, out var flags) && flags.SmartLabels),
            candidate.RemoteFolderIds.Any(id => choices.TryGetValue(id, out var flags) && flags.Briefing));
        if (!folder.Labels && !folder.Briefing)
        {
            await DropAsync(queued, "folder", cancellationToken).ConfigureAwait(false);
            return null;
        }

        MimeMessage message;
        SemanticMailContent body;
        try
        {
            message = await ReadMimeAsync(mail, account.Id, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The message could not be read.");
            body = await _resolver.GetContentAsync(account.Id, candidate, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Logger.Debug(exception, "Reading a mail for the mail flow failed.");
            await FailAsync(queued, "read", cancellationToken).ConfigureAwait(false);
            return null;
        }

        var content = MailFlowMailReader.Read(message);
        var from = body.From.Count > 0 ? body.From : [new MailAddress(candidate.Sender, candidate.SenderName)];
        var prepared = _contentProcessor.Prepare(from, candidate.Subject, body.Body, ContentProfile);
        var outgoing = candidate.IsOutgoing || own.Contains(content.From.Address);
        var verified = !outgoing && await _senderCheck.IsSenderAuthenticatedAsync(account.Id, queued.FileId, content.From.Address, cancellationToken).ConfigureAwait(false);
        var timeUtc = ToUtc(candidate.ReceivedAt);
        var row = new BriefingMailRow
        {
            Key = queued.Key,
            LocalAccountId = account.Id,
            MailUniqueId = mail.UniqueId,
            FileId = queued.FileId,
            RemoteMessageId = candidate.RemoteMessageId,
            ThreadId = $"{account.Id:N}:{(string.IsNullOrWhiteSpace(candidate.ThreadId) ? queued.FileId.ToString("N") : candidate.ThreadId)}",
            FromName = content.From.Name,
            FromAddress = content.From.Address,
            Recipients = JoinPeople(content.To.Concat(content.Cc)),
            TimeUtc = timeUtc,
            Outgoing = outgoing,
            SenderVerified = verified,
        };

        return new FlowMail(
            row,
            content,
            folder,
            prepared.ContentHash,
            new MailFlowMail(
                candidate.RemoteMessageId,
                prepared.ContentHash,
                prepared.Subject,
                outgoing ? string.Empty : prepared.From,
                prepared.Body,
                new DateTimeOffset(timeUtc, TimeSpan.Zero),
                outgoing,
                body.ToRecipients.Any(address => string.Equals(address, account.Address, StringComparison.OrdinalIgnoreCase)),
                candidate.HasLaterOutgoingReply,
                candidate.ProviderImportance,
                outgoing ? Recipients(content.To) : null),
            !outgoing && IsAutomatic(message, content.From.Address));
    }

    /// <summary>
    /// Groups the batch into chains: mails of one conversation, and mails with the same counterpart (the sender of a received
    /// mail, the recipients of a sent one). An automatic sender (list or bulk headers, a no-reply address), or a sender of
    /// more than <see cref="MaxSenderChainMails"/> mails in the batch that the user did not write to, links its mails only
    /// by conversation unless an open item came from it, so one bulk sender does not make one long chain. Must run under
    /// the gate.
    /// </summary>
    private void BuildChains(List<FlowMail> mails, HashSet<string> own)
    {
        var parent = Enumerable.Range(0, mails.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        void Union(int a, int b) => parent[Find(a)] = Find(b);

        var withItems = _lines.Values
            .Where(static line => line.IsOpen)
            .SelectMany(PeopleOf)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var written = mails.Where(static mail => mail.Row.Outgoing)
            .SelectMany(static mail => CounterpartsOf(mail.Row))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bulk = mails.Where(static mail => !mail.Row.Outgoing)
            .SelectMany(static mail => CounterpartsOf(mail.Row))
            .GroupBy(static person => person, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > MaxSenderChainMails && !written.Contains(group.Key))
            .Select(static group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byThread = new Dictionary<string, int>(StringComparer.Ordinal);
        var byPerson = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < mails.Count; i++)
        {
            var mail = mails[i];
            if (byThread.TryGetValue(mail.Row.ThreadId, out var other))
                Union(i, other);
            else
                byThread[mail.Row.ThreadId] = i;

            foreach (var person in CounterpartsOf(mail.Row).Where(person => !own.Contains(person)))
            {
                if ((mail.Automatic || bulk.Contains(person)) && !withItems.Contains(person))
                    continue;

                if (byPerson.TryGetValue(person, out other))
                    Union(i, other);
                else
                    byPerson[person] = i;
            }
        }

        var chains = new Dictionary<int, int>();
        var threads = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < mails.Count; i++)
        {
            var root = Find(i);
            if (!chains.TryGetValue(root, out var chain))
                chains[root] = chain = chains.Count;
            if (!threads.TryGetValue(mails[i].Row.ThreadId, out var thread))
                threads[mails[i].Row.ThreadId] = thread = threads.Count;

            mails[i].Chain = chain;
            mails[i].Thread = thread;
        }
    }

    /// <summary>
    /// The mails to send once more after a batch: for each item the batch opened, the newer mails already processed that are
    /// related to it (same conversation or the same people) but were not in its chain, so they never saw it. At most
    /// <see cref="MaxFollowUpMailsPerItem"/> per item and <see cref="MaxFollowUpMails"/> in all. Must run under the gate.
    /// </summary>
    private List<FollowUp> FollowUpsOf(IReadOnlyList<string> openedLineIds, IReadOnlyList<FlowMail> batch)
    {
        var chainOf = batch.ToDictionary(static mail => mail.Row.Key, static mail => mail.Chain, StringComparer.Ordinal);
        var targets = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var lineId in openedLineIds)
        {
            if (!_lines.TryGetValue(lineId, out var line) || !line.IsOpen || !_mailRows.TryGetValue(line.OpeningMailKey, out var opening))
                continue;

            var people = PeopleOf(line).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var chain = chainOf.GetValueOrDefault(opening.Key, -1);
            var related = _mailRows.Values
                .Where(mail => !mail.IsDeleted && mail.Key != opening.Key && mail.LocalAccountId == opening.LocalAccountId && mail.TimeUtc > opening.TimeUtc
                               && (mail.ThreadId == line.ThreadKey || CounterpartsOf(mail).Any(people.Contains))
                               && !(chainOf.TryGetValue(mail.Key, out var other) && other == chain))
                .OrderBy(static mail => mail.TimeUtc)
                .Take(MaxFollowUpMailsPerItem);
            foreach (var mail in related)
            {
                if (!targets.TryGetValue(mail.Key, out var items))
                {
                    if (targets.Count >= MaxFollowUpMails)
                        continue;
                    targets[mail.Key] = items = [];
                }

                items.Add(line.Id);
            }
        }

        // Mails that name the same item run in one chain, oldest first.
        var chainOfItem = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<FollowUp>(targets.Count);
        foreach (var (key, items) in targets)
        {
            var row = _mailRows[key];
            var chain = items.Select(item => chainOfItem.TryGetValue(item, out var known) ? known : -1).FirstOrDefault(static c => c >= 0, -1);
            if (chain < 0)
                chain = chainOfItem.Count == 0 ? 0 : chainOfItem.Values.Max() + 1;
            foreach (var item in items)
                chainOfItem.TryAdd(item, chain);

            result.Add(new FollowUp(row, chain, items));
        }

        return result;
    }

    /// <summary>The mail's input: its open items (the given ones first) and the notes of its thread. Must run under the gate.</summary>
    private MailFlowInput BuildInput(FlowMail mail, IReadOnlyList<string> first)
    {
        var items = new List<MailFlowOpenItem>();
        if (mail.Folder.Briefing)
        {
            items.AddRange(first.Where(_lines.ContainsKey).Select(id => ItemOf(_lines[id])));
            items.AddRange(RelatedItems(mail.Row, mail.Content).Where(item => !first.Contains(item.Id)));
        }

        return new MailFlowInput(
            mail.Mail,
            mail.Folder,
            mail.Content.Links.Select(static link => new MailFlowLink(link.Number, link.Text, link.Site)).ToList(),
            ThreadNotes(mail.Row),
            items.Take(MailFlowLimits.MaxOpenItems).ToList(),
            _translation.CurrentLanguageModel?.Code ?? "en-US",
            IanaTimeZone());
    }

    private async Task<TimeSpan> SendAsync(Guid accountId, Guid winoUserId, Guid mailboxId, List<FlowMail> mails, BatchRun run, bool followUp, CancellationToken cancellationToken)
    {
        var inputs = mails.Select(static mail => new MailFlowBatchMailInput(
            mail.Input ?? throw new InvalidOperationException("A batch mail has no input."), mail.Chain, mail.Thread)).ToList();
        var answered = new HashSet<int>();
        var quota = false;
        MailFlowBatchOutcome outcome;
        try
        {
            outcome = await _client.SendBatchAsync(winoUserId, mailboxId, inputs, async (result, token) =>
            {
                answered.Add(result.Index);
                var mail = mails[result.Index];
                switch (result.Status)
                {
                    case MailFlowBatchStatuses.Done:
                        await SaveAsync(accountId, mail, result, run, followUp, token).ConfigureAwait(false);
                        break;
                    case MailFlowBatchStatuses.NotProcessed:
                        run.NotProcessed++;
                        quota |= result.ErrorCode == ApiErrorCodes.AiQuotaExceeded;
                        break;
                    default:
                        run.Failed++;
                        if (!followUp)
                            await FailAsync(new BriefingQueueRow { Key = mail.Row.Key }, result.ErrorCode ?? "failed", token).ConfigureAwait(false);
                        break;
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (WinoAccountApiException exception) when (exception.ErrorCode == ApiErrorCodes.AiQuotaExceeded)
        {
            _quotaUntilUtc = DateTime.UtcNow + QuotaWait;
            Logger.Information("Mail flow waits: the Intelligence allowance is used up");
            return QuotaWait;
        }
        catch (WinoAccountApiException exception) when (exception.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return exception.RetryAfter is { } retry && retry > TimeSpan.Zero ? retry : TimeSpan.FromSeconds(30);
        }
        catch (HttpRequestException)
        {
            return OfflineWait;
        }
        catch (IntelligenceResultKeyLostException lost)
        {
            Logger.Warning("Mail flow: the result key is not usable on this device");
            await _resultKeys.DeleteAsync(lost.KeyId).ConfigureAwait(false);
            await FailRestAsync().ConfigureAwait(false);
            return FailureWait;
        }
        catch (Exception exception)
        {
            var code = exception is WinoAccountApiException api ? api.ErrorCode : exception.GetType().Name;
            Logger.Warning("Mail flow batch request failed: {ErrorCode}", code);
            await FailRestAsync().ConfigureAwait(false);
            return FailureWait;
        }

        if (quota)
        {
            _quotaUntilUtc = DateTime.UtcNow + QuotaWait;
            Logger.Information("Mail flow waits: the Intelligence allowance ran out during a batch");
            return QuotaWait;
        }

        switch (outcome.End)
        {
            case MailFlowBatchEnd.Done:
                return TimeSpan.Zero;
            case MailFlowBatchEnd.Truncated:
                Logger.Warning("Mail flow batch ended early after {Results} of {Mails} results", outcome.Results, mails.Count);
                return FailureWait;
            default:
                Logger.Warning("Mail flow batch stopped ({End}, {ErrorCode}) after {Results} of {Mails} results", outcome.End, outcome.ErrorCode ?? "-", outcome.Results, mails.Count);
                await FailRestAsync().ConfigureAwait(false);
                return FailureWait;
        }

        async Task FailRestAsync()
        {
            if (followUp)
                return;

            for (var i = 0; i < mails.Count; i++)
            {
                if (!answered.Contains(i))
                    await FailAsync(new BriefingQueueRow { Key = mails[i].Row.Key }, "batch", cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Saves one mail's checked result at once: its labels, priority and note, the mail row, and its item operations. A
    /// mail sent again after a batch changes only the items it was sent for.
    /// </summary>
    private async Task SaveAsync(Guid accountId, FlowMail mail, MailFlowBatchMailResult answer, BatchRun run, bool followUp, CancellationToken cancellationToken)
    {
        if (answer.Checked is not { } checkedResult)
            return;

        if (checkedResult.DroppedCodes.Count > 0)
            Logger.Warning("Mail flow answer: {Count} parts dropped ({Codes})", checkedResult.DroppedCodes.Count, string.Join(",", checkedResult.DroppedCodes));

        if (followUp)
        {
            if (checkedResult.Result is not { } again)
                return;

            var targets = (mail.FollowUpItems ?? []).ToHashSet(StringComparer.Ordinal);
            var only = again with
            {
                Items = again.Items.Where(op => op is MailFlowUpdateItemOperation update && targets.Contains(update.ItemId)
                                                || op is MailFlowCloseItemOperation close && targets.Contains(close.ItemId)).ToList(),
            };
            run.Done++;
            if (only.Items.Count == 0)
                return;

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await PersistAsync(ApplyItems(mail.Row, mail.Content, only, answer.ChainItemIds, answer.OpenedItemIds, null), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }

            run.FollowUpChanges += only.Items.Count;
            NotifyChanged();
            return;
        }

        // The server charged the mail, so a rejected answer is not sent again: the mail is kept as processed without results.
        if (checkedResult.Result is not { } result)
        {
            Logger.Warning("Mail flow answer rejected: {Code}", checkedResult.RejectCode);
            run.Rejected++;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var changes = new BriefingChanges();
                StoreMail(mail.Row, changes);
                _queue.Remove(mail.Row.Key);
                _requested.Remove(mail.Row.Key);
                changes.QueueDeletes.Add(mail.Row.Key);
                await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
                RefreshProgress();
            }
            finally
            {
                _gate.Release();
            }

            SendBackfillProgress(accountId);
            return;
        }

        run.Done++;
        await StoreArtifactsAsync(accountId, mail.Mail.RemoteMessageId, mail.ContentHash, mail.Folder, result, cancellationToken).ConfigureAwait(false);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PersistAsync(Apply(mail.Row, mail.Content, result, answer.ChainItemIds, answer.OpenedItemIds, run.Opened), cancellationToken).ConfigureAwait(false);
            RefreshProgress();
        }
        finally
        {
            _gate.Release();
        }

        SendBackfillProgress(accountId);
        _messenger.Send(new IntelligenceMetadataChanged(
            accountId, new HashSet<string>(StringComparer.Ordinal) { mail.Mail.RemoteMessageId }, IntelligenceMetadataChangeScope.Messages));
        NotifyChanged();
    }

    /// <summary>List, bulk or automatic headers, or a no-reply address: the sender is a machine.</summary>
    private static bool IsAutomatic(MimeMessage message, string address)
    {
        var submitted = message.Headers[HeaderId.AutoSubmitted];
        if (!string.IsNullOrWhiteSpace(submitted) && !submitted.Trim().StartsWith("no", StringComparison.OrdinalIgnoreCase))
            return true;

        if (message.Headers.Contains(HeaderId.ListId) || message.Headers.Contains(HeaderId.ListUnsubscribe))
            return true;

        var precedence = message.Headers[HeaderId.Precedence]?.Trim();
        if (precedence is not null && (precedence.Equals("bulk", StringComparison.OrdinalIgnoreCase)
                                       || precedence.Equals("list", StringComparison.OrdinalIgnoreCase)
                                       || precedence.Equals("junk", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var local = address.Split('@')[0].Replace(".", string.Empty, StringComparison.Ordinal).Replace("_", "-", StringComparison.Ordinal);
        return local.Contains("noreply", StringComparison.OrdinalIgnoreCase)
               || local.Contains("no-reply", StringComparison.OrdinalIgnoreCase)
               || local.Contains("donotreply", StringComparison.OrdinalIgnoreCase)
               || local.Contains("do-not-reply", StringComparison.OrdinalIgnoreCase)
               || local.Contains("notification", StringComparison.OrdinalIgnoreCase)
               || local.Contains("mailer-daemon", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The other side of a mail: the sender of a received mail, the recipients of a sent one.</summary>
    private static IEnumerable<string> CounterpartsOf(BriefingMailRow mail)
        => mail.Outgoing
            ? ParsePeople(mail.Recipients).Select(static person => person.Address)
            : mail.FromAddress.Length > 0 ? [mail.FromAddress] : [];

    /// <summary>
    /// Labels (for a folder with smart labels), priority and the note go where the mail list and the reader read them.
    /// The result has no briefing decision, so the day pages do not list the mail.
    /// </summary>
    private async Task StoreArtifactsAsync(Guid accountId, string remoteMessageId, string contentHash, MailFlowFolder folder, MailFlowResult result, CancellationToken cancellationToken)
    {
        var key = new MailArtifactKey(remoteMessageId, contentHash);
        var desired = new Dictionary<string, string>(StringComparer.Ordinal) { [remoteMessageId] = contentHash };
        var now = DateTime.UtcNow;
        var labels = folder.Labels ? result.Labels.Select(static label => WireId(label, MailFlowJsonContext.Default.MailSmartLabel)).ToArray() : [];
        await _store.ImportClassificationPageAsync(
            accountId,
            [new ClassificationArtifact(key, labels, WireId(result.Priority, MailFlowJsonContext.Default.MailPriority), [], false, now)],
            [],
            desired,
            cancellationToken).ConfigureAwait(false);

        if (result.Note is { Length: > 0 } note)
        {
            await _store.ImportEnrichmentPageAsync(
                accountId,
                [new EnrichmentArtifact(key, note, string.Empty, [], now)],
                [],
                desired,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<Guid> GetMailboxIdAsync(Guid localAccountId, Guid winoAccountId, CancellationToken cancellationToken)
    {
        var access = await _store.GetAccessAsync(localAccountId, cancellationToken).ConfigureAwait(false);
        if (access is { MailboxId: var stored } && stored != Guid.Empty)
            return stored;

        await _store.SaveAccessAsync(localAccountId, winoAccountId, localAccountId, true, true, cancellationToken).ConfigureAwait(false);
        return localAccountId;
    }

    private async Task<MimeMessage?> ReadMimeAsync(MailCopy mail, Guid accountId, CancellationToken cancellationToken)
    {
        if (!await _mimeFiles.IsMimeExistAsync(accountId, mail.FileId).ConfigureAwait(false))
        {
            var synchronization = _services.GetService<ISynchronizationManager>();
            if (synchronization is null)
                return null;

            var downloaded = await synchronization.TryDownloadMimeAsync(mail, accountId, MimeDownloadPriority.Backfill, cancellationToken).ConfigureAwait(false);
            if (downloaded is not (MimeDownloadResult.Downloaded or MimeDownloadResult.AlreadyPresent))
                return null;
        }

        var information = await _mimeFiles.GetMimeMessageInformationAsync(mail.FileId, accountId, cancellationToken).ConfigureAwait(false);
        return information?.MimeMessage;
    }

    private async Task<HashSet<string>> GetOwnAddressesAsync(IReadOnlyList<MailAccount> accounts)
    {
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in accounts)
        {
            if (!string.IsNullOrWhiteSpace(account.Address))
                own.Add(account.Address.Trim());

            foreach (var alias in await _accounts.GetAccountAliasesAsync(account.Id).ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(alias.AliasAddress))
                    own.Add(alias.AliasAddress.Trim());
            }
        }

        return own;
    }

    private async Task<TimeSpan> FailAsync(BriefingQueueRow queued, string reason, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var changes = new BriefingChanges();
            if (!_queue.TryGetValue(queued.Key, out var row))
                return TimeSpan.Zero;

            row.Failures++;
            if (row.Failures >= MaxFailures)
            {
                _queue.Remove(row.Key);
                _requested.Remove(row.Key);
                changes.QueueDeletes.Add(row.Key);
                Logger.Information("Mail flow skipped a mail after {Failures} failures ({Reason})", row.Failures, reason);
            }
            else
            {
                changes.Queue.Add(row);
            }

            await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
            RefreshProgress();
        }
        finally
        {
            _gate.Release();
        }

        return FailureWait;
    }

    private async Task DropAsync(BriefingQueueRow queued, string reason, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _requested.Remove(queued.Key);
            if (_queue.Remove(queued.Key))
            {
                var changes = new BriefingChanges();
                changes.QueueDeletes.Add(queued.Key);
                await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
                RefreshProgress();
                Logger.Debug("Mail flow dropped a queued mail ({Reason})", reason);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---- state ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The open items the mail may touch, at most <see cref="MailFlowLimits.MaxOpenItems"/> of its account: the items of
    /// its thread first, then those opened with the same people, then the most recently active.
    /// </summary>
    private List<MailFlowOpenItem> RelatedItems(BriefingMailRow mail, MailFlowMailContent content)
    {
        var people = (mail.Outgoing ? content.To.Concat(content.Cc) : [content.From])
            .Select(static person => person.Address)
            .Where(static address => address.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var prefix = $"{mail.LocalAccountId:N}|";
        return _lines.Values
            .Where(line => line.IsOpen && line.OpeningMailKey.StartsWith(prefix, StringComparison.Ordinal) && TypeOf(line) is not null)
            .OrderByDescending(line => line.ThreadKey == mail.ThreadId)
            .ThenByDescending(line => PeopleOf(line).Any(people.Contains))
            .ThenByDescending(static line => line.LastActivityUtc)
            .Take(MailFlowLimits.MaxOpenItems)
            .Select(ItemOf)
            .ToList();
    }

    private static MailFlowOpenItem ItemOf(BriefingLineRow line)
        => new(
            line.Id,
            TypeOf(line) ?? MailFlowActionType.Task,
            Cut(line.Text, MailFlowLimits.MaxItemTextChars),
            DateOnly.TryParseExact(line.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var due) ? due : null);

    private IEnumerable<string> PeopleOf(BriefingLineRow line)
    {
        if (!_mailRows.TryGetValue(line.OpeningMailKey, out var opening))
            return line.OpenedByAddress.Length > 0 ? [line.OpenedByAddress] : [];

        return opening.Outgoing ? ParsePeople(opening.Recipients).Select(static person => person.Address) : [opening.FromAddress];
    }

    private List<MailFlowThreadNote> ThreadNotes(BriefingMailRow mail)
        => _mailRows.Values
            .Where(other => other.ThreadId == mail.ThreadId && other.Key != mail.Key && other.TimeUtc <= mail.TimeUtc && other.Note.Length > 0)
            .OrderBy(static other => other.TimeUtc)
            .TakeLast(MailFlowLimits.MaxThreadNotes)
            .Select(static other => new MailFlowThreadNote(new DateTimeOffset(other.TimeUtc, TimeSpan.Zero), other.Outgoing, Cut(other.Note, MailFlowLimits.MaxNoteChars)))
            .ToList();

    private static List<string> Recipients(IReadOnlyList<(string Name, string Address)> to)
        => to.Take(MailFlowLimits.MaxRecipients)
            .Select(static person => Cut(person.Name.Length > 0 ? $"{person.Name} <{person.Address}>" : person.Address, MailFlowLimits.MaxRecipientChars))
            .ToList();

    /// <summary>Applies a checked result: the mail with its note and actions, then each item operation in order.</summary>
    private BriefingChanges Apply(
        BriefingMailRow mail, MailFlowMailContent content, MailFlowResult result, IReadOnlySet<string> sentItemIds,
        IReadOnlyDictionary<string, string> openedItemIds, List<string>? opened)
    {
        mail.Note = result.Note ?? string.Empty;
        mail.ActionsJson = result.Actions.Count == 0
            ? string.Empty
            : JsonSerializer.Serialize(result.Actions.ToList(), MailFlowJsonContext.Default.ListMailFlowAction);
        mail.ActionLinksJson = ActionLinksJsonOf(mail, content, result.Actions.ToList());
        var changes = ApplyItems(mail, content, result, sentItemIds, openedItemIds, opened);
        StoreMail(mail, changes);
        _queue.Remove(mail.Key);
        _requested.Remove(mail.Key);
        changes.QueueDeletes.Add(mail.Key);
        return changes;
    }

    /// <summary>
    /// Each item operation of a checked result, in order. An opened item takes the id the server gave it, so later mails of
    /// its chain name it; update and close name an item the mail was sent with or one its chain opened.
    /// </summary>
    private BriefingChanges ApplyItems(
        BriefingMailRow mail, MailFlowMailContent content, MailFlowResult result, IReadOnlySet<string> sentItemIds,
        IReadOnlyDictionary<string, string> openedItemIds, List<string>? opened)
    {
        var changes = new BriefingChanges();
        var actions = result.Actions.ToDictionary(static action => action.Id, StringComparer.Ordinal);
        var important = result.Priority is MailPriority.High or MailPriority.Urgent;
        foreach (var operation in result.Items)
        {
            switch (operation)
            {
                case MailFlowOpenItemOperation open when actions.TryGetValue(open.ActionId, out var action):
                    if (MailFlowActionMap.GroupOf(action.Type) is null)
                    {
                        Logger.Debug("Mail flow: an open of a {Type} action is not an item", MailFlowActionTypeIds.Get(action.Type));
                        break;
                    }

                    var id = openedItemIds.TryGetValue(open.ActionId, out var serverId) && !_lines.ContainsKey(serverId) ? serverId : Guid.NewGuid().ToString("N");
                    OpenItem(id, mail, content, action, open.Title, important, changes);
                    opened?.Add(id);
                    break;
                case MailFlowUpdateItemOperation update when _lines.TryGetValue(update.ItemId, out var line) && sentItemIds.Contains(update.ItemId):
                    if (update.Title is { } title)
                        line.Text = title;
                    if (update.DueDate is { } due)
                        line.Date = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    line.LastChangeMailUtc = mail.TimeUtc;
                    line.LastChangeName = mail.FromName;
                    line.LastChangeAddress = mail.FromAddress;
                    line.LastActivityUtc = mail.TimeUtc;
                    line.IsNew = true;
                    changes.Lines.Add(line);
                    changes.History.Add(AddHistory(line, mail.TimeUtc, "update", mail.Key, string.Empty));
                    break;
                case MailFlowCloseItemOperation close when _lines.TryGetValue(close.ItemId, out var line) && sentItemIds.Contains(close.ItemId):
                    line.IsOpen = false;
                    line.ClosedBy = "mail";
                    line.ClosedUtc = DateTime.UtcNow;
                    line.LastChangeMailUtc = mail.TimeUtc;
                    line.LastChangeName = mail.FromName;
                    line.LastChangeAddress = mail.FromAddress;
                    line.LastChangeQuote = close.Quote;
                    line.LastActivityUtc = mail.TimeUtc;
                    changes.Lines.Add(line);
                    changes.History.Add(AddHistory(line, mail.TimeUtc, "close", mail.Key, close.Quote));
                    break;
            }
        }

        return changes;
    }

    private void OpenItem(string id, BriefingMailRow mail, MailFlowMailContent content, MailFlowAction action, string title, bool important, BriefingChanges changes)
    {
        var line = new BriefingLineRow
        {
            Id = id,
            ThreadKey = mail.ThreadId,
            IsOpen = true,
            ActionType = MailFlowActionTypeIds.Get(action.Type),
            ActionJson = JsonSerializer.Serialize(action, MailFlowJsonContext.Default.MailFlowAction),
            Text = title,
            Date = DueOf(action)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            Important = important,
            OpenedUtc = mail.TimeUtc,
            OpenedBy = action.Quote,
            OpenedByName = mail.Outgoing ? FirstRecipient(content).Name : mail.FromName,
            OpenedByAddress = mail.Outgoing ? FirstRecipient(content).Address : mail.FromAddress,
            OpeningMailKey = mail.Key,
            LastActivityUtc = mail.TimeUtc,
            ActionMailKey = mail.Key,
            IsNew = true,
        };

        if (VerifiedLinkOf(mail, content, action) is { } link)
        {
            line.ActionUrl = link.Url;
            line.ActionSite = link.Site;
        }

        _lines[line.Id] = line;
        changes.Lines.Add(line);
        changes.History.Add(AddHistory(line, mail.TimeUtc, "open", mail.Key, action.Quote));
    }

    /// <summary>
    /// The link an action names, when it is https and the sender passed its check. The briefing line and the mail's own
    /// record both take it from here, so the briefing card and the reader offer the same link.
    /// </summary>
    private static BriefingActionLink? VerifiedLinkOf(BriefingMailRow mail, MailFlowMailContent content, MailFlowAction action)
        => action.Link > 0
           && mail.SenderVerified
           && content.Links.FirstOrDefault(link => link.Number == action.Link) is { } link
           && link.Address.Scheme == Uri.UriSchemeHttps
            ? new BriefingActionLink(link.Address.AbsoluteUri, MailFlowMailReader.SiteOf(link.Address))
            : null;

    private static string ActionLinksJsonOf(BriefingMailRow mail, MailFlowMailContent content, IReadOnlyList<MailFlowAction> actions)
    {
        var links = new Dictionary<string, BriefingActionLink>(StringComparer.Ordinal);
        foreach (var action in actions)
        {
            if (VerifiedLinkOf(mail, content, action) is { } link)
                links[action.Id] = link;
        }

        return links.Count == 0 ? string.Empty : JsonSerializer.Serialize(links, MailFlowJsonContext.Default.DictionaryStringBriefingActionLink);
    }

    private static Dictionary<string, BriefingActionLink>? ReadActionLinks(string? json)
    {
        if (json is null)
            return null;
        if (json.Length == 0)
            return [];

        try
        {
            return JsonSerializer.Deserialize(json, MailFlowJsonContext.Default.DictionaryStringBriefingActionLink) ?? [];
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>The stored link again checked against the rule it was stored by: https and a sender that passed its check.</summary>
    private static Uri? VerifiedAddressOf(BriefingMailRow mail, BriefingActionLink link)
        => mail.SenderVerified && Uri.TryCreate(link.Url, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps
            ? address
            : null;

    private static (string Name, string Address) FirstRecipient(MailFlowMailContent content)
        => content.To.Concat(content.Cc).FirstOrDefault();

    /// <summary>The date the action itself carries: a due date, or the day an event or a booking starts.</summary>
    private static DateOnly? DueOf(MailFlowAction action) => action switch
    {
        MailFlowReplyExpected reply => reply.DueDate,
        MailFlowWaitingForAnswer waiting => waiting.DueDate,
        MailFlowTask task => task.DueDate,
        MailFlowPaymentDue payment => payment.DueDate,
        MailFlowCalendarEvent calendarEvent => DateOnly.FromDateTime(calendarEvent.Start),
        MailFlowBooking { Start: { } start } => DateOnly.FromDateTime(start),
        _ => null,
    };

    private void StoreMail(BriefingMailRow mail, BriefingChanges changes)
    {
        _mailRows[mail.Key] = mail;
        changes.Mails.Add(mail);
    }

    private BriefingLineHistoryRow AddHistory(BriefingLineRow line, DateTime atUtc, string action, string mailKey, string quote)
    {
        var row = new BriefingLineHistoryRow { LineId = line.Id, AtUtc = atUtc, Action = action, MailKey = mailKey, Quote = quote, Text = line.Text };
        if (!_history.TryGetValue(line.Id, out var list))
            _history[line.Id] = list = [];

        list.Add(row);
        return row;
    }

    private void SetState(BriefingChanges changes, string key, string value)
    {
        _state[key] = value;
        changes.State.Add(new BriefingStateRow { Key = key, Value = value });
    }

    private void SendBackfillProgress(Guid accountId)
    {
        var progress = GetBackfillProgress(accountId);
        var snapshot = progress.Total > 0
            ? new MailIntelligenceJobSnapshot(accountId, MailIntelligenceJobStatus.Uploading, progress.Total, progress.Done, 0, 0)
            : MailIntelligenceJobSnapshot.Idle(accountId);
        _messenger.Send(new MailIntelligenceJobChanged(accountId, snapshot));
    }

    private void RefreshProgress()
    {
        _progress.Clear();
        var remaining = _queue.Values.Where(static row => row.IsBackfill).GroupBy(static row => row.LocalAccountId).ToDictionary(static group => group.Key, static group => group.Count());
        foreach (var (key, value) in _state)
        {
            if (!key.StartsWith("backfill:", StringComparison.Ordinal) || !Guid.TryParseExact(key["backfill:".Length..], "N", out var accountId))
                continue;

            var separator = value.LastIndexOf('|');
            if (separator < 0 || !int.TryParse(value.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var total) || total == 0)
                continue;

            var left = remaining.GetValueOrDefault(accountId);
            _progress[accountId] = left == 0 ? default : new MailFlowBackfillProgress(Math.Max(total - left, 0), total);
        }
    }

    /// <summary>
    /// Good to know items end on the device by time: some days after their date, or after two weeks without news when
    /// they have none. To do and Waiting items stay until a mail or the user closes them.
    /// </summary>
    private BriefingChanges ExpireLines(DateTime nowUtc)
    {
        var changes = new BriefingChanges();
        var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var line in _lines.Values.Where(static line => line.IsOpen).ToList())
        {
            if (TypeOf(line) is not { } type || MailFlowActionMap.GroupOf(type) != BriefingLineGroup.GoodToKnow)
                continue;

            var ended = DateOnly.TryParseExact(line.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? today > date.AddDays(SeeDaysAfterDate)
                : nowUtc - line.LastActivityUtc > TimeSpan.FromDays(SeeDaysWithoutDate);
            if (!ended)
                continue;

            line.IsOpen = false;
            line.ClosedBy = "time";
            line.ClosedUtc = nowUtc;
            changes.Lines.Add(line);
            changes.History.Add(AddHistory(line, nowUtc, "end", string.Empty, string.Empty));
        }

        return changes;
    }

    private async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_loaded)
            return;

        var content = await _store.GetBriefingContentAsync(cancellationToken).ConfigureAwait(false);
        _lines.Clear();
        _history.Clear();
        _mailRows.Clear();
        _queue.Clear();
        _state.Clear();
        foreach (var line in content.Lines)
            _lines[line.Id] = line;
        foreach (var change in content.History)
        {
            if (!_history.TryGetValue(change.LineId, out var list))
                _history[change.LineId] = list = [];
            list.Add(change);
        }

        foreach (var queued in content.Queue)
            _queue[queued.Key] = queued;
        foreach (var state in content.State)
            _state[state.Key] = state.Value;
        foreach (var mail in content.Mails)
            _mailRows[mail.Key] = mail;

        _loaded = true;
        RefreshProgress();
    }

    private async Task PersistAsync(BriefingChanges changes, CancellationToken cancellationToken)
    {
        if (changes.IsEmpty)
            return;

        await _store.WriteBriefingAsync(connection => Write(connection, changes), cancellationToken).ConfigureAwait(false);
    }

    private static void Write(SQLite.SQLiteConnection connection, BriefingChanges changes)
    {
        foreach (var line in changes.Lines.Distinct())
            connection.InsertOrReplace(line, typeof(BriefingLineRow));
        foreach (var change in changes.History)
            connection.Insert(change, typeof(BriefingLineHistoryRow));
        foreach (var mail in changes.Mails.Distinct())
            connection.InsertOrReplace(mail, typeof(BriefingMailRow));
        foreach (var queued in changes.Queue.Distinct())
            connection.InsertOrReplace(queued, typeof(BriefingQueueRow));
        foreach (var key in changes.QueueDeletes)
            connection.Execute("DELETE FROM BriefingQueue WHERE Key = ?", key);
        foreach (var state in changes.State)
            connection.InsertOrReplace(state, typeof(BriefingStateRow));
        foreach (var key in changes.StateDeletes)
            connection.Execute("DELETE FROM BriefingState WHERE Key = ?", key);
    }

    private void NotifyChanged()
    {
        _messenger.Send(new BriefingOpenItemsChanged());
        _messenger.Send(new DailyBriefingStateChanged());
    }

    private static MailFlowActionType? TypeOf(BriefingLineRow line)
        => MailFlowActionTypeIds.TryParse(line.ActionType, out var type) ? type : null;

    private static MailFlowAction? ReadAction(string json)
    {
        if (json.Length == 0)
            return null;

        try
        {
            return JsonSerializer.Deserialize(json, MailFlowJsonContext.Default.MailFlowAction);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static List<MailFlowAction> ReadActions(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, MailFlowJsonContext.Default.ListMailFlowAction) ?? [];
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>The enum value as the contract writes it, the form the classification rows keep.</summary>
    private static string WireId<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
        => JsonSerializer.Serialize(value, typeInfo).Trim('"');

    private static string JoinPeople(IEnumerable<(string Name, string Address)> people)
        => string.Join(Entry, people.Take(MailFlowLimits.MaxRecipients).Select(static person => $"{person.Name.Replace(Field, ' ').Replace(Entry, ' ')}{Field}{person.Address}"));

    private static List<(string Name, string Address)> ParsePeople(string value)
        => value.Split(Entry, StringSplitOptions.RemoveEmptyEntries)
            .Select(static entry => entry.Split(Field))
            .Where(static parts => parts.Length == 2 && parts[1].Length > 0)
            .Select(static parts => (parts[0], parts[1]))
            .ToList();

    private static string Cut(string? text, int max)
    {
        var value = text?.Trim() ?? string.Empty;
        return value.Length <= max ? value : string.Concat(value.AsSpan(0, max - 1), "\u2026");
    }

    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static string IanaTimeZone()
    {
        var local = TimeZoneInfo.Local;
        if (local.HasIanaId)
            return local.Id;

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, out var iana) ? iana : "UTC";
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _messenger.UnregisterAll(this);
        _lifetime.Dispose();
    }

    private sealed class BriefingChanges
    {
        public List<BriefingLineRow> Lines { get; } = [];
        public List<BriefingLineHistoryRow> History { get; } = [];
        public List<BriefingMailRow> Mails { get; } = [];
        public List<BriefingQueueRow> Queue { get; } = [];
        public List<string> QueueDeletes { get; } = [];
        public List<BriefingStateRow> State { get; } = [];
        public List<string> StateDeletes { get; } = [];

        public bool IsEmpty => Lines.Count == 0 && History.Count == 0 && Mails.Count == 0
                               && Queue.Count == 0 && QueueDeletes.Count == 0 && State.Count == 0 && StateDeletes.Count == 0;
    }

    /// <summary>One mail read for a batch.</summary>
    private sealed class FlowMail(BriefingMailRow row, MailFlowMailContent content, MailFlowFolder folder, string contentHash, MailFlowMail mail, bool automatic)
    {
        public BriefingMailRow Row { get; } = row;
        public MailFlowMailContent Content { get; } = content;
        public MailFlowFolder Folder { get; } = folder;
        public string ContentHash { get; } = contentHash;
        public MailFlowMail Mail { get; } = mail;
        public bool Automatic { get; } = automatic;
        public int Chain { get; set; }
        public int Thread { get; set; }
        public MailFlowInput? Input { get; set; }
        public List<string>? FollowUpItems { get; set; }
    }

    private sealed record FollowUp(BriefingMailRow Row, int Chain, List<string> Items);

    private sealed class BatchRun
    {
        public List<string> Opened { get; } = [];
        public int Done { get; set; }
        public int NotProcessed { get; set; }
        public int Failed { get; set; }
        public int Rejected { get; set; }
        public int FollowUpChanges { get; set; }
    }

    private sealed class MailIdProjection
    {
        public Guid UniqueId { get; set; }
        public SpecialFolderType SpecialFolderType { get; set; }
    }

    private sealed class BackfillProjection
    {
        public Guid UniqueId { get; set; }
        public Guid FileId { get; set; }
        public DateTime CreationDate { get; set; }
    }
}
