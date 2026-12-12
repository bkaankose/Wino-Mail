#nullable enable
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MimeKit;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Extensions;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;
using Wino.Services.Organizations;

namespace Wino.Core.Services;

/// <summary>
/// Sends the drafts of the local send-later queue when their time comes, and those that came while Wino was closed
/// after the account's next successful synchronization. Each draft is sent once: a failure marks its row and leaves
/// the draft, and nothing is retried.
/// </summary>
public sealed class ScheduledSendDispatcher
{
    private readonly ILogger _logger = Log.ForContext<ScheduledSendDispatcher>();
    private readonly IScheduledSendService _scheduledSends;
    private readonly IMailService _mailService;
    private readonly IMimeFileService _mimeFileService;
    private readonly IFolderService _folderService;
    private readonly IAccountService _accountService;
    private readonly IWinoRequestDelegator _requestDelegator;
    private readonly ISynchronizerFactory _synchronizerFactory;
    private readonly IAppLockService _appLockService;
    private readonly IMessenger _messenger;
    private readonly IOrganizationPolicyProvider? _organizationPolicy;

    // Rows whose send is queued and not yet reported, so a synchronization that completes meanwhile does not send them again.
    private readonly ConcurrentDictionary<Guid, byte> _inFlight = new();
    private int _started;

    public ScheduledSendDispatcher(IScheduledSendService scheduledSends,
                                   IMailService mailService,
                                   IMimeFileService mimeFileService,
                                   IFolderService folderService,
                                   IAccountService accountService,
                                   IWinoRequestDelegator requestDelegator,
                                   ISynchronizerFactory synchronizerFactory,
                                   IAppLockService appLockService,
                                   IMessenger messenger,
                                   IOrganizationPolicyProvider? organizationPolicy = null)
    {
        _scheduledSends = scheduledSends;
        _mailService = mailService;
        _mimeFileService = mimeFileService;
        _folderService = folderService;
        _accountService = accountService;
        _requestDelegator = requestDelegator;
        _synchronizerFactory = synchronizerFactory;
        _appLockService = appLockService;
        _messenger = messenger;
        _organizationPolicy = organizationPolicy;
    }

    public async Task StartAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;

        _messenger.Register<ScheduledSendDispatcher, ScheduledSendChanged>(this, static (dispatcher, message) => dispatcher.OnScheduledSendChanged(message));
        _messenger.Register<ScheduledSendDispatcher, AccountSynchronizationCompleted>(this, static (dispatcher, message) => dispatcher.OnSynchronizationCompleted(message));
        _messenger.Register<ScheduledSendDispatcher, ScheduledSendAttempted>(this, static (dispatcher, message) => dispatcher.OnAttempted(message));

        await _scheduledSends.InitializeAsync().ConfigureAwait(false);
        await _scheduledSends.RemoveOrphansAsync().ConfigureAwait(false);
    }

    private void OnScheduledSendChanged(ScheduledSendChanged message)
    {
        if (message.Reason != ScheduledSendChangeReason.Due) return;

        foreach (var accountId in message.Rows.Select(row => row.MailAccountId).Distinct())
        {
            _ = SendDueAsync(accountId);
        }
    }

    private void OnSynchronizationCompleted(AccountSynchronizationCompleted message)
    {
        if (message.Result != SynchronizationCompletedState.Success) return;

        _ = SendDueAsync(message.AccountId);
    }

    private void OnAttempted(ScheduledSendAttempted message)
        => _ = SettleAsync(message);

    private async Task SettleAsync(ScheduledSendAttempted message)
    {
        try
        {
            if (message.Succeeded)
            {
                await _scheduledSends.CompleteAsync(message.ScheduledSendId).ConfigureAwait(false);
            }
            else
            {
                await FailAsync(message.ScheduledSendId, message.Error ?? string.Empty).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not record the result of scheduled send {ScheduledSendId}.", message.ScheduledSendId);
        }
        finally
        {
            _inFlight.TryRemove(message.ScheduledSendId, out _);
        }
    }

    private async Task SendDueAsync(Guid accountId)
    {
        try
        {
            var due = await _scheduledSends.GetDueAsync(accountId).ConfigureAwait(false);
            if (due.Count == 0) return;

            var synchronizer = await _synchronizerFactory.GetAccountSynchronizerAsync(accountId).ConfigureAwait(false);

            foreach (var row in due)
            {
                if (synchronizer?.HasPendingOperation(row.MailUniqueId) == true || !_inFlight.TryAdd(row.Id, 0))
                    continue;

                try
                {
                    if (!await SendAsync(row).ConfigureAwait(false))
                        _inFlight.TryRemove(row.Id, out _);
                }
                catch (Exception ex)
                {
                    _inFlight.TryRemove(row.Id, out _);
                    _logger.Error(ex, "Could not queue scheduled send {ScheduledSendId}.", row.Id);
                    await FailAsync(row.Id, ex.Message).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not send the due scheduled drafts of account {AccountId}.", accountId);
        }
    }

    /// <summary>Queues the send of one row; false when the row was marked failed instead.</summary>
    private async Task<bool> SendAsync(ScheduledSend row)
    {
        var draft = await _mailService.GetSingleMailItemAsync(row.MailUniqueId).ConfigureAwait(false);
        if (draft == null || !draft.IsDraft)
        {
            await _scheduledSends.CancelAsync(row.MailUniqueId).ConfigureAwait(false);
            return false;
        }

        if (draft.IsLocalDraft || draft.AssignedAccount is not { } account || draft.AssignedFolder is not { } draftFolder)
        {
            await FailAsync(row.Id, "The draft is not on the server.").ConfigureAwait(false);
            return false;
        }

        var mime = (await _mimeFileService.GetMimeMessageInformationAsync(draft.FileId, account.Id).ConfigureAwait(false))?.MimeMessage;
        if (mime == null)
        {
            await FailAsync(row.Id, "The draft's message could not be read.").ConfigureAwait(false);
            return false;
        }

        var alias = await ResolveSendingAliasAsync(account.Id, mime).ConfigureAwait(false);
        var sentFolder = await _folderService.GetSpecialFolderInMailboxAsync(draftFolder, SpecialFolderType.Sent).ConfigureAwait(false);
        if (alias == null || sentFolder == null)
        {
            await FailAsync(row.Id, alias == null ? "The account has no sending address." : "The account has no Sent folder.").ConfigureAwait(false);
            return false;
        }

        // The draft keeps the time it was written; recipients see when it was sent.
        mime.Date = DateTimeOffset.Now;

        // Wino Business: the footer in force when the queue sends is the one added.
        if (_organizationPolicy?.Current is { Footer: not null } organization)
        {
            var ownAddresses = (await _accountService.GetAccountAliasesAsync(account.Id).ConfigureAwait(false) ?? [])
                .Select(item => item.AliasAddress)
                .Where(address => !string.IsNullOrWhiteSpace(address))
                .ToList();
            OrganizationFooter.TryApply(mime, organization, ownAddresses);
        }

        var request = new SendDraftPreparationRequest(draft, alias, sentFolder, draftFolder, account.Preferences,
                                                      mime.GetBase64MimeMessage(), ScheduledSendId: row.Id);

        using (_appLockService.AllowActionsWhileLocked())
        {
            await _requestDelegator.ExecuteAsync(request).ConfigureAwait(false);
        }

        _logger.Information("Queued scheduled send {ScheduledSendId} of draft {MailUniqueId}.", row.Id, row.MailUniqueId);
        return true;
    }

    private async Task<MailAccountAlias?> ResolveSendingAliasAsync(Guid accountId, MimeMessage message)
    {
        var from = message.From.Mailboxes.FirstOrDefault()?.Address;
        if (!string.IsNullOrWhiteSpace(from))
        {
            var aliases = await _accountService.GetAccountAliasesAsync(accountId).ConfigureAwait(false);
            if (aliases?.FirstOrDefault(alias => string.Equals(alias.AliasAddress, from, StringComparison.OrdinalIgnoreCase)) is { } match)
                return match;
        }

        return await _accountService.GetPrimaryAccountAliasAsync(accountId).ConfigureAwait(false);
    }

    private async Task FailAsync(Guid scheduledSendId, string error)
    {
        await _scheduledSends.MarkFailedAsync(scheduledSendId, error).ConfigureAwait(false);
        _messenger.Send(new InfoBarMessageRequested(InfoBarMessageType.Error, Translator.SendLater_FailedTitle, Translator.SendLater_FailedMessage));
    }
}
