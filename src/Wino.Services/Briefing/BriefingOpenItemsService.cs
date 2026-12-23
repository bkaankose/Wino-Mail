#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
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
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Briefing;
using Wino.Mail.Contracts.Content;
using Wino.Mail.Contracts.Envelope;
using Wino.Mail.Contracts.Intelligence;
using Wino.Services.Interfaces;

namespace Wino.Services.Briefing;

/// <summary>
/// The open items briefing on the device (docs/mail-intelligence.md, "Open items briefing"). Inbox and Sent mail of the
/// accounts with automatic Intelligence is queued and sent to the server one mail at a time in send order; the server
/// returns what the mail changed and the device keeps subjects, lines, line history and a short note per mail. The device
/// state is the lab's TrackState (Wino Brain Lab 816551e): the subject shortlist (<see cref="BriefingTrackIndex"/>), the
/// mail store in time order, applying line changes and ending lines by time.
/// </summary>
public sealed class BriefingOpenItemsService : IBriefingOpenItemsService, IStartupInitializer, IDisposable
{
    private const int BackfillDays = 30;
    private const int MaxFailures = 3;
    private const int MaxNoteChars = 300;
    private const int SeeDaysAfterDate = 3;
    private const int SeeDaysWithoutDate = 14;
    private const int DoneDays = 14;
    private const double RelatedMinScore = 0.5;
    private static readonly TimeSpan RequestSpacing = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan OfflineWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan QuotaWait = TimeSpan.FromHours(1);
    private static readonly TimeSpan FailureWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CodeValidity = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan DeleteCheckDelay = TimeSpan.FromSeconds(20);
    private const char Field = '\u001f';
    private const char Entry = '\u001e';

    private static readonly ILogger Logger = Log.ForContext<BriefingOpenItemsService>();

    private readonly MailIntelligenceStore _store;
    private readonly IDatabaseService _database;
    private readonly IAccountService _accounts;
    private readonly IMailService _mails;
    private readonly IMimeFileService _mimeFiles;
    private readonly IWinoAccountApiClient _api;
    private readonly IIntelligenceResultKeyStore _resultKeys;
    private readonly IntelligenceTransportKeyProvider _transportKeys;
    private readonly ILocalIntelligenceService _localIntelligence;
    private readonly ITranslationService _translation;
    private readonly IBrandIndicatorService _senderCheck;
    private readonly IMessenger _messenger;
    private readonly IServiceProvider _services;
    private readonly IWinoAccountIntelligenceSnapshotService? _entitlement;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly BriefingTrackIndex _index = new();

    private readonly Dictionary<string, BriefingSubjectRow> _subjects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BriefingLineRow> _lines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<BriefingLineHistoryRow>> _history = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BriefingMailRow> _mailRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BriefingQueueRow> _queue = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _state = new(StringComparer.Ordinal);

    private bool _loaded;
    private Task? _worker;
    private DateTime _quotaUntilUtc;

    public BriefingOpenItemsService(
        MailIntelligenceStore store,
        IDatabaseService database,
        IAccountService accounts,
        IMailService mails,
        IMimeFileService mimeFiles,
        IWinoAccountApiClient api,
        IIntelligenceResultKeyStore resultKeys,
        IntelligenceTransportKeyProvider transportKeys,
        ILocalIntelligenceService localIntelligence,
        ITranslationService translation,
        IBrandIndicatorService senderCheck,
        IMessenger messenger,
        IServiceProvider services,
        IWinoAccountIntelligenceSnapshotService? entitlement = null)
    {
        _store = store;
        _database = database;
        _accounts = accounts;
        _mails = mails;
        _mimeFiles = mimeFiles;
        _api = api;
        _resultKeys = resultKeys;
        _transportKeys = transportKeys;
        _localIntelligence = localIntelligence;
        _translation = translation;
        _senderCheck = senderCheck;
        _messenger = messenger;
        _services = services;
        _entitlement = entitlement;
    }

    public bool IsEnabled => BriefingOpenItemsSwitch.IsOn;

    public Task InitializeAsync()
    {
        if (!IsEnabled)
            return Task.CompletedTask;

        _messenger.Register<MailAddedMessage>(this, static (recipient, message) =>
            ((BriefingOpenItemsService)recipient).MailsAdded([message.AddedMail]));
        _messenger.Register<BulkMailAddedMessage>(this, static (recipient, message) =>
            ((BriefingOpenItemsService)recipient).MailsAdded(message.AddedMails));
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
        _messenger.Register<IntelligenceVisibilityChanged>(this, static (recipient, _) =>
            ((BriefingOpenItemsService)recipient).Wake());

        _worker = Task.Run(RunAsync);
        return Task.CompletedTask;
    }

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
            line.ClosedBy = done ? (line.Turn == BriefingTurns.See ? "dismissed" : "me") : string.Empty;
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
            return _lines.TryGetValue(lineId, out var line) && WebAction(line) is { } address ? address : null;
        }
        finally
        {
            _gate.Release();
        }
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

    public async Task MarkSeenAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var changes = new BriefingChanges();
            foreach (var line in _lines.Values.Where(static line => line.IsNew))
            {
                line.IsNew = false;
                changes.Lines.Add(line);
            }

            await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
            if (changes.Lines.Count == 0)
                return;
        }
        finally
        {
            _gate.Release();
        }

        NotifyChanged();
    }

    public async Task<bool> HasNewToDoAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return false;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            return _lines.Values.Any(static line => line.IsOpen && line.IsNew && line.Turn == BriefingTurns.Me);
        }
        finally
        {
            _gate.Release();
        }
    }

    private BriefingOpenItemsSnapshot BuildSnapshot(DateTime now)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var lines = new List<BriefingOpenLine>();
        foreach (var line in _lines.Values)
        {
            if (!line.IsOpen && (line.ClosedBy == "deleted" || line.ClosedUtc is { } closed && now - closed > TimeSpan.FromDays(DoneDays)))
                continue;

            var group = !line.IsOpen
                ? BriefingLineGroup.Done
                : line.Turn switch
                {
                    BriefingTurns.Me => BriefingLineGroup.ToDo,
                    BriefingTurns.Them => BriefingLineGroup.Waiting,
                    _ => BriefingLineGroup.GoodToKnow,
                };
            DateOnly? due = DateOnly.TryParseExact(line.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
            var subjectMails = MailsOfSubject(line.SubjectId);
            _mailRows.TryGetValue(line.OpeningMailKey, out var opening);
            var values = subjectMails.SelectMany(static mail => ParseValues(mail.Values))
                .DistinctBy(static value => value.Value, StringComparer.Ordinal)
                .Select(static value => new BriefingCopyValue(value.Label, value.Value))
                .ToList();
            var code = opening is null ? null : ParseValues(opening.Values).FirstOrDefault(static value => value.Label is "code" or "signin").Value;
            var (action, site, actionMail) = ActionOf(line, opening, code);
            lines.Add(new BriefingOpenLine(
                line.Id,
                group,
                line.DisplayText.Length > 0 ? line.DisplayText : line.Text,
                line.OpenedByName.Length > 0 ? line.OpenedByName : line.OpenedByAddress,
                due,
                line.IsOpen && line.Turn != BriefingTurns.See && due is { } d && d < today,
                line.IsNew,
                line.Important,
                line.ClosedBy,
                line.ClosedUtc,
                line.LastActivityUtc,
                action,
                site,
                actionMail?.LocalAccountId ?? Guid.Empty,
                actionMail?.FileId ?? Guid.Empty,
                code,
                values,
                subjectMails.Select(static mail => new BriefingLineMail(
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

    private BriefingCodeCard? CodeCard(DateTime now)
    {
        var mail = _mailRows.Values
            .Where(mail => !mail.Outgoing && !mail.IsDeleted && now - mail.TimeUtc < CodeValidity && now >= mail.TimeUtc.AddMinutes(-5))
            .Where(mail => !_state.ContainsKey(BriefingStateKeys.CodeDismissed(mail.Key)))
            .Select(mail => (Mail: mail, Code: ParseValues(mail.Values).FirstOrDefault(static value => value.Label == "signin").Value))
            .Where(static entry => !string.IsNullOrEmpty(entry.Code))
            .OrderByDescending(static entry => entry.Mail.TimeUtc)
            .FirstOrDefault();
        return mail.Mail is null || mail.Code is null
            ? null
            : new BriefingCodeCard(mail.Mail.Key, mail.Code, mail.Mail.FromName.Length > 0 ? mail.Mail.FromName : mail.Mail.FromAddress, mail.Mail.TimeUtc + CodeValidity);
    }

    /// <summary>
    /// The one action of a line: copying its code, the web action of a verified sender over https, a reply to a person who
    /// asked me, or a calendar entry for a dated line.
    /// </summary>
    private (BriefingLineActionKind Kind, string Site, BriefingMailRow? Mail) ActionOf(BriefingLineRow line, BriefingMailRow? opening, string? code)
    {
        if (!line.IsOpen)
            return (BriefingLineActionKind.None, string.Empty, opening);

        if (code is not null)
            return (BriefingLineActionKind.CopyCode, string.Empty, opening);

        if (WebAction(line) is { } address)
        {
            var kind = line.ActionKind switch
            {
                "pay" => BriefingLineActionKind.Pay,
                "track" => BriefingLineActionKind.Track,
                "checkin" => BriefingLineActionKind.CheckIn,
                _ => BriefingLineActionKind.OpenLink,
            };
            return (kind, BriefingMailReader.SiteOf(address), opening);
        }

        if (line.Turn == BriefingTurns.Me && opening is { Outgoing: false, Automatic: false })
            return (BriefingLineActionKind.Reply, string.Empty, LatestIncoming(line.SubjectId) ?? opening);

        if (line.Date.Length > 0 && line.Turn != BriefingTurns.Them && opening is not null)
            return (BriefingLineActionKind.AddToCalendar, string.Empty, opening);

        return (BriefingLineActionKind.None, string.Empty, opening);
    }

    private Uri? WebAction(BriefingLineRow line)
    {
        if (line.ActionUrl.Length == 0
            || !Uri.TryCreate(line.ActionUrl, UriKind.Absolute, out var stored)
            || BriefingMailReader.Unwrap(stored) is not { } address
            || address.Scheme != Uri.UriSchemeHttps
            || !_mailRows.TryGetValue(line.ActionMailKey, out var mail)
            || !mail.SenderVerified)
        {
            return null;
        }

        return address;
    }

    private BriefingMailRow? LatestIncoming(string subjectId)
        => MailsOfSubject(subjectId).LastOrDefault(static mail => !mail.Outgoing && !mail.Automatic);

    private List<BriefingMailRow> MailsOfSubject(string subjectId)
        => _mailRows.Values
            .Where(mail => !mail.IsDeleted && SubjectIdsOf(mail).Contains(subjectId, StringComparer.Ordinal))
            .OrderBy(static mail => mail.TimeUtc)
            .ToList();

    // ---- queue ------------------------------------------------------------------------------------------------------

    private void MailsAdded(IEnumerable<MailCopy> mails)
    {
        var added = mails.Where(static mail => mail is { IsDraft: false } && mail.FileId != Guid.Empty).ToList();
        if (added.Count == 0)
            return;

        _ = EnqueueAsync(added);
    }

    private async Task EnqueueAsync(IReadOnlyList<MailCopy> mails)
    {
        try
        {
            var candidates = new List<BriefingQueueRow>();
            foreach (var mail in mails)
            {
                var folder = mail.AssignedFolder;
                var accountId = mail.AssignedAccount?.Id ?? folder?.MailAccountId ?? Guid.Empty;
                if (folder is null || accountId == Guid.Empty || folder.SpecialFolderType is not (SpecialFolderType.Inbox or SpecialFolderType.Sent))
                    continue;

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
                    if (_mailRows.ContainsKey(row.Key) || _queue.ContainsKey(row.Key)
                        || !_state.ContainsKey(BriefingStateKeys.Backfill(row.LocalAccountId)))
                    {
                        continue;
                    }

                    _queue[row.Key] = row;
                    changes.Queue.Add(row);
                }

                await PersistAsync(changes, _lifetime.Token).ConfigureAwait(false);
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
            Logger.Warning(exception, "Queuing new mail for the open items briefing failed.");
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

                // A line whose every mail is deleted is closed: its opening mail and the mails that changed it.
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
                    changes.History.Add(AddHistory(line, now, BriefingLineActions.Close, string.Empty, string.Empty));
                }

                await PersistAsync(changes, _lifetime.Token).ConfigureAwait(false);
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
            Logger.Warning(exception, "Checking removed mail for the open items briefing failed.");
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

            Logger.Information("Open items briefing data of a removed account deleted");
            NotifyChanged();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.Warning(exception, "Deleting the open items briefing data of a removed account failed.");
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
            Logger.Information("Open items briefing started");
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
                    Logger.Warning(exception, "An open items briefing step failed.");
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

    /// <summary>One mail at a time; returns how long to wait before the next step.</summary>
    private async Task<TimeSpan> StepAsync(CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow < _quotaUntilUtc)
            return _quotaUntilUtc - DateTime.UtcNow;

        if (!await CanSubmitAsync(cancellationToken).ConfigureAwait(false))
            return TimeSpan.FromMinutes(10);

        var eligible = await GetEligibleAccountsAsync(cancellationToken).ConfigureAwait(false);
        await BackfillAsync(eligible, cancellationToken).ConfigureAwait(false);

        BriefingQueueRow? next;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            next = _queue.Values
                .Where(row => eligible.ContainsKey(row.LocalAccountId))
                .OrderBy(static row => row.TimeUtc)
                .ThenBy(static row => row.Key, StringComparer.Ordinal)
                .FirstOrDefault();
        }
        finally
        {
            _gate.Release();
        }

        if (next is null)
            return TimeSpan.FromMinutes(10);

        if (!NetworkInterface.GetIsNetworkAvailable())
            return OfflineWait;

        var outcome = await ProcessAsync(next, eligible[next.LocalAccountId], eligible.Values.ToList(), cancellationToken).ConfigureAwait(false);
        return outcome;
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

    private async Task<Dictionary<Guid, MailAccount>> GetEligibleAccountsAsync(CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, MailAccount>();
        foreach (var account in await _accounts.GetAccountsAsync().ConfigureAwait(false))
        {
            if (await _localIntelligence.ShouldAutomaticallyProcessAsync(account.Id, cancellationToken).ConfigureAwait(false))
                result[account.Id] = account;
        }

        return result;
    }

    /// <summary>The first time an account takes part, its Inbox and Sent mail of the last 30 days is queued.</summary>
    private async Task BackfillAsync(Dictionary<Guid, MailAccount> eligible, CancellationToken cancellationToken)
    {
        List<Guid> pending;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            pending = eligible.Keys.Where(id => !_state.ContainsKey(BriefingStateKeys.Backfill(id))).ToList();
        }
        finally
        {
            _gate.Release();
        }

        foreach (var accountId in pending)
        {
            var since = DateTime.UtcNow.AddDays(-BackfillDays);
            var rows = await _database.Connection.QueryAsync<BackfillProjection>(
                """
                SELECT m.UniqueId, m.FileId, m.CreationDate
                FROM MailCopy m INNER JOIN MailItemFolder f ON f.Id = m.FolderId
                WHERE f.MailAccountId = ? AND m.IsDraft = 0 AND f.SpecialFolderType IN (?, ?) AND m.CreationDate >= ?
                """, accountId, (int)SpecialFolderType.Inbox, (int)SpecialFolderType.Sent, since).ConfigureAwait(false);

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var changes = new BriefingChanges();
                foreach (var row in rows.Where(static row => row.FileId != Guid.Empty))
                {
                    var key = BriefingMailRow.BuildKey(accountId, row.FileId);
                    if (_mailRows.ContainsKey(key) || _queue.ContainsKey(key))
                        continue;

                    var queued = new BriefingQueueRow
                    {
                        Key = key,
                        LocalAccountId = accountId,
                        MailUniqueId = row.UniqueId,
                        FileId = row.FileId,
                        TimeUtc = ToUtc(row.CreationDate),
                    };
                    _queue[key] = queued;
                    changes.Queue.Add(queued);
                }

                SetState(changes, BriefingStateKeys.Backfill(accountId), DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
                Logger.Information("Open items briefing queued {Count} mails of the last {Days} days for an account", changes.Queue.Count, BackfillDays);
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private async Task<TimeSpan> ProcessAsync(BriefingQueueRow queued, MailAccount account, IReadOnlyList<MailAccount> accounts, CancellationToken cancellationToken)
    {
        var mail = await GetMailAsync(queued.LocalAccountId, queued.FileId, cancellationToken).ConfigureAwait(false);
        if (mail is null)
        {
            await DropAsync(queued, cancellationToken).ConfigureAwait(false);
            return TimeSpan.Zero;
        }

        MimeMessage message;
        try
        {
            message = await ReadMimeAsync(mail, account.Id, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The message could not be read.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Logger.Debug(exception, "Reading a mail for the open items briefing failed.");
            return await FailAsync(queued, "read", cancellationToken).ConfigureAwait(false);
        }

        var content = BriefingMailReader.Read(message);
        var verified = await _senderCheck.IsSenderAuthenticatedAsync(account.Id, queued.FileId, content.From.Address, cancellationToken).ConfigureAwait(false);
        var own = await GetOwnAddressesAsync(accounts).ConfigureAwait(false);
        var outgoing = mail.AssignedFolder?.SpecialFolderType == SpecialFolderType.Sent || own.Contains(content.From.Address);
        var timeUtc = ToUtc(mail.CreationDate);
        var threadKey = $"{account.Id:N}:{(string.IsNullOrWhiteSpace(mail.ThreadId) ? mail.MessageId ?? queued.FileId.ToString("N") : mail.ThreadId)}";
        var others = outgoing ? content.To.Concat(content.Cc).ToList() : [content.From];
        var tokens = BriefingTrackIndex.TokensOf(content.Subject, content.Text, others, timeUtc);
        var row = new BriefingMailRow
        {
            Key = queued.Key,
            LocalAccountId = account.Id,
            MailUniqueId = mail.UniqueId,
            FileId = queued.FileId,
            ThreadId = threadKey,
            FromName = content.From.Name,
            FromAddress = content.From.Address,
            Recipients = JoinPeople(content.To.Concat(content.Cc)),
            TimeUtc = timeUtc,
            Outgoing = outgoing,
            Terms = BriefingTrackIndex.SerializeBody(tokens),
            SubjectTerms = BriefingTrackIndex.SerializeSubject(tokens),
            Automatic = !outgoing && (content.Automatic || content.ListUnsubscribe),
            SenderVerified = verified,
            Values = string.Join(Entry, content.Values.Select(static value => $"{value.Label}{Field}{value.Value}")),
        };

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (!_queue.ContainsKey(queued.Key))
                return TimeSpan.Zero;

            if (_state.TryGetValue(BriefingStateKeys.Watermark(account.Id), out var mark)
                && DateTime.TryParse(mark, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var watermark)
                && timeUtc < watermark)
            {
                await PersistAsync(StoreLateMail(row, tokens, content.Text), cancellationToken).ConfigureAwait(false);
                return TimeSpan.Zero;
            }
        }
        finally
        {
            _gate.Release();
        }

        BriefingMailInput input;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PersistAsync(ExpireLines(DateTime.UtcNow), cancellationToken).ConfigureAwait(false);
            input = BuildInput(row, tokens, content, own);
        }
        finally
        {
            _gate.Release();
        }

        BriefingMailResult result;
        try
        {
            result = await SendAsync(account.Id, input, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (WinoAccountApiException exception) when (exception.ErrorCode == ApiErrorCodes.AiQuotaExceeded)
        {
            _quotaUntilUtc = DateTime.UtcNow + QuotaWait;
            Logger.Information("Open items briefing waits: the Intelligence allowance is used up");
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
            Logger.Warning("Open items briefing: the result key is not usable on this device");
            await _resultKeys.DeleteAsync(lost.KeyId).ConfigureAwait(false);
            return await FailAsync(queued, "result key", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var code = exception is WinoAccountApiException api ? api.ErrorCode : exception.GetType().Name;
            Logger.Warning("Open items briefing request failed: {ErrorCode}", code);
            return await FailAsync(queued, code ?? "error", cancellationToken).ConfigureAwait(false);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PersistAsync(Apply(row, tokens, content, result), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        NotifyChanged();
        return RequestSpacing;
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

    private async Task<BriefingMailResult> SendAsync(Guid localAccountId, BriefingMailInput input, CancellationToken cancellationToken)
    {
        var winoAccount = await _database.Connection.Table<WinoAccount>().FirstOrDefaultAsync().ConfigureAwait(false)
            ?? throw new InvalidOperationException("A Wino account is required for the open items briefing.");
        var access = await _store.GetAccessAsync(localAccountId, cancellationToken).ConfigureAwait(false);
        Guid mailboxId;
        if (access is { MailboxId: var stored } && stored != Guid.Empty)
        {
            mailboxId = stored;
        }
        else
        {
            await _store.SaveAccessAsync(localAccountId, winoAccount.Id, localAccountId, true, true, cancellationToken).ConfigureAwait(false);
            mailboxId = localAccountId;
        }

        var resultKey = await _resultKeys.GetActiveKeyAsync(winoAccount.Id, cancellationToken).ConfigureAwait(false)
            ?? await _resultKeys.GetOrCreateAsync(winoAccount.Id, cancellationToken).ConfigureAwait(false);

        try
        {
            return await SendWithKeyAsync(await _transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception) when (exception.Message == ApiErrorCodes.IntelligenceEnvelopeKeyUnknown)
        {
            _transportKeys.Invalidate();
            return await SendWithKeyAsync(await _transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (WinoAccountApiException exception) when (exception.ErrorCode == ApiErrorCodes.IntelligenceEnvelopeKeyUnknown)
        {
            _transportKeys.Invalidate();
            return await SendWithKeyAsync(await _transportKeys.GetAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }

        async Task<BriefingMailResult> SendWithKeyAsync(ContentEncryptionPublicKey transportKey)
        {
            var requestId = Guid.NewGuid();
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(input, BriefingJsonContext.Default.BriefingMailInput);
            EncryptedContentEnvelope? envelope = null;
            byte[] encoded;
            try
            {
                envelope = new PemContentEnvelopeEncryptor(transportKey).Encrypt(
                    plaintext,
                    new ContentEnvelopeContext(winoAccount.Id, mailboxId, BriefingRoutes.Request(mailboxId)),
                    requestId,
                    DateTimeOffset.UtcNow);
                encoded = ContentEnvelopeBinaryCodec.Encode(envelope);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
                if (envelope is not null)
                {
                    CryptographicOperations.ZeroMemory(envelope.WrappedKey);
                    CryptographicOperations.ZeroMemory(envelope.Nonce);
                    CryptographicOperations.ZeroMemory(envelope.Tag);
                    CryptographicOperations.ZeroMemory(envelope.Ciphertext);
                }
            }

            BriefingMailResponseDto response;
            try
            {
                response = await _api.SendBriefingMailAsync(
                    mailboxId,
                    new BriefingMailRequest(resultKey.KeyId, resultKey.PublicKeyPem, encoded),
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encoded);
            }

            var bytes = await _resultKeys.DecryptAsync(
                resultKey.KeyId, response.Envelope, mailboxId, BriefingRoutes.Result(mailboxId, response.RequestId), cancellationToken).ConfigureAwait(false);
            try
            {
                return JsonSerializer.Deserialize(bytes, BriefingJsonContext.Default.BriefingMailResult)
                    ?? throw new InvalidOperationException("The briefing result was empty.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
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
                changes.QueueDeletes.Add(row.Key);
                Logger.Information("Open items briefing skipped a mail after {Failures} failures ({Reason})", row.Failures, reason);
            }
            else
            {
                changes.Queue.Add(row);
            }

            await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        return FailureWait;
    }

    private async Task DropAsync(BriefingQueueRow queued, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_queue.Remove(queued.Key))
            {
                var changes = new BriefingChanges();
                changes.QueueDeletes.Add(queued.Key);
                await PersistAsync(changes, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---- state ------------------------------------------------------------------------------------------------------

    private BriefingMailInput BuildInput(BriefingMailRow mail, BriefingTrackIndex.MailTokens tokens, BriefingMailContent content, HashSet<string> own)
    {
        var threadMails = _mailRows.Values
            .Where(other => other.ThreadId == mail.ThreadId && other.TimeUtc <= mail.TimeUtc && other.Key != mail.Key)
            .OrderBy(static other => other.TimeUtc)
            .ToList();
        var threadSubjects = threadMails.SelectMany(SubjectIdsOf).Distinct(StringComparer.Ordinal).Where(_subjects.ContainsKey).ToList();
        var exclude = threadSubjects.ToHashSet(StringComparer.Ordinal);

        var related = _index.Rank(tokens, exclude, BriefingLimits.MaxRelated, RelatedMinScore)
            .Where(entry => _subjects.ContainsKey(entry.SubjectId))
            .Select(static entry => new BriefingRelated(entry.SubjectId, Math.Round(entry.Score, 4)))
            .ToList();

        // Free places go to subjects with an open see or them line, newest first, even with no shared word.
        foreach (var waiting in _lines.Values
                     .Where(line => line.IsOpen && line.Turn is BriefingTurns.See or BriefingTurns.Them && !exclude.Contains(line.SubjectId))
                     .OrderByDescending(static line => line.LastActivityUtc)
                     .Select(static line => line.SubjectId)
                     .Distinct(StringComparer.Ordinal))
        {
            if (related.Count >= BriefingLimits.MaxRelated)
                break;

            if (_subjects.ContainsKey(waiting) && related.All(entry => entry.SubjectId != waiting))
                related.Add(new BriefingRelated(waiting, 0));
        }

        var subjectIds = threadSubjects.Concat(related.Select(static entry => entry.SubjectId)).Distinct(StringComparer.Ordinal).ToList();
        var first = subjectIds.ToHashSet(StringComparer.Ordinal);
        var openLines = _lines.Values.Where(static line => line.IsOpen)
            .OrderByDescending(line => first.Contains(line.SubjectId))
            .ThenByDescending(static line => line.LastActivityUtc)
            .ToList();
        var lines = new List<BriefingLineRow>();
        foreach (var line in openLines)
        {
            if (lines.Count >= BriefingLimits.MaxLines || !_subjects.ContainsKey(line.SubjectId))
                continue;

            if (!subjectIds.Contains(line.SubjectId, StringComparer.Ordinal))
            {
                if (subjectIds.Count >= BriefingLimits.MaxSubjects)
                    continue;

                subjectIds.Add(line.SubjectId);
            }

            lines.Add(line);
        }

        var subjects = subjectIds.Select(id => ToSubject(_subjects[id], exclude.Contains(id))).ToList();
        var wroteBefore = !mail.Outgoing && _mailRows.Values.Any(other => other.Outgoing && other.TimeUtc < mail.TimeUtc
            && ParsePeople(other.Recipients).Any(person => string.Equals(person.Address, mail.FromAddress, StringComparison.OrdinalIgnoreCase)));
        var text = content.Text.Length > BriefingLimits.MaxTextChars ? content.Text[..BriefingLimits.MaxTextChars] : content.Text;

        return new BriefingMailInput(
            new BriefingMail(
                mail.Key,
                mail.ThreadId,
                Person(content.From.Name, content.From.Address),
                content.To.Select(static person => Person(person.Name, person.Address)).ToList(),
                content.Cc.Select(static person => Person(person.Name, person.Address)).ToList(),
                new DateTimeOffset(mail.TimeUtc, TimeSpan.Zero),
                content.Subject,
                text,
                content.Attachments.Select(static attachment => new BriefingAttachment(attachment.Name, attachment.ContentType)).ToList(),
                content.Links.Select(static link => new BriefingLink(link.Number, link.Text, link.Site)).ToList(),
                content.Automatic,
                content.ListUnsubscribe,
                mail.Outgoing,
                wroteBefore),
            _translation.CurrentLanguageModel?.Code ?? "en-US",
            IanaTimeZone(),
            DateTimeOffset.UtcNow,
            own.Take(BriefingLimits.MaxOwnAddresses).ToList(),
            threadMails.TakeLast(BriefingLimits.MaxThreadMails).Select(ToNote).ToList(),
            subjects,
            related,
            lines.Select(ToLine).ToList());
    }

    private BriefingSubject ToSubject(BriefingSubjectRow subject, bool inThread)
    {
        var mails = MailsOfSubject(subject.Id);
        var people = mails.SelectMany(static mail => mail.Outgoing ? ParsePeople(mail.Recipients) : [(mail.FromName, mail.FromAddress)])
            .Where(static person => person.Address.Length > 0)
            .DistinctBy(static person => person.Address, StringComparer.OrdinalIgnoreCase)
            .Take(BriefingLimits.MaxRecipients)
            .Select(static person => Person(person.Name, person.Address))
            .ToList();
        return new BriefingSubject(
            subject.Id,
            subject.Title,
            inThread,
            new DateTimeOffset(subject.LastMailUtc, TimeSpan.Zero),
            mails.LastOrDefault(static mail => mail.Note.Length > 0)?.Note ?? string.Empty,
            people,
            mails.TakeLast(BriefingLimits.MaxRecentMailsPerSubject).Select(ToNote).ToList());
    }

    private static BriefingLine ToLine(BriefingLineRow line)
        => new(
            line.Id,
            line.SubjectId,
            line.Turn,
            line.Text,
            line.Date,
            line.Important,
            new DateTimeOffset(line.OpenedUtc, TimeSpan.Zero),
            line.OpenedBy,
            line.OpenedByAddress.Length > 0 ? Person(line.OpenedByName, line.OpenedByAddress) : null,
            line.LastChangeMailUtc is { } changed && line.LastChangeAddress.Length > 0
                ? new BriefingLineChangeInfo(new DateTimeOffset(changed, TimeSpan.Zero), Person(line.LastChangeName, line.LastChangeAddress), line.LastChangeQuote)
                : null,
            new DateTimeOffset(line.LastActivityUtc, TimeSpan.Zero),
            line.EndsUtc is { } ends ? new DateTimeOffset(ends, TimeSpan.Zero) : null);

    private static BriefingMailNote ToNote(BriefingMailRow mail)
        => new(
            new DateTimeOffset(mail.TimeUtc, TimeSpan.Zero),
            Person(mail.FromName, mail.FromAddress.Length > 0 ? mail.FromAddress : "unknown@invalid"),
            ParsePeople(mail.Recipients).Take(BriefingLimits.MaxRecipients).Select(static person => Person(person.Name, person.Address)).ToList(),
            mail.Note);

    private static BriefingPerson Person(string name, string address) => new(name, address);

    /// <summary>Applies the server's answer: the mail's note and subjects, new subjects, then each line change in order.</summary>
    private BriefingChanges Apply(BriefingMailRow mail, BriefingTrackIndex.MailTokens tokens, BriefingMailContent content, BriefingMailResult result)
    {
        var changes = new BriefingChanges();
        mail.Note = Cut(result.Note, MaxNoteChars);
        var titles = result.Subjects.ToDictionary(static subject => subject.Id, static subject => subject, StringComparer.Ordinal);
        var subjectIds = result.SubjectIds.Where(static id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        foreach (var subject in result.Subjects.Where(static subject => subject.IsNew))
            EnsureSubject(subject.Id, subject.Title, mail.TimeUtc, changes);

        if (subjectIds.Count == 0)
            subjectIds.Add(FallbackSubject(mail, content.Subject, changes));

        foreach (var id in subjectIds)
            EnsureSubject(id, titles.TryGetValue(id, out var dto) ? dto.Title : BriefingTrackIndex.NormalizeSubject(content.Subject), mail.TimeUtc, changes);

        mail.SubjectIds = string.Join(',', subjectIds);
        StoreMail(mail, tokens, changes);

        foreach (var change in result.Lines)
        {
            if (string.IsNullOrWhiteSpace(change.LineId))
                continue;

            EnsureSubject(change.SubjectId, BriefingTrackIndex.NormalizeSubject(content.Subject), mail.TimeUtc, changes);
            var isNew = !_lines.TryGetValue(change.LineId, out var line);
            line ??= new BriefingLineRow
            {
                Id = change.LineId,
                OpenedUtc = change.OpenedUtc.UtcDateTime,
                OpenedBy = change.Quote,
                OpenedByName = content.From.Name,
                OpenedByAddress = content.From.Address,
                OpeningMailKey = mail.Key,
            };

            var byMail = change.Action is BriefingLineActions.Open or BriefingLineActions.Update or BriefingLineActions.Close;
            line.SubjectId = change.SubjectId;
            line.IsOpen = change.IsOpen;
            line.Turn = change.Turn;
            line.Text = change.Text;
            if (change.DisplayText is { Length: > 0 } display)
                line.DisplayText = display;
            else if (isNew || line.DisplayText.Length == 0)
                line.DisplayText = change.Text;

            line.Date = change.Date;
            line.Important = change.Important;
            line.EndsUtc = change.EndsUtc?.UtcDateTime;
            if (change.Action == BriefingLineActions.Update && !isNew)
            {
                line.LastChangeMailUtc = mail.TimeUtc;
                line.LastChangeName = content.From.Name;
                line.LastChangeAddress = content.From.Address;
                line.LastChangeQuote = change.Quote;
            }

            if (byMail)
                line.LastActivityUtc = mail.TimeUtc;

            if (line.IsOpen)
            {
                line.ClosedBy = string.Empty;
                line.ClosedUtc = null;
                if (byMail)
                    line.IsNew = true;
            }
            else if (line.ClosedBy.Length == 0)
            {
                line.ClosedBy = change.Action == BriefingLineActions.End ? "time" : "mail";
                line.ClosedUtc = DateTime.UtcNow;
            }

            if (byMail && line.IsOpen)
                SetAction(line, mail, content, change.Link);

            _lines[line.Id] = line;
            changes.Lines.Add(line);
            changes.History.Add(AddHistory(line, mail.TimeUtc, change.Action, byMail ? mail.Key : string.Empty, change.Quote));
        }

        SetState(changes, BriefingStateKeys.Watermark(mail.LocalAccountId), mail.TimeUtc.ToString("O", CultureInfo.InvariantCulture));
        _queue.Remove(mail.Key);
        changes.QueueDeletes.Add(mail.Key);
        return changes;
    }

    /// <summary>
    /// A web action needs an https address: the sender's schema.org action first, else the link the server chose. Whether
    /// the sender passed its check is read when the action is shown, so the address is kept either way.
    /// </summary>
    private static void SetAction(BriefingLineRow line, BriefingMailRow mail, BriefingMailContent content, int? linkNumber)
    {
        Uri? address = null;
        var kind = "link";
        if (content.SchemaAction is { } schema && line.Turn != BriefingTurns.Them)
        {
            address = schema.Address;
            kind = schema.Kind;
        }
        else if (linkNumber is { } number && content.Links.FirstOrDefault(link => link.Number == number) is { } link)
        {
            address = link.Address;
            kind = KindOfLink(line.Text + " " + link.Text);
        }

        if (address is not null)
            address = BriefingMailReader.Unwrap(address);

        if (address is null || address.Scheme != Uri.UriSchemeHttps)
            return;

        line.ActionKind = kind;
        line.ActionUrl = address.AbsoluteUri;
        line.ActionSite = BriefingMailReader.SiteOf(address);
        line.ActionMailKey = mail.Key;
    }

    private static string KindOfLink(string text)
    {
        var lower = text.ToLowerInvariant();
        if (lower.Contains("pay", StringComparison.Ordinal) || lower.Contains("invoice", StringComparison.Ordinal) || lower.Contains("bill", StringComparison.Ordinal))
            return "pay";
        if (lower.Contains("track", StringComparison.Ordinal) || lower.Contains("parcel", StringComparison.Ordinal) || lower.Contains("package", StringComparison.Ordinal) || lower.Contains("deliver", StringComparison.Ordinal))
            return "track";
        if (lower.Contains("check in", StringComparison.Ordinal) || lower.Contains("check-in", StringComparison.Ordinal) || lower.Contains("boarding", StringComparison.Ordinal))
            return "checkin";
        return "link";
    }

    /// <summary>Late mail (older than what the server already saw) joins its thread's subject locally and changes no line.</summary>
    private BriefingChanges StoreLateMail(BriefingMailRow mail, BriefingTrackIndex.MailTokens tokens, string text)
    {
        var changes = new BriefingChanges();
        mail.Note = Cut(string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), MaxNoteChars);
        mail.SubjectIds = FallbackSubject(mail, string.Empty, changes);
        StoreMail(mail, tokens, changes);
        _queue.Remove(mail.Key);
        changes.QueueDeletes.Add(mail.Key);
        return changes;
    }

    private string FallbackSubject(BriefingMailRow mail, string subjectLine, BriefingChanges changes)
    {
        var latest = _mailRows.Values
            .Where(other => other.ThreadId == mail.ThreadId && other.Key != mail.Key && other.SubjectIds.Length > 0)
            .OrderByDescending(static other => other.TimeUtc)
            .Select(other => SubjectIdsOf(other).FirstOrDefault(_subjects.ContainsKey))
            .FirstOrDefault(static id => id is not null);
        if (latest is not null)
            return latest;

        var id = Guid.NewGuid().ToString("N");
        EnsureSubject(id, BriefingTrackIndex.NormalizeSubject(subjectLine), mail.TimeUtc, changes);
        return id;
    }

    private void EnsureSubject(string id, string title, DateTime mailTimeUtc, BriefingChanges changes)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        if (!_subjects.TryGetValue(id, out var subject))
        {
            subject = new BriefingSubjectRow { Id = id, Title = title.Trim(), LastMailUtc = mailTimeUtc };
            _subjects[id] = subject;
            changes.Subjects.Add(subject);
            return;
        }

        if (mailTimeUtc > subject.LastMailUtc)
        {
            subject.LastMailUtc = mailTimeUtc;
            changes.Subjects.Add(subject);
        }
    }

    private void StoreMail(BriefingMailRow mail, BriefingTrackIndex.MailTokens tokens, BriefingChanges changes)
    {
        _mailRows[mail.Key] = mail;
        changes.Mails.Add(mail);
        _index.AddMail(mail.Key, tokens);
        foreach (var subjectId in SubjectIdsOf(mail))
            _index.Attach(subjectId, mail.Key);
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

    /// <summary>
    /// Lines end by time on the device too: when their validity ran out, a see line some days after its date, or a see line
    /// without a date after two weeks without news.
    /// </summary>
    private BriefingChanges ExpireLines(DateTime nowUtc)
    {
        var changes = new BriefingChanges();
        var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var line in _lines.Values.Where(static line => line.IsOpen).ToList())
        {
            var ended = line.EndsUtc is { } ends && ends <= nowUtc;
            if (!ended && line.Turn == BriefingTurns.See)
            {
                ended = DateOnly.TryParseExact(line.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? today > date.AddDays(SeeDaysAfterDate)
                    : nowUtc - line.LastActivityUtc > TimeSpan.FromDays(SeeDaysWithoutDate);
            }

            if (!ended)
                continue;

            line.IsOpen = false;
            line.ClosedBy = "time";
            line.ClosedUtc = nowUtc;
            changes.Lines.Add(line);
            changes.History.Add(AddHistory(line, nowUtc, BriefingLineActions.End, string.Empty, string.Empty));
        }

        return changes;
    }

    private async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_loaded)
            return;

        var content = await _store.GetBriefingContentAsync(cancellationToken).ConfigureAwait(false);
        _subjects.Clear();
        _lines.Clear();
        _history.Clear();
        _mailRows.Clear();
        _queue.Clear();
        _state.Clear();
        _index.Clear();
        foreach (var subject in content.Subjects)
            _subjects[subject.Id] = subject;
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

        foreach (var mail in content.Mails.OrderBy(static mail => mail.TimeUtc))
        {
            _mailRows[mail.Key] = mail;
            var people = mail.Outgoing ? ParsePeople(mail.Recipients).Select(static person => person.Address) : [mail.FromAddress];
            _index.AddMail(mail.Key, BriefingTrackIndex.Parse(mail.Terms, mail.SubjectTerms, people, mail.TimeUtc));
            foreach (var subjectId in SubjectIdsOf(mail))
                _index.Attach(subjectId, mail.Key);
        }

        _loaded = true;
    }

    private async Task PersistAsync(BriefingChanges changes, CancellationToken cancellationToken)
    {
        if (changes.IsEmpty)
            return;

        await _store.WriteBriefingAsync(connection => Write(connection, changes), cancellationToken).ConfigureAwait(false);
    }

    private static void Write(SQLite.SQLiteConnection connection, BriefingChanges changes)
    {
        foreach (var subject in changes.Subjects.Distinct())
            connection.InsertOrReplace(subject, typeof(BriefingSubjectRow));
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
    }

    private void NotifyChanged()
    {
        _messenger.Send(new BriefingOpenItemsChanged());
        _messenger.Send(new DailyBriefingStateChanged());
    }

    private static IEnumerable<string> SubjectIdsOf(BriefingMailRow mail)
        => mail.SubjectIds.Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static string JoinPeople(IEnumerable<(string Name, string Address)> people)
        => string.Join(Entry, people.Take(BriefingLimits.MaxRecipients).Select(static person => $"{person.Name.Replace(Field, ' ').Replace(Entry, ' ')}{Field}{person.Address}"));

    private static List<(string Name, string Address)> ParsePeople(string value)
        => value.Split(Entry, StringSplitOptions.RemoveEmptyEntries)
            .Select(static entry => entry.Split(Field))
            .Where(static parts => parts.Length == 2 && parts[1].Length > 0)
            .Select(static parts => (parts[0], parts[1]))
            .ToList();

    private static List<(string Label, string Value)> ParseValues(string value)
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
        public List<BriefingSubjectRow> Subjects { get; } = [];
        public List<BriefingLineRow> Lines { get; } = [];
        public List<BriefingLineHistoryRow> History { get; } = [];
        public List<BriefingMailRow> Mails { get; } = [];
        public List<BriefingQueueRow> Queue { get; } = [];
        public List<string> QueueDeletes { get; } = [];
        public List<BriefingStateRow> State { get; } = [];

        public bool IsEmpty => Subjects.Count == 0 && Lines.Count == 0 && History.Count == 0 && Mails.Count == 0
                               && Queue.Count == 0 && QueueDeletes.Count == 0 && State.Count == 0;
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
