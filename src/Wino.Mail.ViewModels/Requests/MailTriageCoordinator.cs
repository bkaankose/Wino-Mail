#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reminders;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Requests;

/// <summary>
/// The triage operations that keep state on this device instead of on a server: they ask their question, change the
/// local state through its service and offer an undo. <see cref="WinoRequestCoordinator"/> routes them here, so every
/// entry point (menus, reader, shortcuts) behaves the same.
/// </summary>
public sealed class MailTriageCoordinator(
    IMailDialogService dialogService,
    IMailSnoozeService snoozeService,
    IAppLockService appLock,
    IIgnoredThreadService ignoredThreads,
    IFolderService folderService,
    IMailService mailService,
    IWinoRequestDelegator requestDelegator)
{
    private readonly ILogger _logger = Log.ForContext<MailTriageCoordinator>();

    public static bool IsTriageOperation(MailOperation operation)
        => operation is MailOperation.Snooze or MailOperation.Unsnooze or MailOperation.Ignore or MailOperation.StopIgnoring;

    /// <param name="showError">Shows a pipeline error the way every other mail operation shows it.</param>
    public async Task ExecuteAsync(MailOperationPreperationRequest request, Action<Exception> showError)
    {
        var mails = request.MailItems?.Where(mail => mail != null).ToList() ?? [];
        if (mails.Count == 0) return;

        if (appLock.AreActionsRefused)
        {
            dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, Translator.AppLock_ActionDenied, InfoBarMessageType.Warning);
            return;
        }

        try
        {
            switch (request.Action)
            {
                case MailOperation.Snooze:
                    await SnoozeAsync(mails, request.SnoozeUntilUtc, request.StartSnoozeAtCustomTime).ConfigureAwait(false);
                    break;
                case MailOperation.Unsnooze:
                    await snoozeService.UnsnoozeAsync(mails, MailSnoozeChangeReason.Unsnoozed).ConfigureAwait(false);
                    break;
                case MailOperation.Ignore:
                    await IgnoreAsync(mails, showError).ConfigureAwait(false);
                    break;
                case MailOperation.StopIgnoring:
                    foreach (var conversation in Conversations(mails))
                    {
                        await ignoredThreads.StopIgnoringAsync(conversation.AccountId, conversation.ThreadId).ConfigureAwait(false);
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Mail triage operation {Operation} failed.", request.Action);
            dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    private async Task SnoozeAsync(List<MailCopy> selectedMails, DateTime? knownUntilUtc, bool startAtCustomTime)
    {
        // The user's own replies and drafts travel with their conversation; they do not start a snooze of their own.
        var mails = selectedMails
            .Where(mail => !mail.IsDraft && mail.AssignedFolder?.SpecialFolderType is not
                (SpecialFolderType.Sent or SpecialFolderType.Draft or SpecialFolderType.Deleted or SpecialFolderType.Junk))
            .ToList();
        if (mails.Count == 0) return;

        var untilUtc = knownUntilUtc ?? await dialogService.ShowSnoozeDialogAsync(startAtCustomTime).ConfigureAwait(false);
        if (untilUtc is not { } until || until <= DateTime.UtcNow) return;

        var previous = mails
            .Select(snoozeService.Find)
            .OfType<MailSnooze>()
            .DistinctBy(row => row.Id)
            .Select(row => row.Clone())
            .ToList();

        var stored = await snoozeService.SnoozeAsync(mails, until).ConfigureAwait(false);
        if (stored.Count == 0) return;

        var backAt = SnoozePresets.FormatShort(until.ToLocalTime(), DateTime.Now);
        dialogService.InfoBarMessage(
            Translator.MailSnooze_InfoTitle,
            string.Format(Translator.MailSnooze_InfoMessage, backAt),
            InfoBarMessageType.Information,
            Translator.UndoActions_Button,
            () => _ = UndoSnoozeAsync(mails, previous));
    }

    private static List<(Guid AccountId, string ThreadId)> Conversations(IEnumerable<MailCopy> mails)
        => mails
            .Where(mail => !string.IsNullOrWhiteSpace(mail.ThreadId))
            .Select(mail => (AccountId: MailConversationIdentity.AccountId(mail), ThreadId: mail.ThreadId!))
            .Distinct()
            .ToList();

    /// <summary>
    /// Archives the conversation and marks it read through the request pipeline, and keeps a marker so the rule hook
    /// does the same with every later reply. The Archive folder is checked first, so a missing folder leaves no marker.
    /// </summary>
    private async Task IgnoreAsync(List<MailCopy> mails, Action<Exception> showError)
    {
        var conversations = Conversations(mails);
        if (conversations.Count == 0) return;

        foreach (var accountId in conversations.Select(conversation => conversation.AccountId).Distinct())
        {
            if (await folderService.GetSpecialFolderByAccountIdAsync(accountId, SpecialFolderType.Archive).ConfigureAwait(false) == null)
            {
                showError(new UnavailableSpecialFolderException(SpecialFolderType.Archive, accountId));
                return;
            }
        }

        var toArchive = new List<MailCopy>();
        foreach (var (accountId, threadId) in conversations)
        {
            await ignoredThreads.IgnoreAsync(accountId, threadId).ConfigureAwait(false);

            foreach (var uniqueId in await ignoredThreads.GetMailIdsToArchiveAsync(accountId, threadId).ConfigureAwait(false))
            {
                if (await mailService.GetSingleMailItemAsync(uniqueId).ConfigureAwait(false) is { } mail)
                    toArchive.Add(mail);
            }
        }

        // An ignored conversation does not come back from a snooze either.
        await snoozeService.UnsnoozeAsync(mails, MailSnoozeChangeReason.Dropped).ConfigureAwait(false);

        // If the server refuses the archive, the mails come back but the conversation stays ignored; the next reply is
        // archived by the rule hook, and Stop ignoring is the way out.
        var unread = toArchive.Where(mail => !mail.IsRead).ToList();
        if (unread.Count > 0)
        {
            var readResult = await requestDelegator.ExecuteWithResultAsync(new MailOperationPreperationRequest(MailOperation.MarkAsRead, unread)).ConfigureAwait(false);
            if (readResult.Error is { } readError) showError(readError);
        }

        if (toArchive.Count > 0)
        {
            var archiveResult = await requestDelegator.ExecuteWithResultAsync(new MailOperationPreperationRequest(MailOperation.Archive, toArchive)).ConfigureAwait(false);
            if (archiveResult.Error is { } archiveError)
            {
                showError(archiveError);
                return;
            }
        }

        var archivedIds = toArchive.Select(mail => mail.UniqueId).ToList();
        dialogService.InfoBarMessage(
            Translator.MailIgnore_InfoTitle,
            Translator.MailIgnore_InfoMessage,
            InfoBarMessageType.Information,
            Translator.MailOperation_StopIgnoring,
            () => _ = UndoIgnoreAsync(conversations, archivedIds, showError));
    }

    private async Task UndoIgnoreAsync(List<(Guid AccountId, string ThreadId)> conversations, List<Guid> archivedIds, Action<Exception> showError)
    {
        try
        {
            foreach (var (accountId, threadId) in conversations)
            {
                await ignoredThreads.StopIgnoringAsync(accountId, threadId).ConfigureAwait(false);
            }

            var archived = new List<MailCopy>();
            foreach (var uniqueId in archivedIds)
            {
                if (await mailService.GetSingleMailItemAsync(uniqueId).ConfigureAwait(false) is { AssignedFolder.SpecialFolderType: SpecialFolderType.Archive } mail)
                    archived.Add(mail);
            }

            if (archived.Count > 0)
            {
                var result = await requestDelegator.ExecuteWithResultAsync(new MailOperationPreperationRequest(MailOperation.UnArchive, archived)).ConfigureAwait(false);
                if (result.Error is { } error) showError(error);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Undoing an ignored conversation failed.");
        }
    }

    private async Task UndoSnoozeAsync(List<MailCopy> mails, List<MailSnooze> previous)
    {
        try
        {
            await snoozeService.UnsnoozeAsync(mails, MailSnoozeChangeReason.Unsnoozed).ConfigureAwait(false);

            if (previous.Count > 0)
                await snoozeService.RestoreAsync(previous).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Undoing a snooze failed.");
        }
    }
}
