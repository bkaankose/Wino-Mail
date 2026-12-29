#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.Controls.Core;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.Controls.Core.MailRow;

namespace Wino.Mail.ViewModels.Collections;

/// <summary>
/// The text and state a native mail row shows, before any platform colour or image is attached.
/// Thread heads aggregate their leaves (unread, flagged, attachments).
/// </summary>
public sealed record MailRowContent(
    WinoMailRowKind Kind,
    string Sender,
    string SenderAddress,
    string SenderAddressSuffix,
    string Subject,
    string Preview,
    string DateText,
    string AccessibleDateText,
    bool IsUnread,
    bool IsFlagged,
    bool IsPinned,
    bool IsDraft,
    bool IsBusy,
    bool HasAttachments,
    int ThreadCount,
    bool IsThreadExpanded,
    string? AccountColorHex,
    string? AccountNickname,
    string AccessibilityText,
    string SnoozeText = "",
    string ConversationFolderText = "",
    bool IsServerScheduledSend = false)
{
    /// <summary><see cref="Preview"/> is the reason Smart Search listed the mail; rows draw it in the Smart Search purple.</summary>
    public bool IsSearchReason { get; init; }
}

/// <summary>
/// Shared presentation rules for native mail lists and readers: thread aggregation, sender and subject
/// fallbacks, accessibility text, list and reader dates, and group titles. Native heads map the result
/// to their row view model and add colours and pictures.
/// </summary>
public static class MailRowPresentation
{
    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    public static WinoMailRowDensity Density(MailListDisplayMode mode) => mode switch
    {
        MailListDisplayMode.Compact or MailListDisplayMode.SingleLine => WinoMailRowDensity.Compact,
        MailListDisplayMode.Spacious => WinoMailRowDensity.Spacious,
        _ => WinoMailRowDensity.Medium
    };

    public static WinoMailRowKind Kind(MailListRowKind kind) => kind switch
    {
        MailListRowKind.ThreadHead => WinoMailRowKind.ThreadHead,
        MailListRowKind.ThreadChild => WinoMailRowKind.ThreadChild,
        _ => WinoMailRowKind.Single
    };

    /// <summary>The mail items a row stands for: every leaf of a thread head, otherwise the row's own item.</summary>
    public static MailItemViewModel[] Leaves(MailListRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (row.IsThreadHead) return row.LeafItems.OfType<MailItemViewModel>().ToArray();
        return row.SourceItem is MailItemViewModel item ? [item] : [];
    }

    /// <summary>
    /// The leaf whose sender a thread row shows: the newest mail the user did not write, so a conversation reads
    /// as the other party rather than the user's own name. Falls back to the newest leaf when every mail is the user's.
    /// </summary>
    public static MailItemViewModel? DisplayParty(IEnumerable<MailItemViewModel> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);

        MailItemViewModel? newest = null;
        MailItemViewModel? newestOther = null;

        foreach (var leaf in leaves)
        {
            if (leaf?.MailCopy == null) continue;

            if (newest == null || leaf.MailCopy.CreationDate > newest.MailCopy.CreationDate) newest = leaf;

            if (!IsOwnMail(leaf.MailCopy) &&
                (newestOther == null || leaf.MailCopy.CreationDate > newestOther.MailCopy.CreationDate))
            {
                newestOther = leaf;
            }
        }

        return newestOther ?? newest;
    }

    /// <summary>
    /// True for mail the user wrote: anything in Sent or Drafts, or sent from the account's address. The folder check
    /// also covers aliases without an alias lookup.
    /// </summary>
    public static bool IsOwnMail(MailCopy mail)
    {
        ArgumentNullException.ThrowIfNull(mail);

        if (mail.AssignedFolder?.RoleInMailbox is SpecialFolderType.Sent or SpecialFolderType.Draft) return true;

        var accountAddress = mail.AssignedAccount?.Address;
        return !string.IsNullOrWhiteSpace(accountAddress) &&
               !string.IsNullOrWhiteSpace(mail.FromAddress) &&
               string.Equals(mail.FromAddress.Trim(), accountAddress.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when a detailed row needs the extra tile line (categories or intelligence tiles).</summary>
    public static bool HasTiles(MailListRow row)
        => Leaves(row).Any(static leaf => leaf.HasCategories || leaf.HasRowIntelligenceTiles);

    /// <summary>The row's text and aggregated state; null when the row does not stand for a mail item.</summary>
    public static MailRowContent? Describe(MailListRow row, TimeFormatPreference timeFormat = TimeFormatPreference.UseLanguageCulture, bool alwaysShowSenderAddress = false)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.SourceItem is not MailItemViewModel item) return null;

        var leaves = Leaves(row);
        bool unread = leaves.Any(static leaf => !leaf.IsRead);
        bool flagged = leaves.Any(static leaf => leaf.IsFlagged);
        bool hasAttachments = leaves.Any(static leaf => leaf.HasAttachments);
        int threadCount = row.IsThreadHead ? row.LeafItems.Count : 0;

        var party = row.IsThreadHead ? DisplayParty(leaves) ?? item : item;
        var sender = party.ShowsRecipients
            ? party.ListPartyName
            : string.IsNullOrWhiteSpace(party.FromName) ? party.FromAddress ?? string.Empty : party.FromName;
        var accessibleSubject = string.IsNullOrWhiteSpace(item.Subject) ? Translator.MailItemNoSubject : item.Subject;
        var accessibleDate = FormatAccessibleDate(item.CreationDate);

        var accessible = new List<string> { sender, accessibleSubject, accessibleDate };
        if (item.HasSearchReason) accessible.Add(item.SearchReason);
        if (unread) accessible.Add(Translator.Accessibility_MailItemReadState_Unread);
        if (flagged) accessible.Add(Translator.FilteringOption_Flagged);
        if (hasAttachments) accessible.Add(Translator.SearchBar_HasAttachments);
        if (item.IsDraft) accessible.Add(Translator.Draft);
        if (threadCount > 1) accessible.Add(threadCount.ToString(Culture));

        var snoozed = leaves.FirstOrDefault(static leaf => leaf.IsSnoozed) ?? leaves.FirstOrDefault(static leaf => leaf.HasTimeIndicator);
        var snoozeText = snoozed?.SnoozeIndicatorText ?? string.Empty;
        if (snoozeText.Length > 0) accessible.Add(snoozeText);
        if (leaves.FirstOrDefault(static leaf => leaf.IsSendScheduled)?.ScheduledSendIndicatorText is { Length: > 0 } scheduledText)
            accessible.Add(scheduledText);
        if (leaves.Any(static leaf => leaf.IsIgnoredThread)) accessible.Add(Translator.MailIgnore_RowTooltip);
        var conversationFolder = ConversationFolderLabel(row);
        if (conversationFolder.Length > 0) accessible.Add(conversationFolder);

        return new MailRowContent(
            Kind(row.Kind),
            party.IsDraft && !party.ShowsRecipients && string.IsNullOrWhiteSpace(party.FromName) ? Translator.Draft : sender,
            party.FromAddress ?? string.Empty,
            party.ShowsRecipients ? string.Empty : SenderAddressSuffix(party.FromName, party.FromAddress, alwaysShowSenderAddress),
            SubjectForListing(item.Subject),
            item.PreviewText ?? string.Empty,
            FormatListDate(item.CreationDate, timeFormat),
            accessibleDate,
            unread,
            flagged,
            item.IsPinned,
            item.IsDraft,
            item.IsBusy,
            hasAttachments,
            threadCount,
            row.IsExpanded,
            item.AccountColorHex,
            item.AccountNickname,
            string.Join(", ", accessible.Where(static part => !string.IsNullOrWhiteSpace(part))),
            snoozeText,
            conversationFolder,
            item.IsServerScheduledSend)
        {
            IsSearchReason = item.HasSearchReason
        };
    }

    /// <summary>"[Scheduled]", the tag a row shows before the sender for a message the server holds until its send time.</summary>
    public static string ScheduledTagText => $"[{Translator.SendLater_ScheduledTag}]";

    /// <summary>
    /// "&lt;address&gt;" to show after the sender's name when the privacy setting asks for it, otherwise empty.
    /// Rows draw it after the name in secondary text, so the name stays the first thing the eye finds.
    /// </summary>
    public static string SenderAddressSuffix(string? fromName, string? fromAddress, bool alwaysShowSenderAddress)
    {
        if (!alwaysShowSenderAddress ||
            string.IsNullOrWhiteSpace(fromName) ||
            string.IsNullOrWhiteSpace(fromAddress) ||
            string.Equals(fromName.Trim(), fromAddress.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return $"<{fromAddress.Trim()}>";
    }

    /// <summary>The list subject, "(No subject)" when empty (Windows GetMailItemSubjectForListing).</summary>
    public static string SubjectForListing(string? subject)
        => string.IsNullOrWhiteSpace(subject) ? $"({Translator.MailItemNoSubject})" : subject;

    /// <summary>
    /// Time today (in the user's time format), weekday within the last week, short month and day this year,
    /// otherwise the short date. Empty for an unset date.
    /// </summary>
    public static string FormatListDate(DateTime value, TimeFormatPreference timeFormat = TimeFormatPreference.UseLanguageCulture, DateTime? today = null)
    {
        if (value == default) return string.Empty;

        var culture = Culture;
        var local = value.ToLocalTime();
        var currentDay = (today ?? DateTime.Today).Date;

        if (local.Date == currentDay) return FormatTime(local, timeFormat, culture);
        if (local.Date > currentDay.AddDays(-7)) return local.ToString("ddd", culture);
        if (local.Year == currentDay.Year) return local.ToString(culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), culture);
        return local.ToString("d", culture);
    }

    /// <summary>
    /// The folder name a conversation child row shows: the folder of a mail that is not in the viewed folder
    /// (<see cref="MailItemViewModel.OutsideViewedFolderName"/>). Empty for every other row.
    /// </summary>
    public static string ConversationFolderLabel(MailListRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ConversationFolderLabel(row.Kind, (row.SourceItem as MailItemViewModel)?.OutsideViewedFolderName);
    }

    public static string ConversationFolderLabel(MailListRowKind kind, string? outsideViewedFolderName)
        => kind == MailListRowKind.ThreadChild && !string.IsNullOrWhiteSpace(outsideViewedFolderName)
            ? outsideViewedFolderName
            : string.Empty;

    /// <summary>
    /// The name a list shows for a folder: the name the folder pane shows for it, or the app's name for a
    /// special folder when the folder has none.
    /// </summary>
    public static string FolderLabel(IMailItemFolder? folder)
    {
        if (folder == null) return string.Empty;
        if (!string.IsNullOrWhiteSpace(folder.ResolvedDisplayName)) return folder.ResolvedDisplayName;

        return folder.SpecialFolderType switch
        {
            SpecialFolderType.Inbox => Translator.MergedAccountCommonFolderInbox,
            SpecialFolderType.Draft => Translator.MergedAccountCommonFolderDraft,
            SpecialFolderType.Sent => Translator.MergedAccountCommonFolderSent,
            SpecialFolderType.Deleted => Translator.MergedAccountCommonFolderTrash,
            SpecialFolderType.Junk => Translator.MergedAccountCommonFolderJunk,
            SpecialFolderType.Archive => Translator.MergedAccountCommonFolderArchive,
            _ => string.Empty
        };
    }

    /// <summary>
    /// The date a row shows in place of its time, or empty to keep the time. A row under a header that names
    /// its day (<see cref="MailListRow.IsDayInGroupHeader"/>) needs only the time. Every other row (search
    /// results, "Pinned", "Last week", a letter) shows its list date (<see cref="FormatListDate"/>).
    /// A thread's header stands for the day of its newest mail, so under a day header a conversation child
    /// from an earlier day shows its list date before the time.
    /// </summary>
    public static string RowDateText(
        MailListRowKind kind,
        MailListThread? thread,
        IMailListSourceItem? sourceItem,
        bool isDayInGroupHeader,
        TimeFormatPreference timeFormat = TimeFormatPreference.UseLanguageCulture,
        DateTime? today = null)
    {
        if (sourceItem is not MailItemViewModel item || item.IsDraft || item.CreationDate == default)
        {
            return string.Empty;
        }

        if (!isDayInGroupHeader) return FormatListDate(item.CreationDate, timeFormat, today);
        if (kind != MailListRowKind.ThreadChild || thread is not { Count: > 0 }) return string.Empty;

        var headerDay = thread.Items.Max(static leaf => leaf.DateSortKey).LocalDateTime.Date;
        if (item.DateSortKey.LocalDateTime.Date == headerDay) return string.Empty;

        var local = item.CreationDate.ToLocalTime();
        var time = FormatTime(local, timeFormat, Culture);
        if (local.Date == (today ?? DateTime.Today).Date) return time;

        return $"{FormatListDate(item.CreationDate, timeFormat, today)} {time}";
    }

    public static string FormatAccessibleDate(DateTime value)
        => value == default ? string.Empty : value.ToLocalTime().ToString("f", Culture);

    /// <summary>Reader header date: "Today 14:05", "Yesterday 09:30" or the long date plus time.</summary>
    public static string FormatReaderDate(DateTime value, TimeFormatPreference timeFormat = TimeFormatPreference.UseLanguageCulture)
    {
        if (value == default) return string.Empty;

        var culture = Culture;
        var local = value.ToLocalTime();
        var day = local.Date == DateTime.Today ? Translator.Today
            : local.Date == DateTime.Today.AddDays(-1) ? Translator.Yesterday
            : local.ToString("D", culture);

        return $"{day} {FormatTime(local, timeFormat, culture)}";
    }

    /// <summary>
    /// The reader date for a narrow place: "Today 14:05", then the month and day with the time ("Nov 19 14:05"), and the
    /// culture's short date with the time for another year.
    /// </summary>
    public static string FormatShortReaderDate(DateTime value, TimeFormatPreference timeFormat = TimeFormatPreference.UseLanguageCulture)
    {
        if (value == default) return string.Empty;

        var culture = Culture;
        var local = value.ToLocalTime();
        var day = local.Date == DateTime.Today ? Translator.Today
            : local.Date == DateTime.Today.AddDays(-1) ? Translator.Yesterday
            : local.Year == DateTime.Today.Year ? local.ToString(DateTimeDisplayFormatter.GetMonthDayPattern(culture, true), culture)
            : local.ToString("d", culture);

        return $"{day} {FormatTime(local, timeFormat, culture)}";
    }

    /// <summary>Title of a projected list group: pinned section, date group or the key's text.</summary>
    public static string GroupTitle(object? key)
    {
        if (key is MailListProjectionGroupKey projected)
        {
            if (projected.IsBackFromSnooze) return Translator.MailListGroup_BackFromSnooze;
            if (projected.IsPinned) return Translator.FolderCustomization_SectionPinned;
            if (projected.IsFlagged) return Translator.MailListGroup_Flagged;
            key = projected.Value;
        }

        return key switch
        {
            DateTime date => new DateGroupHeader(date).DisplayName,
            MailListDateBucket bucket => DateBucketTitle(bucket),
            string text => text,
            null => string.Empty,
            _ => key.ToString() ?? string.Empty
        };
    }

    public static string DateBucketTitle(MailListDateBucket bucket) => bucket switch
    {
        MailListDateBucket.Today => Translator.Today,
        MailListDateBucket.Yesterday => Translator.Yesterday,
        MailListDateBucket.LastWeek => Translator.MailListGroup_LastWeek,
        MailListDateBucket.LastMonth => Translator.MailListGroup_LastMonth,
        MailListDateBucket.LastThreeMonths => Translator.MailListGroup_LastThreeMonths,
        MailListDateBucket.LastSixMonths => Translator.MailListGroup_LastSixMonths,
        MailListDateBucket.LastYear => Translator.MailListGroup_LastYear,
        MailListDateBucket.LastTwoYears => Translator.MailListGroup_LastTwoYears,
        MailListDateBucket.LastFiveYears => Translator.MailListGroup_LastFiveYears,
        MailListDateBucket.LastTenYears => Translator.MailListGroup_LastTenYears,
        _ => Translator.MailListGroup_OlderThanTenYears
    };

    private static string FormatTime(DateTime local, TimeFormatPreference timeFormat, CultureInfo culture)
        => DateTimeDisplayFormatter.FormatTime(local, DateTimeDisplayFormatter.GetTimeDisplayType(timeFormat, culture), culture);
}
