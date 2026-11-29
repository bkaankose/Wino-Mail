#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.MailItem;
using Wino.Services;

namespace Wino.Core.Services;

/// <summary>
/// A blocked sender is an ordinary mail filter of a recognizable shape, so it is listed, edited and deleted on the Mail
/// filters page like any other. A server rule is only created when the provider filters are already connected; any
/// failure there falls back to a filter Wino runs, so blocking never asks for consent.
/// </summary>
public sealed class SenderBlockService(
    IMailFilterService mailFilterService,
    IMailFilterProviderService providerFilters,
    IFolderService folderService,
    IAccountService accountService,
    IDatabaseService databaseService,
    IMessenger messenger) : ISenderBlockService
{
    private readonly ILogger _logger = Log.ForContext<SenderBlockService>();
    private readonly Lock _blockedLock = new();
    private Dictionary<Guid, HashSet<string>> _blocked = [];

    public async Task RefreshAsync()
    {
        var blocked = new Dictionary<Guid, HashSet<string>>();

        try
        {
            var accounts = await accountService.GetAccountsAsync().ConfigureAwait(false);
            foreach (var account in accounts)
            {
                var filters = await mailFilterService.GetFiltersAsync(account.Id).ConfigureAwait(false);
                var addresses = MailFilterShapes.BlockedAddresses(filters).ToHashSet(StringComparer.Ordinal);
                if (addresses.Count > 0)
                    blocked[account.Id] = addresses;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not load the blocked senders.");
            return;
        }

        lock (_blockedLock)
            _blocked = blocked;

        messenger.Send(new BlockedSendersChanged());
    }

    public bool IsBlocked(Guid accountId, string? address)
    {
        var normalized = MailFilterShapes.NormalizeAddress(address);
        if (normalized.Length == 0) return false;

        lock (_blockedLock)
            return _blocked.TryGetValue(accountId, out var addresses) && addresses.Contains(normalized);
    }

    public async Task<MailFilter?> GetBlockAsync(Guid accountId, string address)
    {
        var normalized = MailFilterShapes.NormalizeAddress(address);
        var filters = await mailFilterService.GetFiltersAsync(accountId).ConfigureAwait(false);

        return filters.FirstOrDefault(filter =>
            MailFilterShapes.TryGetBlockedAddress(filter, out var blocked)
            && MailFilterShapes.NormalizeAddress(blocked) == normalized);
    }

    public async Task<SenderBlockTarget> GetTargetAsync(MailAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        var inbox = await folderService.GetSpecialFolderByAccountIdAsync(account.Id, SpecialFolderType.Inbox).ConfigureAwait(false)
            ?? throw new UnavailableSpecialFolderException(SpecialFolderType.Inbox, account.Id);
        var deleted = await folderService.GetSpecialFolderByAccountIdAsync(account.Id, SpecialFolderType.Deleted).ConfigureAwait(false)
            ?? throw new UnavailableSpecialFolderException(SpecialFolderType.Deleted, account.Id);

        var runsOnServer = providerFilters.SupportsProviderFilters(account)
            && await providerFilters.IsProviderFiltersEnabledAsync(account.Id).ConfigureAwait(false);

        return new SenderBlockTarget(inbox, deleted, runsOnServer);
    }

    public async Task<SenderBlockResult> BlockAsync(MailAccount account, string address)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(address);

        address = address.Trim();
        var target = await GetTargetAsync(account).ConfigureAwait(false);
        var existing = await GetBlockAsync(account.Id, address).ConfigureAwait(false);

        if (existing != null)
        {
            if (existing.IsEnabled)
                return new SenderBlockResult(SenderBlockOutcome.AlreadyBlocked, existing.ManagementType == MailFilterManagementType.Provider);

            existing.IsEnabled = true;
            if (existing.ManagementType == MailFilterManagementType.Provider)
                await providerFilters.UpdateFilterAsync(account, existing).ConfigureAwait(false);
            else
                await mailFilterService.UpdateFilterAsync(existing).ConfigureAwait(false);

            await RefreshAsync().ConfigureAwait(false);
            return new SenderBlockResult(SenderBlockOutcome.Enabled, existing.ManagementType == MailFilterManagementType.Provider);
        }

        // Before every other filter of the account, so a filter that moves the mail elsewhere does not run first.
        var filters = await mailFilterService.GetFiltersAsync(account.Id).ConfigureAwait(false);
        var sequence = filters.Count == 0 ? 0 : filters.Min(filter => filter.Sequence) - 1;
        var block = MailFilterShapes.CreateSenderBlock(account.Id, address, target.Inbox.RemoteFolderId, target.Deleted.RemoteFolderId, sequence);

        if (target.RunsOnServer)
        {
            try
            {
                block.ManagementType = MailFilterManagementType.Provider;
                await providerFilters.CreateFilterAsync(account, block).ConfigureAwait(false);
                await RefreshAsync().ConfigureAwait(false);
                return new SenderBlockResult(SenderBlockOutcome.Blocked, true);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "The server rule for a blocked sender could not be created; Wino runs the block instead.");
                block = MailFilterShapes.CreateSenderBlock(account.Id, address, target.Inbox.RemoteFolderId, target.Deleted.RemoteFolderId, sequence);
            }
        }

        await mailFilterService.CreateFilterAsync(block).ConfigureAwait(false);
        await RefreshAsync().ConfigureAwait(false);
        return new SenderBlockResult(SenderBlockOutcome.Blocked, false);
    }

    public async Task UnblockAsync(MailAccount account, string address)
    {
        ArgumentNullException.ThrowIfNull(account);

        var block = await GetBlockAsync(account.Id, address).ConfigureAwait(false);
        if (block == null) return;

        // A server rule is removed on the server first; a failure there leaves the local copy in place.
        if (block.ManagementType == MailFilterManagementType.Provider)
            await providerFilters.DeleteFilterAsync(account, block).ConfigureAwait(false);
        else
            await mailFilterService.DeleteFilterAsync(block.Id).ConfigureAwait(false);

        await RefreshAsync().ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Guid>> GetInboxMailIdsFromAsync(MailAccount account, string address)
    {
        ArgumentNullException.ThrowIfNull(account);

        var mails = await databaseService.Connection.QueryAsync<MailCopy>(
            "SELECT MailCopy.* FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
            "WHERE MailItemFolder.MailAccountId = ? AND MailItemFolder.SpecialFolderType = ? AND MailCopy.IsDraft = 0 " +
            "AND LOWER(TRIM(MailCopy.FromAddress)) = ?",
            account.Id,
            (int)SpecialFolderType.Inbox,
            MailFilterShapes.NormalizeAddress(address)).ConfigureAwait(false);

        return mails.Select(mail => mail.UniqueId).Distinct().ToList();
    }
}
