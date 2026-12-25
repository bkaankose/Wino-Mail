#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Services.Interfaces;

namespace Wino.Services;

/// <summary>
/// Stores the Wino Intelligence setup of each mail account in its preferences. Where the platform runs the mail flow
/// (<see cref="IPlatformCapabilities.IntelligenceAccountSetup"/>), the flow reads the setup itself; elsewhere the setup
/// drives the automatic run: new mail in a chosen folder is submitted as it arrives, and the older mail from the start
/// date is submitted once, oldest first.
/// </summary>
public sealed class IntelligenceSetupService(
    IDatabaseService databaseService,
    IAccountService accountService,
    IFolderService folderService,
    IMailIntelligenceCoordinator coordinator,
    IWinoAccountApiClient apiClient,
    IMessenger messenger,
    IMailSynchronizationRangeService? rangeService = null,
    IMailFlowProcessor? mailFlow = null,
    IPlatformCapabilities? capabilities = null) : IIntelligenceSetupService
{
    private static readonly Serilog.ILogger Logger = Serilog.Log.ForContext<IntelligenceSetupService>();

    private static readonly TimeSpan QuotaCacheLifetime = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _quotaGate = new(1, 1);
    private MailFlowEstimate? _cachedEstimate;
    private DateTime _cachedEstimateAtUtc;

    private IMailFlowProcessor? MailFlow => capabilities?.IntelligenceAccountSetup == true ? mailFlow : null;

    public async Task<IntelligenceSetupState> GetSetupStateAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var account = await accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        if (account is null)
            return IntelligenceSetupState.NotSetUp(accountId, false);

        var isInitialSyncDone = await IsInitialSyncDoneAsync(accountId).ConfigureAwait(false);
        if (account.Preferences?.IsIntelligenceSetUp != true)
            return IntelligenceSetupState.NotSetUp(accountId, isInitialSyncDone);

        if (MailFlow is { } flow)
        {
            var progress = flow.GetBackfillProgress(accountId);
            return new IntelligenceSetupState(
                accountId,
                true,
                isInitialSyncDone,
                progress.IsReading,
                progress.IsReading ? progress.Done : 0,
                progress.IsReading ? progress.Total : 0,
                account.Preferences.IntelligenceStartDateUtc);
        }

        var job = coordinator.GetJobSnapshot(accountId);
        return new IntelligenceSetupState(
            accountId,
            true,
            isInitialSyncDone,
            job.IsActive,
            job.IsActive ? job.ProcessedMessageCount : 0,
            job.IsActive ? job.SelectedMessageCount : 0,
            account.Preferences.IntelligenceStartDateUtc);
    }

    public async Task<IReadOnlyList<IntelligenceFolderChoice>> GetFolderChoicesAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        var account = await accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        if (account is null)
            return [];

        var preferences = account.Preferences;
        var stored = preferences?.IsIntelligenceSetUp == true
            ? preferences.IntelligenceFolderChoices
            : null;

        var allFolders = await folderService.GetFoldersAsync(accountId).ConfigureAwait(false);
        var visibleFolderIds = (await folderService.GetVisibleFoldersAsync(accountId).ConfigureAwait(false))
            .Select(static folder => folder.RemoteFolderId)
            .ToHashSet(StringComparer.Ordinal);

        // A hidden folder is not offered, unless the account already reads it.
        var folders = allFolders
            .Where(IntelligenceFolderFilter.IsSelectable)
            .Where(folder => visibleFolderIds.Contains(folder.RemoteFolderId) || stored?.ContainsKey(folder.RemoteFolderId) == true)
            .Where(folder => stored?.ContainsKey(folder.RemoteFolderId) == true || !IsExchangeSystemFolder(account.ProviderType, folder, allFolders))
            .GroupBy(static folder => folder.RemoteFolderId, StringComparer.Ordinal)
            .Select(static group => group.First())
            .ToList();
        var displayNames = GetDisplayNames(allFolders, folders);

        return folders
            .OrderBy(static folder => FolderRank(folder.SpecialFolderType))
            .ThenBy(folder => displayNames[folder.RemoteFolderId], StringComparer.CurrentCultureIgnoreCase)
            .Select(folder =>
            {
                var (smartLabels, briefing) = stored is null
                    ? DefaultChoice(folder.SpecialFolderType)
                    : stored.GetValueOrDefault(folder.RemoteFolderId);
                return new IntelligenceFolderChoice(
                    folder.RemoteFolderId,
                    displayNames[folder.RemoteFolderId],
                    folder.SpecialFolderType,
                    smartLabels,
                    briefing);
            })
            .ToArray();
    }

    // Graph and EWS report no folder type for these Exchange folders (Outlook desktop's sync logs, the outbox, feeds
    // and chat history), so the default English names identify them; the subfolders of Sync Issues go with it.
    private static readonly HashSet<string> ExchangeSystemFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Sync Issues", "Conflicts", "Local Failures", "Server Failures", "Outbox", "RSS Feeds", "RSS Subscriptions",
        "Conversation History", "Conversation Action Settings", "Quick Step Settings", "Social Activity Notifications",
    };

    private static bool IsExchangeSystemFolder(MailProviderType providerType, MailItemFolder folder, IReadOnlyList<MailItemFolder> allFolders)
    {
        if (providerType is not (MailProviderType.Outlook or MailProviderType.Exchange) || folder.SpecialFolderType != SpecialFolderType.Other)
            return false;

        var current = folder;
        for (var depth = 0; current is not null && depth < 16; depth++)
        {
            if (ExchangeSystemFolderNames.Contains(current.FolderName ?? string.Empty))
                return true;

            current = string.IsNullOrEmpty(current.ParentRemoteFolderId)
                ? null
                : allFolders.FirstOrDefault(candidate => candidate.RemoteFolderId == current.ParentRemoteFolderId);
        }

        return false;
    }

    public async Task SaveSetupAsync(
        Guid accountId,
        IReadOnlyCollection<IntelligenceFolderChoice> folderChoices,
        DateTime? startDateUtc,
        CancellationToken cancellationToken = default)
    {
        var account = await RequireAccountAsync(accountId).ConfigureAwait(false);
        var preferences = account.Preferences;

        preferences.IsIntelligenceSetUp = true;
        preferences.IntelligenceFolderChoices = ToStoredChoices(folderChoices);
        preferences.IntelligenceStartDateUtc = startDateUtc;
        preferences.IsSemanticIndexingEnabled = true;
        preferences.AutomaticallyIndexNewMessages = true;
        preferences.IsDailyBriefingEnabled = folderChoices.Any(static choice => choice.Briefing);
        await accountService.UpdateAccountPreferencesAsync(preferences).ConfigureAwait(false);

        NotifyChanged();

        if (MailFlow is { } flow)
            await flow.SetupChangedAsync(accountId, cancellationToken).ConfigureAwait(false);
        else if (startDateUtc is { } startDate)
            await StartReadingOlderMailAsync(account, preferences.IntelligenceFolderChoices.Keys, startDate, cancellationToken).ConfigureAwait(false);
    }

    public async Task ChangeFoldersAsync(
        Guid accountId,
        IReadOnlyCollection<IntelligenceFolderChoice> folderChoices,
        CancellationToken cancellationToken = default)
    {
        var account = await RequireAccountAsync(accountId).ConfigureAwait(false);
        var preferences = account.Preferences;
        if (!preferences.IsIntelligenceSetUp)
            throw new InvalidOperationException("The mail account is not set up for Wino Intelligence.");

        preferences.IntelligenceFolderChoices = ToStoredChoices(folderChoices);
        preferences.IsDailyBriefingEnabled = folderChoices.Any(static choice => choice.Briefing);
        await accountService.UpdateAccountPreferencesAsync(preferences).ConfigureAwait(false);

        NotifyChanged();
        if (MailFlow is { } flow)
            await flow.SetupChangedAsync(accountId, cancellationToken).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(Guid accountId, bool deleteData, CancellationToken cancellationToken = default)
    {
        var account = await RequireAccountAsync(accountId).ConfigureAwait(false);

        await coordinator.CancelAsync(accountId, cancellationToken).ConfigureAwait(false);

        var preferences = account.Preferences;
        preferences.IsIntelligenceSetUp = false;
        preferences.IntelligenceFolderChoices = [];
        preferences.IntelligenceStartDateUtc = null;
        preferences.IsSemanticIndexingEnabled = false;
        preferences.IsDailyBriefingEnabled = false;
        await accountService.UpdateAccountPreferencesAsync(preferences).ConfigureAwait(false);

        if (MailFlow is { } flow)
            await flow.SetupChangedAsync(accountId, cancellationToken).ConfigureAwait(false);

        if (deleteData)
            await coordinator.DeleteLocalIntelligenceAsync(accountId, cancellationToken).ConfigureAwait(false);

        NotifyChanged();
    }

    public async Task DeleteDataAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        await coordinator.CancelAsync(accountId, cancellationToken).ConfigureAwait(false);
        await coordinator.DeleteLocalIntelligenceAsync(accountId, cancellationToken).ConfigureAwait(false);

        NotifyChanged();
    }

    public async Task<IntelligenceSetupEstimate> GetEstimateAsync(
        Guid accountId,
        IReadOnlyCollection<string> remoteFolderIds,
        DateTime? startDateUtc,
        bool refreshQuota = false,
        CancellationToken cancellationToken = default)
    {
        var messageCount = startDateUtc is { } startDate && remoteFolderIds.Count > 0
            ? (await GetOlderMessageIdsAsync(accountId, remoteFolderIds, startDate, cancellationToken).ConfigureAwait(false)).Count
            : 0;
        var estimate = await GetFlowEstimateAsync(refreshQuota, cancellationToken).ConfigureAwait(false);

        return new IntelligenceSetupEstimate(
            messageCount,
            estimate?.ApproximateMicroUsdPerMail ?? 0,
            estimate?.PoolLimitMicroUsd ?? 0,
            estimate?.PoolRemainingMicroUsd ?? 0);
    }

    public async Task<bool> IsInitialSyncDoneAsync(Guid accountId)
    {
        if (rangeService is null)
            return true;

        try
        {
            return await rangeService.IsInitialSynchronizationCompletedAsync(accountId).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Logger.Warning(exception, "Could not read whether the first synchronization of an account finished.");
            return false;
        }
    }

    private async Task StartReadingOlderMailAsync(
        MailAccount account,
        IEnumerable<string> remoteFolderIds,
        DateTime startDateUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            var messageIds = await GetOlderMessageIdsAsync(account.Id, [.. remoteFolderIds], startDateUtc, cancellationToken).ConfigureAwait(false);
            if (messageIds.Count > 0)
                await coordinator.StartProcessingAsync(account.Id, messageIds, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // The setup is saved either way; new mail is still read as it arrives.
            Logger.Warning(exception, "Could not start reading the older mail of a newly set up account.");
        }
    }

    /// <summary>The distinct messages in the folders since the start date, oldest first.</summary>
    private async Task<IReadOnlyList<string>> GetOlderMessageIdsAsync(
        Guid accountId,
        IReadOnlyCollection<string> remoteFolderIds,
        DateTime startDateUtc,
        CancellationToken cancellationToken)
    {
        var account = await RequireAccountAsync(accountId).ConfigureAwait(false);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<(string Id, DateTime Date)>();

        foreach (var batch in SqliteVariableLimit.Batch(
                     remoteFolderIds.Distinct(StringComparer.Ordinal),
                     fixedParameters: 2 + IntelligenceFolderFilter.ExcludedSpecialFolderTypes.Count))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sql = $"""
                SELECT m.Id AS ProviderMessageId, m.CreationDate, m.ImapUid, m.ImapUidValidity,
                       f.RemoteFolderId, f.UidValidity AS FolderUidValidity
                FROM MailCopy m
                INNER JOIN MailItemFolder f ON f.Id = m.FolderId
                WHERE f.MailAccountId = ? AND m.IsDraft = 0 AND m.CreationDate >= ?
                  AND {IntelligenceFolderFilter.SqlNotInClause("f")}
                  AND f.RemoteFolderId IN ({string.Join(", ", batch.Select(static _ => "?"))});
                """;
            object[] arguments = [account.Id, startDateUtc, .. IntelligenceFolderFilter.ExcludedSpecialFolderTypeArguments(), .. batch];
            var batchRows = await databaseService.Connection.QueryAsync<MessageRow>(sql, arguments).ConfigureAwait(false);

            foreach (var row in batchRows)
            {
                var remoteMessageId = RemoteMessageIdentity.TryCreate(
                    account.ProviderType,
                    row.ProviderMessageId,
                    row.RemoteFolderId,
                    row.ImapUidValidity == 0 ? row.FolderUidValidity : row.ImapUidValidity,
                    row.ImapUid);
                if (remoteMessageId is not null && seen.Add(remoteMessageId))
                    rows.Add((remoteMessageId, row.CreationDate));
            }
        }

        return rows
            .OrderBy(static row => row.Date)
            .ThenBy(static row => row.Id, StringComparer.Ordinal)
            .Select(static row => row.Id)
            .ToArray();
    }

    /// <summary>The server's cost of one mail and the AI pool, read at most once a minute unless a refresh is asked.</summary>
    private async Task<MailFlowEstimate?> GetFlowEstimateAsync(bool refresh, CancellationToken cancellationToken)
    {
        await _quotaGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && _cachedEstimate is not null && DateTime.UtcNow - _cachedEstimateAtUtc < QuotaCacheLifetime)
                return _cachedEstimate;

            try
            {
                var response = await apiClient.GetMailFlowEstimateAsync(cancellationToken).ConfigureAwait(false);
                if (response is { IsSuccess: true, Result: { } result }
                    && result.ApproximateMicroUsdPerMail >= 0 && result.PoolLimitMicroUsd >= 0 && result.PoolRemainingMicroUsd >= 0)
                {
                    _cachedEstimate = new MailFlowEstimate(result.ApproximateMicroUsdPerMail, result.PoolLimitMicroUsd, result.PoolRemainingMicroUsd);
                    _cachedEstimateAtUtc = DateTime.UtcNow;
                }
                else
                {
                    Logger.Warning("The mail flow estimate was refused: {ErrorCode}", response?.ErrorCode);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Logger.Warning(exception, "Could not read the mail flow estimate.");
            }

            return _cachedEstimate;
        }
        finally
        {
            _quotaGate.Release();
        }
    }

    private sealed record MailFlowEstimate(long ApproximateMicroUsdPerMail, long PoolLimitMicroUsd, long PoolRemainingMicroUsd);

    private async Task<MailAccount> RequireAccountAsync(Guid accountId)
    {
        var account = await accountService.GetAccountAsync(accountId).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The mail account no longer exists.");
        account.Preferences ??= new MailAccountPreferences { Id = Guid.NewGuid(), AccountId = accountId };
        return account;
    }

    private void NotifyChanged()
    {
        messenger.Send(new WinoIntelligenceAccessChanged());
        messenger.Send(new DailyBriefingStateChanged());
    }

    private static Dictionary<string, (bool SmartLabels, bool Briefing)> ToStoredChoices(IEnumerable<IntelligenceFolderChoice> choices)
        => choices
            .Where(static choice => choice.IsRead && !string.IsNullOrWhiteSpace(choice.RemoteFolderId))
            .GroupBy(static choice => choice.RemoteFolderId, StringComparer.Ordinal)
            .ToDictionary(
                static group => group.Key,
                static group => (group.Any(static choice => choice.SmartLabels), group.Any(static choice => choice.Briefing)),
                StringComparer.Ordinal);

    private static (bool SmartLabels, bool Briefing) DefaultChoice(SpecialFolderType type) => type switch
    {
        SpecialFolderType.Inbox => (true, true),
        SpecialFolderType.Sent => (false, true),
        _ => (false, false),
    };

    private static int FolderRank(SpecialFolderType type) => type switch
    {
        SpecialFolderType.Inbox => 0,
        SpecialFolderType.Sent => 1,
        _ => 2,
    };

    /// <summary>The folder's name, or its path when another offered folder has the same name.</summary>
    private static Dictionary<string, string> GetDisplayNames(IReadOnlyCollection<MailItemFolder> allFolders, IReadOnlyCollection<MailItemFolder> offered)
    {
        var byRemoteId = allFolders
            .Where(static folder => !string.IsNullOrWhiteSpace(folder.RemoteFolderId))
            .GroupBy(static folder => folder.RemoteFolderId, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        var duplicateNames = offered
            .GroupBy(static folder => folder.ResolvedDisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Where(static group => group.Count() > 1)
            .Select(static group => group.Key)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);

        return offered.ToDictionary(
            static folder => folder.RemoteFolderId,
            folder => duplicateNames.Contains(folder.ResolvedDisplayName) ? GetPath(folder, byRemoteId) : folder.ResolvedDisplayName,
            StringComparer.Ordinal);
    }

    private static string GetPath(MailItemFolder folder, IReadOnlyDictionary<string, MailItemFolder> byRemoteId)
    {
        var path = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        MailItemFolder? current = folder;

        while (current is not null && visited.Add(current.RemoteFolderId))
        {
            path.Push(current.ResolvedDisplayName);
            current = !string.IsNullOrWhiteSpace(current.ParentRemoteFolderId) &&
                      byRemoteId.TryGetValue(current.ParentRemoteFolderId, out var parent)
                ? parent
                : null;
        }

        return string.Join(" / ", path);
    }

    private sealed class MessageRow
    {
        public string ProviderMessageId { get; set; } = string.Empty;
        public DateTime CreationDate { get; set; }
        public uint ImapUid { get; set; }
        public uint ImapUidValidity { get; set; }
        public string RemoteFolderId { get; set; } = string.Empty;
        public uint FolderUidValidity { get; set; }
    }
}
