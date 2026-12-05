using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Models.SharedMailboxes;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Services.Interfaces;

namespace Wino.Core.Services;

/// <summary>
/// Asks the account's synchronizer whether a mailbox can be opened, and stores it only after the server said yes.
/// The probe changes nothing on the server, so there is nothing to revert when storing fails.
/// </summary>
public sealed class SharedMailboxService(
    IFolderService folderService,
    IAccountService accountService,
    ISynchronizerFactory synchronizerFactory,
    IMailProviderRegistry providers,
    IMessenger messenger) : ISharedMailboxService
{
    private readonly ILogger _logger = Log.ForContext<SharedMailboxService>();

    // One add at a time, so two adds of the same address cannot both pass the duplicate check.
    private readonly SemaphoreSlim _addLock = new(1, 1);

    public Task<List<SharedMailbox>> GetSharedMailboxesAsync(Guid accountId)
        => folderService.GetSharedMailboxesAsync(accountId);

    public async Task<SharedMailboxAddResult> AddSharedMailboxAsync(Guid accountId, string address, string displayName, CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeAddress(address, out var normalizedAddress))
            return new SharedMailboxAddResult(SharedMailboxAddStatus.InvalidAddress);

        var account = await accountService.GetAccountAsync(accountId).ConfigureAwait(false);

        if (account == null)
            return new SharedMailboxAddResult(SharedMailboxAddStatus.Failed);

        if (!providers.GetTraits(account).SupportsSharedMailboxes)
            return new SharedMailboxAddResult(SharedMailboxAddStatus.NotSupported);

        await _addLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (IsSameAddress(account.Address, normalizedAddress))
                return new SharedMailboxAddResult(SharedMailboxAddStatus.OwnAddress);

            var aliases = await accountService.GetAccountAliasesAsync(accountId).ConfigureAwait(false);

            if (aliases.Any(alias => alias.Source != AliasSource.SharedMailbox && IsSameAddress(alias.AliasAddress, normalizedAddress)))
                return new SharedMailboxAddResult(SharedMailboxAddStatus.OwnAddress);

            var existingMailboxes = await folderService.GetSharedMailboxesAsync(accountId).ConfigureAwait(false);

            if (existingMailboxes.Any(mailbox => IsSameAddress(mailbox.Address, normalizedAddress)))
                return new SharedMailboxAddResult(SharedMailboxAddStatus.AlreadyAdded);

            var probe = await ProbeAsync(accountId, normalizedAddress, cancellationToken).ConfigureAwait(false);

            switch (probe.Status)
            {
                case SharedMailboxProbeStatus.NoAccess:
                    return new SharedMailboxAddResult(SharedMailboxAddStatus.NoAccess, ErrorMessage: probe.ErrorMessage);
                case SharedMailboxProbeStatus.NotSupported:
                    return new SharedMailboxAddResult(SharedMailboxAddStatus.NotSupported, ErrorMessage: probe.ErrorMessage);
                case SharedMailboxProbeStatus.Failed:
                    return new SharedMailboxAddResult(SharedMailboxAddStatus.Failed, ErrorMessage: probe.ErrorMessage);
            }

            if (string.IsNullOrWhiteSpace(probe.RootFolderId))
            {
                _logger.Warning("The server confirmed access to a shared mailbox of account {AccountId} but returned no folder root.", accountId);
                return new SharedMailboxAddResult(SharedMailboxAddStatus.Failed);
            }

            var mailbox = new SharedMailbox
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                Address = normalizedAddress,
                DisplayName = FirstNonEmpty(displayName, probe.DisplayName, normalizedAddress),
                RootFolderId = probe.RootFolderId,
                CreatedAtUtc = DateTime.UtcNow
            };

            if (!await StoreAsync(mailbox).ConfigureAwait(false))
                return new SharedMailboxAddResult(SharedMailboxAddStatus.Failed);

            _logger.Information("Added a shared mailbox to account {AccountId}.", accountId);

            if (account.IsMailAccessGranted)
            {
                messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
                {
                    AccountId = accountId,
                    Type = MailSynchronizationType.FullFolders
                }));
            }

            return new SharedMailboxAddResult(SharedMailboxAddStatus.Added, mailbox);
        }
        finally
        {
            _addLock.Release();
        }
    }

    public async Task RenameSharedMailboxAsync(Guid sharedMailboxId, string displayName)
    {
        var mailbox = await folderService.GetSharedMailboxAsync(sharedMailboxId).ConfigureAwait(false);

        if (mailbox == null)
            return;

        var newName = FirstNonEmpty(displayName, mailbox.Address);

        if (string.Equals(mailbox.DisplayName, newName, StringComparison.Ordinal))
            return;

        mailbox.DisplayName = newName;

        await folderService.UpdateSharedMailboxAsync(mailbox).ConfigureAwait(false);
        await accountService.UpdateSharedMailboxAliasSenderNameAsync(mailbox.AccountId, mailbox.Address, newName).ConfigureAwait(false);
    }

    public async Task RemoveSharedMailboxAsync(Guid sharedMailboxId)
    {
        var mailbox = await folderService.GetSharedMailboxAsync(sharedMailboxId).ConfigureAwait(false);

        if (mailbox == null)
            return;

        await folderService.DeleteSharedMailboxAsync(sharedMailboxId).ConfigureAwait(false);
        await accountService.RemoveSharedMailboxAliasAsync(mailbox.AccountId, mailbox.Address).ConfigureAwait(false);

        _logger.Information("Removed a shared mailbox from account {AccountId}.", mailbox.AccountId);
    }

    /// <summary>Stores the mailbox, its container and its alias; a failure part way removes what was stored.</summary>
    private async Task<bool> StoreAsync(SharedMailbox mailbox)
    {
        var isMailboxStored = false;

        try
        {
            await folderService.InsertSharedMailboxAsync(mailbox).ConfigureAwait(false);
            isMailboxStored = true;

            await accountService.AddSharedMailboxAliasAsync(mailbox.AccountId, mailbox.Address, mailbox.DisplayName).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Storing a shared mailbox of account {AccountId} failed.", mailbox.AccountId);

            if (isMailboxStored)
            {
                try
                {
                    await folderService.DeleteSharedMailboxAsync(mailbox.Id).ConfigureAwait(false);
                }
                catch (Exception cleanupException)
                {
                    _logger.Error(cleanupException, "Removing the partly stored shared mailbox of account {AccountId} failed.", mailbox.AccountId);
                }
            }

            return false;
        }
    }

    private async Task<SharedMailboxProbeResult> ProbeAsync(Guid accountId, string address, CancellationToken cancellationToken)
    {
        try
        {
            var synchronizer = await synchronizerFactory.GetAccountSynchronizerAsync(accountId).ConfigureAwait(false);

            if (synchronizer == null)
                return new SharedMailboxProbeResult(SharedMailboxProbeStatus.Failed);

            return await synchronizer.ProbeSharedMailboxAsync(address, cancellationToken).ConfigureAwait(false)
                ?? new SharedMailboxProbeResult(SharedMailboxProbeStatus.Failed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Probing a shared mailbox for account {AccountId} failed.", accountId);
            return new SharedMailboxProbeResult(SharedMailboxProbeStatus.Failed, ErrorMessage: ex.Message);
        }
    }

    private static bool TryNormalizeAddress(string address, out string normalizedAddress)
    {
        normalizedAddress = address?.Trim() ?? string.Empty;

        return normalizedAddress.Length > 0
            && MailAddress.TryCreate(normalizedAddress, out var parsed)
            && string.IsNullOrEmpty(parsed.DisplayName)
            && string.Equals(parsed.Address, normalizedAddress, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSameAddress(string first, string second)
        => string.Equals(first?.Trim(), second?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string FirstNonEmpty(params string[] values)
        => values.Select(value => value?.Trim()).FirstOrDefault(value => !string.IsNullOrEmpty(value));
}
