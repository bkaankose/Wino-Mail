using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Platform.Linux.Notifications;

/// <summary>
/// Shows the notification of a snoozed conversation when its time comes (Windows MailSnoozeToastScheduler). Linux has no
/// freedesktop scheduler for notifications, so, like the calendar and task reminder pollers, it fires only while Wino
/// runs (also in the background after sign-in): the snooze service raises the Woke change and this shows it. A time that
/// passed while Wino was closed brings the conversation back in the Back from snooze group without a notification.
/// A follow-up reminder ("Remind me if no reply") wakes through the same change and gets the No reply yet notification
/// of the sent message instead.
/// </summary>
public sealed class LinuxMailSnoozeNotifier(IMailSnoozeService snoozeService, INotificationBuilder notificationBuilder, IMessenger messenger)
    : IRecipient<MailSnoozeChanged>
{
    private int _started;

    public async Task StartAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) messenger.Register(this);
        try
        {
            await snoozeService.InitializeAsync().ConfigureAwait(false);
            // Conversations moved or deleted on another device while Wino was closed leave no Back from snooze entry.
            await snoozeService.RemoveOrphansAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Could not load the snoozed conversations.");
        }
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _started, 0) == 1) messenger.Unregister<MailSnoozeChanged>(this);
    }

    public void Receive(MailSnoozeChanged message)
    {
        if (message.Reason != MailSnoozeChangeReason.Woke) return;
        _ = NotifyAsync(message.Rows);
    }

    /// <summary>
    /// One notification per woken conversation, for its newest mail outside Sent, Drafts, Deleted and Junk; a follow-up
    /// reminder notifies for the newest mail of its conversation including Sent.
    /// </summary>
    public async Task NotifyAsync(IReadOnlyList<MailSnooze> rows)
    {
        if (notificationBuilder is not LinuxNotificationBuilder builder) return;
        foreach (var row in rows)
        {
            var isFollowUp = row.Kind == MailSnoozeKind.FollowUp;
            try
            {
                if (await snoozeService.GetRepresentativeMailIdAsync(row).ConfigureAwait(false) is not { } mailUniqueId) continue;
                if (isFollowUp) await builder.CreateMailFollowUpNotificationAsync(mailUniqueId, $"mail-followup-{row.Id:N}").ConfigureAwait(false);
                else await builder.CreateMailSnoozeWakeNotificationAsync(mailUniqueId).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning(exception, isFollowUp
                    ? "Could not show the no-reply notification of a follow-up."
                    : "Could not show the notification of a conversation back from snooze.");
            }
        }
    }
}
