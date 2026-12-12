#nullable enable
using System;
using System.Linq;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Models.Notifications;

/// <summary>The text of one mail notification after the account's privacy level was applied.</summary>
/// <param name="Title">Sender, or the generic "new mail" title when the privacy level hides everything.</param>
/// <param name="Subtitle">Subject, when the privacy level shows it.</param>
/// <param name="Body">Preview text, when the privacy level shows it.</param>
public sealed record MailNotificationText(string Title, string? Subtitle, string? Body);

/// <summary>
/// What a notification says and when it is shown (the Windows NotificationBuilder rules), shared by every
/// platform builder so the Apple and Android notifications cannot drift: the notification scope, the privacy
/// level text, the summary threshold, the configured mail actions and the calendar reminder text.
/// </summary>
public static class NotificationContentRules
{
    /// <summary>More new mails than this in one batch show one "N new messages" summary instead.</summary>
    public const int MaxIndividualMailNotifications = 3;

    /// <summary>
    /// Whether a new mail is in the folders the settings cover. A shared mailbox (Outlook) or a folder another user
    /// shares (IMAP) is covered only while shared mailboxes are included, and then like the user's own folders: its
    /// Inbox as an inbox, its other folders as custom folders.
    /// </summary>
    public static bool IsWithinNotificationScope(MailCopy mailItem, EffectiveMailNotificationSettings settings)
    {
        var folder = mailItem.AssignedFolder;
        var sharedFolder = folder is not null && (folder.IsInSharedMailbox || folder.Scope != MailFolderScope.Personal) ? folder : null;

        if (sharedFolder is not null && !settings.IncludeSharedMailboxes) return false;
        if (settings.Scope == MailNotificationScope.AllFolders) return true;

        bool isInbox;
        bool isCustomFolder;

        if (sharedFolder is not null)
        {
            // An IMAP folder another user shares has no role; that user's INBOX is the one named so.
            isInbox = sharedFolder.RoleInMailbox == SpecialFolderType.Inbox
                || (!sharedFolder.IsInSharedMailbox && string.Equals(sharedFolder.FolderName, "INBOX", StringComparison.OrdinalIgnoreCase));
            isCustomFolder = !isInbox && sharedFolder.RoleInMailbox == SpecialFolderType.Other;
        }
        else
        {
            isInbox = folder?.SpecialFolderType == SpecialFolderType.Inbox;
            isCustomFolder = folder?.SpecialFolderType == SpecialFolderType.Other;
        }

        return settings.Scope switch
        {
            MailNotificationScope.InboxOnly => isInbox,
            MailNotificationScope.FocusedInboxOnly => isInbox && mailItem.IsFocused,
            MailNotificationScope.InboxAndCustomFolders => isInbox || isCustomFolder,
            _ => true
        };
    }

    /// <summary>Windows AddMailNotificationText: as much as the account's privacy level allows.</summary>
    public static MailNotificationText ComposeMailText(MailCopy mailItem, MailNotificationContent content)
    {
        if (content == MailNotificationContent.Nothing)
            return new MailNotificationText(Translator.Notifications_MultipleNotificationsTitle, null, null);

        var title = string.IsNullOrWhiteSpace(mailItem.FromName) ? mailItem.FromAddress ?? string.Empty : mailItem.FromName;
        if (content == MailNotificationContent.SenderOnly)
            return new MailNotificationText(title, null, null);

        return new MailNotificationText(title, mailItem.Subject,
            content == MailNotificationContent.SenderSubjectPreview ? mailItem.PreviewText : null);
    }

    /// <summary>Whether the privacy level allows the sender's picture.</summary>
    public static bool ShowsSenderPicture(MailNotificationContent content) => content != MailNotificationContent.Nothing;

    /// <summary>The summary shown instead of individual notifications for a large batch.</summary>
    public static MailNotificationText ComposeSummaryText(int count)
        => new(Translator.Notifications_MultipleNotificationsTitle, null, string.Format(Translator.Notifications_MultipleNotificationsMessage, count));

    /// <summary>Windows NotificationBuilder.GetConfiguredMailNotificationActions.</summary>
    public static (MailOperation First, MailOperation Second) ResolveMailActions(MailOperation configuredFirst, MailOperation configuredSecond)
    {
        var supported = NotificationActionIdentifiers.SupportedMailActions;
        var first = supported.Contains(configuredFirst) ? configuredFirst : MailOperation.MarkAsRead;
        var second = supported.Contains(configuredSecond) ? configuredSecond : MailOperation.SoftDelete;
        if (second == first) second = supported.First(action => action != first);
        return (first, second);
    }

    /// <summary>
    /// The warning line of a mail from a sender the organization flagged, or null. A notification with the line offers
    /// no reply actions (<see cref="IsReplyAction"/>); the organization still blocks nothing.
    /// </summary>
    public static string? FlaggedSenderLine(MailCopy mailItem, MailNotificationContent content, bool hidesContent, OrganizationState? organization)
        => !hidesContent
            && content != MailNotificationContent.Nothing
            && organization is { IsActive: true }
            && organization.IsFlaggedSender(mailItem.FromAddress)
                ? string.Format(Translator.Business_FlaggedSender_ListTooltip, organization.OrganizationName)
                : null;

    /// <summary>Actions that need the message's content; a hidden-content notification offers none of them.</summary>
    public static bool IsReplyAction(MailOperation operation)
        => operation is MailOperation.Reply or MailOperation.ReplyAll or MailOperation.Forward;

    public static string MailActionTitle(MailOperation operation) => operation switch
    {
        MailOperation.MarkAsRead => Translator.MailOperation_MarkAsRead,
        MailOperation.SoftDelete => Translator.MailOperation_Delete,
        MailOperation.MoveToJunk => Translator.MailOperation_MarkAsJunk,
        MailOperation.Archive => Translator.MailOperation_Archive,
        MailOperation.Reply => Translator.MailOperation_Reply,
        MailOperation.ReplyAll => Translator.MailOperation_ReplyAll,
        MailOperation.Forward => Translator.MailOperation_Forward,
        _ => operation.ToString()
    };

    public static string SnoozeTitle(int minutes)
        => $"{Translator.CalendarReminder_SnoozeAction} ({string.Format(Translator.CalendarReminder_SnoozeMinutesOption, minutes)})";

    /// <summary>The reminder body: "Starts in 15 minutes - start", then the location on its own line.</summary>
    public static string ComposeCalendarReminderBody(CalendarItem calendarItem, DateTime nowLocal)
    {
        var localStart = calendarItem.GetLocalStartDate();
        var body = $"{GetCalendarReminderContext(localStart, nowLocal)} - {localStart:g}";
        if (!string.IsNullOrWhiteSpace(calendarItem.Location)) body += "\n" + calendarItem.Location;
        return body;
    }

    /// <summary>Windows GetCalendarReminderContext.</summary>
    public static string GetCalendarReminderContext(DateTime localStart, DateTime nowLocal)
    {
        var delta = localStart - nowLocal;
        var absDelta = delta.Duration();
        if (absDelta < TimeSpan.FromMinutes(1))
            return delta.TotalSeconds >= 0 ? Translator.CalendarReminder_StartingNow : Translator.CalendarReminder_StartedNow;
        if (delta.TotalSeconds > 0)
        {
            if (delta.TotalHours >= 1) return string.Format(Translator.CalendarReminder_StartsInHours, Math.Max(1, (int)Math.Floor(delta.TotalHours)));
            return string.Format(Translator.CalendarReminder_StartsInMinutes, Math.Max(1, (int)Math.Floor(delta.TotalMinutes)));
        }
        if (absDelta.TotalHours >= 1) return string.Format(Translator.CalendarReminder_StartedHoursAgo, Math.Max(1, (int)Math.Floor(absDelta.TotalHours)));
        return string.Format(Translator.CalendarReminder_StartedMinutesAgo, Math.Max(1, (int)Math.Floor(absDelta.TotalMinutes)));
    }

    /// <summary>
    /// The one snooze length a reminder offers (the "Default snooze duration" when the reminder allows a snooze,
    /// Windows' allowed-snooze rule), limited to the supported lengths; null when it offers none.
    /// </summary>
    public static int? ResolveReminderSnoozeMinutes(long reminderDurationInSeconds, long defaultReminderDurationInSeconds, int defaultSnoozeDurationInMinutes)
    {
        var minutes = CalendarReminderSnoozeOptions.GetDefaultSnoozeMinutes(reminderDurationInSeconds, defaultReminderDurationInSeconds, defaultSnoozeDurationInMinutes);
        return minutes is { } value && CalendarReminderSnoozeOptions.GetSupportedSnoozeMinutes().Contains(value) ? value : null;
    }

    /// <summary>The title of a notification whose account hides its content (Windows HiddenMailTitle).</summary>
    public static string HiddenMailTitle => Translator.Notifications_MultipleNotificationsTitle;

    public static string ComposeHiddenMailText(int count)
        => string.Format(count == 1
            ? Translator.Notifications_HiddenContentMessage_Singular
            : Translator.Notifications_HiddenContentMessage_Plural, count);

    /// <summary>The whole text of a hidden-content mail notification: the generic title and the count.</summary>
    public static MailNotificationText ComposeHiddenMail(int count) => new(HiddenMailTitle, null, ComposeHiddenMailText(count));

    public static string HiddenCalendarReminderTitle => Translator.CalendarReminder_HiddenContentTitle;

    public static string ComposeHiddenCalendarReminderText()
        => Translator.CalendarReminder_HiddenContentMessage;
}
