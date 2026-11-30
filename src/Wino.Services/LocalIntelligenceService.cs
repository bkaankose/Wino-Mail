#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Services;

/// <summary>
/// Builds the daily briefing from locally imported artifacts.
/// Only messages Classification included appear, grouped by the day they were received. Nothing here
/// infers a due date, an action or a status: those were the least reliable parts of the
/// previous design and the decision model cannot produce them.
/// </summary>
public sealed class LocalIntelligenceService : ILocalIntelligenceService,
    IRecipient<IntelligenceMetadataChanged>,
    IRecipient<IntelligenceVisibilityChanged>,
    IDisposable
{
    /// <summary>
    /// How long before the requested day a message can have arrived and still appear on it,
    /// because one of its dated smart actions covers that day.
    /// </summary>
    private const int LookbackDays = 30;

    private readonly IDatabaseService _databaseService;
    private readonly IMailIntelligenceStore _store;
    private readonly IAccountService _accountService;

    private readonly IMessenger _messenger;

    public LocalIntelligenceService(
        IDatabaseService databaseService,
        IMailIntelligenceStore store,
        IAccountService accountService,
        IMessenger messenger)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _databaseService = databaseService;
        _store = store;
        _accountService = accountService;
        _messenger.Register<LocalIntelligenceService, IntelligenceMetadataChanged>(
            this, static (recipient, message) => recipient.Receive(message));
        _messenger.Register<LocalIntelligenceService, IntelligenceVisibilityChanged>(
            this, static (recipient, message) => recipient.Receive(message));
    }

    public async Task<IReadOnlyList<DailyBriefingAccount>> GetEligibleAccountsAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
        return accounts
            .Where(static x => x.IsMailAccessGranted && x.Preferences?.IsDailyBriefingEnabled != false)
            .OrderBy(static x => x.Order)
            .Select(static account => new DailyBriefingAccount(account))
            .ToArray();
    }

    public async Task<DailyBriefingFactsResult> GetBriefingFactsAsync(
        DateOnly day,
        TimeZoneInfo timeZone,
        bool includeIgnored = false,
        CancellationToken cancellationToken = default)
    {
        var eligible = await GetEligibleAccountsAsync(cancellationToken).ConfigureAwait(false);
        if (eligible.Count == 0)
        {
            return DailyBriefingFactsResult.Empty(day);
        }

        await _databaseService.InitializeAsync().ConfigureAwait(false);

        // sqlite-net turns method calls inside the expression tree into SQL functions and
        // SQLite has no AddDays, so the bound is computed before the query is composed.
        var dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(
            day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), timeZone);
        var windowStartUtc = dayStartUtc.AddDays(-LookbackDays);

        var accountsById = eligible.ToDictionary(static x => x.Account.Id);
        var folders = await _databaseService.Connection.Table<MailItemFolder>().ToListAsync().ConfigureAwait(false);
        var foldersById = folders.Where(x => accountsById.ContainsKey(x.MailAccountId)).ToDictionary(static x => x.Id);
        var mails = await _databaseService.Connection.Table<MailCopy>()
            .Where(x => x.CreationDate >= windowStartUtc)
            .ToListAsync().ConfigureAwait(false);

        var facts = new List<DailyBriefingFact>();
        var ignoredCount = 0;

        foreach (var accountGroup in mails
            .Where(x => foldersById.ContainsKey(x.FolderId))
            .GroupBy(x => foldersById[x.FolderId].MailAccountId))
        {
            var account = accountsById[accountGroup.Key].Account;
            if (!IntelligenceVisibilityPolicy.IsVisible(account.Preferences, IntelligenceFactKind.Briefing))
            {
                continue;
            }

            var distinct = accountGroup
                .Select(mail =>
                {
                    var folder = foldersById[mail.FolderId];
                    var remoteMessageId = RemoteMessageIdentity.TryCreate(
                        account.ProviderType,
                        mail.Id,
                        folder.RemoteFolderId,
                        mail.ImapUidValidity == 0 ? folder.UidValidity : mail.ImapUidValidity,
                        mail.ImapUid);
                    return (Mail: mail, RemoteMessageId: remoteMessageId);
                })
                .Where(static x => !string.IsNullOrWhiteSpace(x.RemoteMessageId))
                .GroupBy(static x => x.RemoteMessageId!, StringComparer.Ordinal)
                .Select(static x => x.First())
                .ToArray();

            if (distinct.Length == 0)
            {
                continue;
            }

            var remoteIds = distinct.Select(static x => x.RemoteMessageId!).ToArray();
            var classificationArtifacts = await _store.GetClassificationArtifactsAsync(accountGroup.Key, remoteIds, cancellationToken).ConfigureAwait(false);
            var enrichmentArtifacts = await _store.GetEnrichmentArtifactsAsync(accountGroup.Key, remoteIds, cancellationToken).ConfigureAwait(false);
            var ignored = await _store.GetIgnoredAsync(accountGroup.Key, cancellationToken).ConfigureAwait(false);

            var enabledLabels = ResolveEnabledLabels(account);
            var indicatorState = new DailyBriefingIndicatorState(
                IntelligenceVisibilityPolicy.IsVisible(account.Preferences, IntelligenceFactKind.Priority),
                true,
                enabledLabels);

            foreach (var candidate in distinct)
            {
                var remoteMessageId = candidate.RemoteMessageId!;
                if (!classificationArtifacts.TryGetValue(remoteMessageId, out var classification) || !classification.IncludeInBriefing)
                {
                    // Only messages Classification selected reach the briefing.
                    continue;
                }

                enrichmentArtifacts.TryGetValue(remoteMessageId, out var enrichment);

                var mail = candidate.Mail;
                var receivedAt = new DateTimeOffset(DateTime.SpecifyKind(mail.CreationDate, DateTimeKind.Utc));

                // A card stays ignored only while the content it was ignored at is current.
                var isIgnored = ignored.TryGetValue(remoteMessageId, out var ignoredHash) &&
                    string.Equals(ignoredHash, classification.Key.ContentHash, StringComparison.OrdinalIgnoreCase);

                var fact = new DailyBriefingFact(
                    accountGroup.Key,
                    mail.UniqueId,
                    remoteMessageId,
                    classification.Key.ContentHash,
                    mail.Subject ?? string.Empty,
                    mail.FromName ?? string.Empty,
                    mail.FromAddress ?? string.Empty,
                    receivedAt,
                    classification.Labels,
                    classification.Priority,
                    enrichment?.Actions ?? [],
                    enrichment?.Headline ?? string.Empty,
                    enrichment?.Summary ?? string.Empty,
                    classification.CompletedUtc,
                    indicatorState,
                    isIgnored);

                if (!fact.AppearsOn(day, timeZone))
                {
                    continue;
                }

                if (isIgnored)
                {
                    ignoredCount++;
                    if (!includeIgnored)
                    {
                        continue;
                    }
                }

                var firstImported = await _store
                    .GetFirstImportedUtcAsync(accountGroup.Key, remoteMessageId, cancellationToken)
                    .ConfigureAwait(false);

                facts.Add(firstImported is { } importedUtc ? fact with { FirstImportedUtc = importedUtc } : fact);
            }
        }

        return new DailyBriefingFactsResult(
            day,
            [.. facts.OrderByDescending(static fact => fact.ReceivedAt)],
            ignoredCount);
    }

    private static IReadOnlySet<string> ResolveEnabledLabels(Core.Domain.Entities.Shared.MailAccount account)
    {
        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var label in Enum.GetValues<Wino.Mail.Contracts.Intelligence.MailSmartLabel>())
        {
            if (IntelligenceVisibilityPolicy.IsVisible(account.Preferences, label))
            {
                enabled.Add(label.ToString().ToLowerInvariant());
            }
        }

        return enabled;
    }

    public Task IgnoreBriefingItemAsync(
        Guid localAccountId,
        string remoteMessageId,
        string contentHash,
        CancellationToken cancellationToken = default)
        => _store.SetIgnoredAsync(localAccountId, remoteMessageId, contentHash, true, cancellationToken);

    public Task UnignoreBriefingItemAsync(
        Guid localAccountId,
        string remoteMessageId,
        CancellationToken cancellationToken = default)
        => _store.SetIgnoredAsync(localAccountId, remoteMessageId, string.Empty, false, cancellationToken);

    public async Task<DailyBriefingUnseenState> GetUnseenStateAsync(CancellationToken cancellationToken = default)
    {
        var eligible = await GetEligibleAccountsAsync(cancellationToken).ConfigureAwait(false);
        DateTime? latestViewed = null;
        var lastViewedByAccount = new Dictionary<Guid, DateTime?>();
        var hasNewCandidate = false;

        foreach (var entry in eligible)
        {
            var (_, lastViewedUtc) = await _store
                .GetBriefingViewStateAsync(entry.Account.Id, cancellationToken)
                .ConfigureAwait(false);
            lastViewedByAccount[entry.Account.Id] = lastViewedUtc;
            if (lastViewedUtc is { } viewed && (latestViewed is null || viewed > latestViewed))
            {
                latestViewed = viewed;
            }

            if (hasNewCandidate)
            {
                continue;
            }

            var candidates = await _store.GetBriefingCandidatesAsync(entry.Account.Id, cancellationToken).ConfigureAwait(false);
            foreach (var candidate in candidates)
            {
                var firstImported = await _store
                    .GetFirstImportedUtcAsync(entry.Account.Id, candidate.Key.RemoteMessageId, cancellationToken)
                    .ConfigureAwait(false);

                // "New" is first-import time, not an artifact revision.
                if (firstImported is { } imported && (lastViewedUtc is null || imported > lastViewedUtc))
                {
                    hasNewCandidate = true;
                    break;
                }
            }
        }

        if (!hasNewCandidate)
        {
            return new DailyBriefingUnseenState(false, latestViewed);
        }

        // The briefing opens on today, so only a new card on today's page counts. A first
        // classification run imports older mail too; those cards belong to earlier days, and
        // ignored cards, hidden accounts and mail that is gone never show at all.
        var timeZone = TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).DateTime);
        var todayFacts = await GetBriefingFactsAsync(today, timeZone, includeIgnored: false, cancellationToken).ConfigureAwait(false);
        var hasUnseen = todayFacts.Facts.Any(fact =>
            lastViewedByAccount.TryGetValue(fact.LocalAccountId, out var viewed) && fact.IsNewSince(viewed));

        return new DailyBriefingUnseenState(hasUnseen, latestViewed);
    }

    public async Task MarkOpenedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in await GetEligibleAccountsAsync(cancellationToken).ConfigureAwait(false))
        {
            await _store.MarkBriefingOpenedAsync(entry.Account.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task MarkViewedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in await GetEligibleAccountsAsync(cancellationToken).ConfigureAwait(false))
        {
            await _store.MarkBriefingViewedAsync(entry.Account.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SaveAccessSnapshotAsync(LocalIntelligenceAccessSnapshot snapshot, CancellationToken cancellationToken = default)
        => await _store.SaveAccessAsync(
            snapshot.LocalAccountId,
            snapshot.WinoAccountId,
            snapshot.MailboxId ?? Guid.Empty,
            snapshot.HasAiPack,
            snapshot.HasIntelligenceConsent,
            cancellationToken).ConfigureAwait(false);

    public async Task<LocalIntelligenceAccessSnapshot?> GetAccessSnapshotAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        var access = await _store.GetAccessAsync(localAccountId, cancellationToken).ConfigureAwait(false);
        if (access is not { } value)
        {
            return null;
        }

        return new LocalIntelligenceAccessSnapshot(
            localAccountId,
            Guid.Empty,
            value.HasAiPack,
            value.HasConsent,
            value.MailboxId == Guid.Empty ? null : value.MailboxId,
            DateTimeOffset.UtcNow);
    }

    public Task InvalidateAccessSnapshotsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>
    /// Only the user's own choice is decided here. The add-on, consent and the server mailbox id
    /// belong to the coordinator: the persisted access row used to be required as well, but it is
    /// only written by the first submission, so an account nobody had indexed by hand never
    /// indexed anything automatically, and the row kept saying "consented" after consent ended.
    /// </summary>
    public async Task<bool> ShouldAutomaticallyProcessAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        var account = await _accountService.GetAccountAsync(localAccountId).ConfigureAwait(false);
        return account is
        {
            IsMailAccessGranted: true,
            Preferences: { IsSemanticIndexingEnabled: true, AutomaticallyIndexNewMessages: true },
        };
    }

    public void Receive(IntelligenceMetadataChanged message) { }

    public void Receive(IntelligenceVisibilityChanged message) { }

    public void Dispose() => _messenger.UnregisterAll(this);
}
