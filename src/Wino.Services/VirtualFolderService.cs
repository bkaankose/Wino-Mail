#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Folders;

namespace Wino.Services;

public class VirtualFolderService(IDatabaseService databaseService,
                                  IMessenger messenger,
                                  IFolderService folderService,
                                  IAccountService accountService,
                                  IPreferencesService preferencesService) : BaseDatabaseService(databaseService, messenger), IVirtualFolderService
{
    private readonly IFolderService _folderService = folderService;
    private readonly IAccountService _accountService = accountService;
    private readonly IPreferencesService _preferencesService = preferencesService;
    private readonly ILogger _logger = Log.ForContext<VirtualFolderService>();

    public Task<List<VirtualFolderDefinition>> GetAllAsync() => LoadAsync(null);

    public async Task<VirtualFolderDefinition?> GetAsync(Guid id)
        => (await LoadAsync(id).ConfigureAwait(false)).FirstOrDefault();

    // Ids are read as text and parsed here: sqlite-net throws on a malformed Guid, and one bad row would otherwise
    // keep every virtual folder from loading. A bad row is skipped and logged.
    private async Task<List<VirtualFolderDefinition>> LoadAsync(Guid? id)
    {
        var folderRows = await Connection.QueryAsync<VirtualFolderRow>(
            $"SELECT * FROM {nameof(VirtualFolder)} ORDER BY [{nameof(VirtualFolder.Order)}], {nameof(VirtualFolder.Name)} COLLATE NOCASE")
            .ConfigureAwait(false);

        var folders = folderRows
            .Select(row => row.ToEntity(_logger))
            .OfType<VirtualFolder>()
            .Where(folder => id == null || folder.Id == id)
            .ToList();

        if (folders.Count == 0)
            return [];

        var conditions = (await Connection.QueryAsync<VirtualFolderConditionRow>($"SELECT * FROM {nameof(VirtualFolderCondition)}").ConfigureAwait(false))
            .Select(row => row.ToEntity(_logger)).OfType<VirtualFolderCondition>().ToList();
        var sources = (await Connection.QueryAsync<VirtualFolderSourceRow>($"SELECT * FROM {nameof(VirtualFolderSource)}").ConfigureAwait(false))
            .Select(row => row.ToEntity(_logger)).OfType<VirtualFolderSource>().ToList();
        var states = (await Connection.QueryAsync<VirtualFolderAccountStateRow>($"SELECT * FROM {nameof(VirtualFolderAccountState)}").ConfigureAwait(false))
            .Select(row => row.ToEntity(_logger)).OfType<VirtualFolderAccountState>().ToList();

        return folders.Select(folder => CreateDefinition(folder, conditions, sources, states)).ToList();
    }

    public async Task SaveAsync(VirtualFolderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var folder = definition.Folder;
        if (folder.Id == Guid.Empty)
            folder.Id = Guid.NewGuid();

        folder.Name = folder.Name?.Trim() ?? string.Empty;
        folder.FolderNameMatch = string.IsNullOrWhiteSpace(folder.FolderNameMatch) ? null : folder.FolderNameMatch.Trim();

        await Connection.RunInTransactionAsync(connection =>
        {
            var exists = connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM {nameof(VirtualFolder)} WHERE {nameof(VirtualFolder.Id)} = ?", folder.Id) > 0;

            if (!exists)
            {
                folder.Order = connection.ExecuteScalar<int>($"SELECT COALESCE(MAX([{nameof(VirtualFolder.Order)}]), -1) FROM {nameof(VirtualFolder)}") + 1;
                connection.Insert(folder, typeof(VirtualFolder));
            }
            else
            {
                connection.Update(folder, typeof(VirtualFolder));
            }

            connection.Execute($"DELETE FROM {nameof(VirtualFolderCondition)} WHERE {nameof(VirtualFolderCondition.VirtualFolderId)} = ?", folder.Id);
            connection.Execute($"DELETE FROM {nameof(VirtualFolderSource)} WHERE {nameof(VirtualFolderSource.VirtualFolderId)} = ?", folder.Id);

            var order = 0;
            foreach (var condition in definition.Conditions)
            {
                condition.Id = Guid.NewGuid();
                condition.VirtualFolderId = folder.Id;
                condition.Order = order++;
                condition.Value = condition.Value?.Trim() ?? string.Empty;
                connection.Insert(condition, typeof(VirtualFolderCondition));
            }

            foreach (var source in definition.Sources)
            {
                source.Id = Guid.NewGuid();
                source.VirtualFolderId = folder.Id;
                connection.Insert(source, typeof(VirtualFolderSource));
            }
        }).ConfigureAwait(false);

        ReportUIChange(new VirtualFoldersChanged());
    }

    public async Task DeleteAsync(Guid id)
    {
        await Connection.RunInTransactionAsync(connection =>
        {
            connection.Execute($"DELETE FROM {nameof(VirtualFolderCondition)} WHERE {nameof(VirtualFolderCondition.VirtualFolderId)} = ?", id);
            connection.Execute($"DELETE FROM {nameof(VirtualFolderSource)} WHERE {nameof(VirtualFolderSource.VirtualFolderId)} = ?", id);
            connection.Execute($"DELETE FROM {nameof(VirtualFolderAccountState)} WHERE {nameof(VirtualFolderAccountState.VirtualFolderId)} = ?", id);
            connection.Delete<VirtualFolder>(id);
        }).ConfigureAwait(false);

        if (_preferencesService.StartupEntityId == id)
        {
            var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
            var firstAccount = accounts.FirstOrDefault(account => account.IsMailAccessGranted);

            // A combined group stands for its members in the startup item setting.
            _preferencesService.StartupEntityId = firstAccount?.MergedInbox is { CombineFolders: true } group ? group.Id : firstAccount?.Id;
        }

        ReportUIChange(new VirtualFoldersChanged());
    }

    public async Task UpdateOrderAsync(IReadOnlyList<Guid> orderedIds)
    {
        if (orderedIds == null || orderedIds.Count == 0)
            return;

        await Connection.RunInTransactionAsync(connection =>
        {
            for (var index = 0; index < orderedIds.Count; index++)
            {
                connection.Execute($"UPDATE {nameof(VirtualFolder)} SET [{nameof(VirtualFolder.Order)}] = ? WHERE {nameof(VirtualFolder.Id)} = ?", index, orderedIds[index]);
            }
        }).ConfigureAwait(false);

        ReportUIChange(new VirtualFoldersChanged());
    }

    public async Task SetAccountStateAsync(Guid virtualFolderId, Guid accountId, bool isHidden, bool isInFolderList, int pinnedIndex)
    {
        await Connection.RunInTransactionAsync(connection =>
        {
            connection.Execute(
                $"DELETE FROM {nameof(VirtualFolderAccountState)} WHERE {nameof(VirtualFolderAccountState.VirtualFolderId)} = ? AND {nameof(VirtualFolderAccountState.AccountId)} = ?",
                virtualFolderId,
                accountId);

            if (!isHidden && !isInFolderList)
                return;

            connection.Insert(new VirtualFolderAccountState
            {
                Id = Guid.NewGuid(),
                VirtualFolderId = virtualFolderId,
                AccountId = accountId,
                IsHidden = isHidden,
                IsInFolderList = isInFolderList,
                PinnedIndex = Math.Max(0, pinnedIndex)
            }, typeof(VirtualFolderAccountState));
        }).ConfigureAwait(false);

        ReportUIChange(new VirtualFoldersChanged());
    }

    public async Task ResetAccountStatesAsync(Guid accountId)
    {
        var removed = await Connection.ExecuteAsync(
            $"DELETE FROM {nameof(VirtualFolderAccountState)} WHERE {nameof(VirtualFolderAccountState.AccountId)} = ?",
            accountId).ConfigureAwait(false);

        if (removed > 0)
            ReportUIChange(new VirtualFoldersChanged());
    }

    public async Task<VirtualFolderResolution> ResolveAsync(VirtualFolderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var resolutions = await ResolveAllAsync([definition]).ConfigureAwait(false);
        return resolutions.TryGetValue(definition.Folder.Id, out var resolution) ? resolution : VirtualFolderResolution.Empty;
    }

    public async Task<Dictionary<Guid, VirtualFolderResolution>> ResolveAllAsync(IReadOnlyList<VirtualFolderDefinition> definitions)
    {
        var result = new Dictionary<Guid, VirtualFolderResolution>();

        if (definitions == null || definitions.Count == 0)
            return result;

        var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
        var mailAccounts = accounts.Where(account => account.IsMailAccessGranted).ToList();
        var accountsById = accounts.ToDictionary(account => account.Id);
        var foldersByAccount = new Dictionary<Guid, List<MailItemFolder>>();

        async Task<List<MailItemFolder>> GetAccountFoldersAsync(Guid accountId)
        {
            if (!foldersByAccount.TryGetValue(accountId, out var folders))
            {
                folders = await _folderService.GetFoldersAsync(accountId).ConfigureAwait(false) ?? [];
                foldersByAccount[accountId] = folders;
            }

            return folders;
        }

        foreach (var definition in definitions)
        {
            var folder = definition.Folder;
            var accountIds = folder.IsAllAccounts
                ? mailAccounts.Select(account => account.Id).ToList()
                : definition.Sources
                    .Where(source => source.FolderId == null && accountsById.TryGetValue(source.AccountId, out var account) && account.IsMailAccessGranted)
                    .Select(source => source.AccountId)
                    .Distinct()
                    .ToList();

            var resolvedFolders = new List<MailItemFolder>();
            var missingSources = new List<VirtualFolderMissingSource>();

            if (folder.SourceKind == VirtualFolderSourceKind.PickedFolders)
            {
                foreach (var source in definition.Sources.Where(source => source.FolderId != null && accountIds.Contains(source.AccountId)))
                {
                    var accountFolders = await GetAccountFoldersAsync(source.AccountId).ConfigureAwait(false);
                    var picked = accountFolders.Find(candidate => candidate.Id == source.FolderId);

                    if (picked is { IsSelectable: true })
                    {
                        resolvedFolders.Add(picked);
                    }
                    else
                    {
                        var accountName = accountsById.TryGetValue(source.AccountId, out var account) ? account.Name : string.Empty;
                        missingSources.Add(new VirtualFolderMissingSource(source.FolderName ?? string.Empty, accountName ?? string.Empty));
                    }
                }
            }
            else
            {
                foreach (var accountId in accountIds)
                {
                    var accountFolders = await GetAccountFoldersAsync(accountId).ConfigureAwait(false);
                    resolvedFolders.AddRange(SelectFolders(folder, accountFolders));
                }
            }

            result[folder.Id] = new VirtualFolderResolution(
                resolvedFolders.DistinctBy(candidate => candidate.Id).ToList(),
                accountIds,
                missingSources);
        }

        return result;
    }

    /// <summary>The folders of one account that a virtual folder of a non-picked kind searches.</summary>
    private static IEnumerable<MailItemFolder> SelectFolders(VirtualFolder folder, List<MailItemFolder> accountFolders)
    {
        var selectable = accountFolders.Where(candidate => candidate.IsSelectable).ToList();

        switch (folder.SourceKind)
        {
            case VirtualFolderSourceKind.Inbox:
                return selectable.Where(candidate => candidate.SpecialFolderType == SpecialFolderType.Inbox);
            case VirtualFolderSourceKind.Sent:
                return selectable.Where(candidate => candidate.SpecialFolderType == SpecialFolderType.Sent);
            case VirtualFolderSourceKind.Archive:
                return selectable.Where(candidate => candidate.SpecialFolderType == SpecialFolderType.Archive);
            case VirtualFolderSourceKind.AllFolders:
                return selectable.Where(candidate => folder.IncludeJunkDeletedDrafts || !IsJunkDeletedOrDraft(candidate));
            case VirtualFolderSourceKind.NamedFolders:
                return SelectNamedFolders(folder, accountFolders, selectable);
            default:
                return [];
        }
    }

    private static IEnumerable<MailItemFolder> SelectNamedFolders(VirtualFolder folder, List<MailItemFolder> accountFolders, List<MailItemFolder> selectable)
    {
        var name = folder.FolderNameMatch?.Trim();

        if (string.IsNullOrEmpty(name))
            return [];

        var matches = accountFolders
            .Where(candidate => string.Equals(candidate.FolderName?.Trim(), name, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(candidate.DisplayName?.Trim(), name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var result = new List<MailItemFolder>(matches);

        if (folder.IncludeSubfolders)
        {
            var childrenByParent = accountFolders
                .Where(candidate => !string.IsNullOrEmpty(candidate.ParentRemoteFolderId))
                .GroupBy(candidate => candidate.ParentRemoteFolderId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var pending = new Queue<MailItemFolder>(matches);
            var visited = new HashSet<Guid>(matches.Select(match => match.Id));

            while (pending.Count > 0)
            {
                var parent = pending.Dequeue();

                if (string.IsNullOrEmpty(parent.RemoteFolderId) || !childrenByParent.TryGetValue(parent.RemoteFolderId, out var children))
                    continue;

                foreach (var child in children.Where(child => visited.Add(child.Id)))
                {
                    result.Add(child);
                    pending.Enqueue(child);
                }
            }
        }

        var selectableIds = selectable.Select(candidate => candidate.Id).ToHashSet();

        return result.Where(candidate => selectableIds.Contains(candidate.Id)
                                         && (folder.IncludeJunkDeletedDrafts || !IsJunkDeletedOrDraft(candidate)));
    }

    private static bool IsJunkDeletedOrDraft(MailItemFolder folder)
        => folder.SpecialFolderType is SpecialFolderType.Junk or SpecialFolderType.Deleted or SpecialFolderType.Draft;

    private static VirtualFolderDefinition CreateDefinition(
        VirtualFolder folder,
        List<VirtualFolderCondition> conditions,
        List<VirtualFolderSource> sources,
        List<VirtualFolderAccountState> states)
        => new(folder,
               conditions.Where(condition => condition.VirtualFolderId == folder.Id).OrderBy(condition => condition.Order).ToList(),
               sources.Where(source => source.VirtualFolderId == folder.Id).ToList(),
               states.Where(state => state.VirtualFolderId == folder.Id).ToList());

    private static bool TryParseId(string? text, string table, string column, ILogger logger, out Guid id)
    {
        if (Guid.TryParse(text, out id) && id != Guid.Empty)
            return true;

        logger.Warning("Skipped a {Table} row with an unreadable {Column} {Value}.", table, column, text);
        return false;
    }

    private static bool TryParseOptionalId(string? text, string table, string column, ILogger logger, out Guid? id)
    {
        id = null;
        if (string.IsNullOrEmpty(text))
            return true;

        if (!TryParseId(text, table, column, logger, out var parsed))
            return false;

        id = parsed;
        return true;
    }

    private sealed class VirtualFolderRow
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public AccountGroupIcon Icon { get; set; }
        public string? TextColorHex { get; set; }
        public string? BackgroundColorHex { get; set; }
        public int Order { get; set; }
        public bool IsAllAccounts { get; set; }
        public VirtualFolderSourceKind SourceKind { get; set; }
        public string? FolderNameMatch { get; set; }
        public bool IncludeSubfolders { get; set; }
        public bool IncludeJunkDeletedDrafts { get; set; }
        public MailFilterMatchMode MatchMode { get; set; }

        public VirtualFolder? ToEntity(ILogger logger)
            => TryParseId(Id, nameof(VirtualFolder), nameof(Id), logger, out var id)
                ? new VirtualFolder
                {
                    Id = id,
                    Name = Name ?? string.Empty,
                    Icon = Icon,
                    TextColorHex = TextColorHex,
                    BackgroundColorHex = BackgroundColorHex,
                    Order = Order,
                    IsAllAccounts = IsAllAccounts,
                    SourceKind = SourceKind,
                    FolderNameMatch = FolderNameMatch,
                    IncludeSubfolders = IncludeSubfolders,
                    IncludeJunkDeletedDrafts = IncludeJunkDeletedDrafts,
                    MatchMode = MatchMode
                }
                : null;
    }

    private sealed class VirtualFolderConditionRow
    {
        public string? Id { get; set; }
        public string? VirtualFolderId { get; set; }
        public int Order { get; set; }
        public MailFilterConditionField Field { get; set; }
        public MailFilterConditionOperator Operator { get; set; }
        public string? Value { get; set; }

        public VirtualFolderCondition? ToEntity(ILogger logger)
            => TryParseId(Id, nameof(VirtualFolderCondition), nameof(Id), logger, out var id) &&
               TryParseId(VirtualFolderId, nameof(VirtualFolderCondition), nameof(VirtualFolderId), logger, out var virtualFolderId)
                ? new VirtualFolderCondition
                {
                    Id = id,
                    VirtualFolderId = virtualFolderId,
                    Order = Order,
                    Field = Field,
                    Operator = Operator,
                    Value = Value ?? string.Empty
                }
                : null;
    }

    private sealed class VirtualFolderSourceRow
    {
        public string? Id { get; set; }
        public string? VirtualFolderId { get; set; }
        public string? AccountId { get; set; }
        public string? FolderId { get; set; }
        public string? FolderName { get; set; }

        public VirtualFolderSource? ToEntity(ILogger logger)
            => TryParseId(Id, nameof(VirtualFolderSource), nameof(Id), logger, out var id) &&
               TryParseId(VirtualFolderId, nameof(VirtualFolderSource), nameof(VirtualFolderId), logger, out var virtualFolderId) &&
               TryParseId(AccountId, nameof(VirtualFolderSource), nameof(AccountId), logger, out var accountId) &&
               TryParseOptionalId(FolderId, nameof(VirtualFolderSource), nameof(FolderId), logger, out var folderId)
                ? new VirtualFolderSource
                {
                    Id = id,
                    VirtualFolderId = virtualFolderId,
                    AccountId = accountId,
                    FolderId = folderId,
                    FolderName = FolderName
                }
                : null;
    }

    private sealed class VirtualFolderAccountStateRow
    {
        public string? Id { get; set; }
        public string? VirtualFolderId { get; set; }
        public string? AccountId { get; set; }
        public bool IsHidden { get; set; }
        public bool IsInFolderList { get; set; }
        public int PinnedIndex { get; set; }

        public VirtualFolderAccountState? ToEntity(ILogger logger)
            => TryParseId(Id, nameof(VirtualFolderAccountState), nameof(Id), logger, out var id) &&
               TryParseId(VirtualFolderId, nameof(VirtualFolderAccountState), nameof(VirtualFolderId), logger, out var virtualFolderId) &&
               TryParseId(AccountId, nameof(VirtualFolderAccountState), nameof(AccountId), logger, out var accountId)
                ? new VirtualFolderAccountState
                {
                    Id = id,
                    VirtualFolderId = virtualFolderId,
                    AccountId = accountId,
                    IsHidden = IsHidden,
                    IsInFolderList = IsInFolderList,
                    PinnedIndex = PinnedIndex
                }
                : null;
    }
}
