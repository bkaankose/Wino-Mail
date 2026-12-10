using System;
using System.Globalization;
using System.Threading.Tasks;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.MailItem;
using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.MacOS.Views.Dialogs;
using Wino.Services.Interfaces;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The questions behind Snooze, Send later, Remind me if no reply and Block sender (Windows SnoozeMailDialog and BlockSenderDialog).</summary>
public sealed partial class AppKitDialogService
{
    // The typed-time box reads dates with the local model when AI Features are on.
    private ILocalAiService? LocalAi => services?.GetService<ILocalAiService>();

    public Task<DateTime?> ShowSnoozeDialogAsync(bool startAtCustomTime)
        => PresentAsync(window => new SnoozeMailSheet(startAtCustomTime, localAi: LocalAi).PresentAsync(window));

    public Task<DateTime?> ShowSendLaterDialogAsync()
        => PresentAsync(window => new SnoozeMailSheet(false, Translator.SendLater_DialogTitle, Translator.SendLater_DialogConfirm, localAi: LocalAi).PresentAsync(window));

    public Task<DateTime?> ShowFollowUpDialogAsync(bool startAtCustomTime)
        => PresentAsync(window => new SnoozeMailSheet(startAtCustomTime, Translator.MailFollowUp_DialogTitle, Translator.MailFollowUp_DialogPrimaryButton, isFollowUp: true, localAi: LocalAi).PresentAsync(window));

    /// <summary>
    /// An alert sheet: where the sender's new mail goes, who runs the block, and the "also move" checkbox. Block sender
    /// is the first, default button.
    /// </summary>
    public async Task<BlockSenderConfirmation> ShowBlockSenderDialogAsync(string address, string deletedFolderName, bool runsOnServer)
    {
        var title = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogTitle, address);
        var message = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DialogMessage, deletedFolderName);
        var scope = runsOnServer ? Translator.BlockSender_RunsOnServer : Translator.BlockSender_RunsInWino;
        var moveExisting = false;

        var result = await AlertAsync(title, $"{message}\n\n{scope}", [Translator.MailOperation_BlockSender, Translator.Buttons_Cancel],
            style: NSAlertStyle.Warning,
            configure: alert =>
            {
                alert.ShowsSuppressionButton = true;
                alert.SuppressionButton.Title = string.Format(CultureInfo.CurrentCulture, Translator.BlockSender_DeleteExisting, deletedFolderName);
                alert.SuppressionButton.State = NSCellStateValue.Off;
            },
            completed: alert => moveExisting = alert.SuppressionButton?.State == NSCellStateValue.On);

        var confirmed = result == 0;
        return new BlockSenderConfirmation(confirmed, confirmed && moveExisting);
    }
}
