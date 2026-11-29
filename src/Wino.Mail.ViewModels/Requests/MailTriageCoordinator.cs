#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reminders;

namespace Wino.Mail.ViewModels.Requests;

/// <summary>
/// The triage operations that keep state on this device instead of on a server: they ask their question, change the
/// local state through its service and offer an undo. <see cref="WinoRequestCoordinator"/> routes them here, so every
/// entry point (menus, reader, shortcuts) behaves the same.
/// </summary>
public sealed class MailTriageCoordinator(
    IMailDialogService dialogService,
    IMailSnoozeService snoozeService,
    IAppLockService appLock)
{
    private readonly ILogger _logger = Log.ForContext<MailTriageCoordinator>();

    public static bool IsTriageOperation(MailOperation operation)
        => operation is MailOperation.Snooze or MailOperation.Unsnooze;

    public async Task ExecuteAsync(MailOperationPreperationRequest request)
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
