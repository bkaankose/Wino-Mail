using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.Core.IntelligenceTileBar;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// Single view model for IMailItem representation.
/// </summary>
public partial class MailItemViewModel : ObservableObject, IMailListItem, IMailItemDisplayInformation, IMailListSourceItem
{
    private bool isSyncingCategories;

    public MailItemViewModel(MailCopy mailCopy, AccountNicknamePosition accountNicknamePosition = AccountNicknamePosition.None)
    {
        Categories = new ObservableCollection<MailCategory>(mailCopy?.Categories ?? []);
        Categories.CollectionChanged += CategoriesCollectionChanged;
        MailCopy = mailCopy;
        AccountNicknamePosition = accountNicknamePosition;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CreationDate))]
    [NotifyPropertyChangedFor(nameof(IsFlagged))]
    [NotifyPropertyChangedFor(nameof(IsPinned))]
    [NotifyPropertyChangedFor(nameof(FromName))]
    [NotifyPropertyChangedFor(nameof(IsFocused))]
    [NotifyPropertyChangedFor(nameof(IsRead))]
    [NotifyPropertyChangedFor(nameof(IsDraft))]
    [NotifyPropertyChangedFor(nameof(IsLocalDraft))]
    [NotifyPropertyChangedFor(nameof(IsDraftSyncFailed))]
    [NotifyPropertyChangedFor(nameof(ShouldShowDraftSyncWarning))]
    [NotifyPropertyChangedFor(nameof(DraftSyncTooltip))]
    [NotifyPropertyChangedFor(nameof(DraftId))]
    [NotifyPropertyChangedFor(nameof(Id))]
    [NotifyPropertyChangedFor(nameof(Subject))]
    [NotifyPropertyChangedFor(nameof(PreviewText))]
    [NotifyPropertyChangedFor(nameof(FromAddress))]
    [NotifyPropertyChangedFor(nameof(HasAttachments))]
    [NotifyPropertyChangedFor(nameof(IsCalendarEvent))]
    [NotifyPropertyChangedFor(nameof(Importance))]
    [NotifyPropertyChangedFor(nameof(ThreadId))]
    [NotifyPropertyChangedFor(nameof(ThreadKey))]
    [NotifyPropertyChangedFor(nameof(MessageId))]
    [NotifyPropertyChangedFor(nameof(References))]
    [NotifyPropertyChangedFor(nameof(InReplyTo))]
    [NotifyPropertyChangedFor(nameof(FileId))]
    [NotifyPropertyChangedFor(nameof(FolderId))]
    [NotifyPropertyChangedFor(nameof(UniqueId))]
    [NotifyPropertyChangedFor(nameof(StableId))]
    [NotifyPropertyChangedFor(nameof(DateSortKey))]
    [NotifyPropertyChangedFor(nameof(NameSortKey))]
    [NotifyPropertyChangedFor(nameof(ContactPictureFileId))]
    [NotifyPropertyChangedFor(nameof(SenderContact))]
    [NotifyPropertyChangedFor(nameof(Categories))]
    [NotifyPropertyChangedFor(nameof(HasCategories))]
    [NotifyPropertyChangedFor(nameof(IntelligenceTiles))]
    [NotifyPropertyChangedFor(nameof(HasIntelligenceTiles))]
    [NotifyPropertyChangedFor(nameof(RowIntelligenceTiles))]
    [NotifyPropertyChangedFor(nameof(HasRowIntelligenceTiles))]
    [NotifyPropertyChangedFor(nameof(RowTiles))]
    [NotifyPropertyChangedFor(nameof(HasRowTiles))]
    public partial MailCopy MailCopy { get; set; }

    [ObservableProperty]
    public partial bool IsDisplayedInThread { get; set; }

    /// <summary>The wake time while the conversation is snoozed; null when it is not snoozed or has come back.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSnoozed))]
    [NotifyPropertyChangedFor(nameof(HasTimeIndicator))]
    [NotifyPropertyChangedFor(nameof(SnoozeIndicatorText))]
    public partial DateTime? SnoozedUntilUtc { get; set; }

    /// <summary>The conversation's snooze time came and the user has not opened or hidden it yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSnoozed))]
    [NotifyPropertyChangedFor(nameof(HasTimeIndicator))]
    [NotifyPropertyChangedFor(nameof(SnoozeIndicatorText))]
    public partial bool IsBackFromSnooze { get; set; }

    /// <summary>The conversation is back because nobody replied to the user's sent message by its reminder time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SnoozeIndicatorText))]
    public partial bool IsFollowUpDue { get; set; }

    /// <summary>When Wino reminds the user if nobody replies to this sent message; null when there is no reminder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTimeIndicator))]
    [NotifyPropertyChangedFor(nameof(SnoozeIndicatorText))]
    public partial DateTime? FollowUpDueAtUtc { get; set; }

    public bool IsSnoozed => SnoozedUntilUtc.HasValue || IsBackFromSnooze;

    /// <summary>The row shows the clock: a snooze, a conversation back from one, or a reminder waiting for a reply.</summary>
    public bool HasTimeIndicator => IsSnoozed || FollowUpDueAtUtc.HasValue;

    /// <summary>The conversation is ignored: its replies are archived and marked as read when they arrive.</summary>
    [ObservableProperty]
    public partial bool IsIgnoredThread { get; set; }

    /// <summary>
    /// The name of the folder the mail is in when that folder is not the one the list shows, otherwise empty.
    /// Conversations list mails from other folders (Sent, Archive, Trash); their child rows show it.
    /// </summary>
    [ObservableProperty]
    public partial string OutsideViewedFolderName { get; set; } = string.Empty;

    public string SnoozeIndicatorText => IsBackFromSnooze
        ? IsFollowUpDue ? Translator.MailFollowUp_NoReplyYet : Translator.MailListGroup_BackFromSnooze
        : SnoozedUntilUtc is { } untilUtc
            ? string.Format(Translator.MailSnooze_UntilFormat, Wino.Core.Domain.Models.Reminders.SnoozePresets.FormatShort(untilUtc.ToLocalTime(), DateTime.Now))
            : FollowUpDueAtUtc is { } followUpUtc
                ? string.Format(Translator.MailFollowUp_PendingFormat, Wino.Core.Domain.Models.Reminders.SnoozePresets.FormatShort(DateTime.SpecifyKind(followUpUtc, DateTimeKind.Utc).ToLocalTime(), DateTime.Now))
                : string.Empty;

    /// <summary>Shows the reminder waiting on this sent message, or clears it for a null row.</summary>
    public void ApplyFollowUp(MailFollowUpReminder followUp) => FollowUpDueAtUtc = followUp?.DueAtUtc;

    /// <summary>Shows the snooze state of the conversation's row, or clears it for a null row.</summary>
    public void ApplySnooze(MailSnooze snooze, DateTime nowUtc)
    {
        IsFollowUpDue = snooze?.Kind == MailSnoozeKind.FollowUp && snooze.IsDue(nowUtc);

        if (snooze == null)
        {
            SnoozedUntilUtc = null;
            IsBackFromSnooze = false;
        }
        else if (snooze.IsDue(nowUtc))
        {
            SnoozedUntilUtc = null;
            IsBackFromSnooze = true;
        }
        else
        {
            SnoozedUntilUtc = snooze.SnoozedUntilUtc;
            IsBackFromSnooze = false;
        }
    }

    /// <summary>When Wino sends this draft from its local send-later queue; null when it is not scheduled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSendScheduled))]
    [NotifyPropertyChangedFor(nameof(ScheduledSendIndicatorText))]
    public partial DateTime? ScheduledSendUtc { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScheduledSendIndicatorText))]
    public partial bool IsScheduledSendFailed { get; set; }

    public bool IsSendScheduled => ScheduledSendUtc.HasValue || IsServerScheduledSend;

    /// <summary>The server holds this message and sends it at <see cref="MailCopy.ServerScheduledSendUtc"/>.</summary>
    public bool IsServerScheduledSend => MailCopy?.ServerScheduledSendUtc.HasValue == true;

    public bool TakesNoActions => IsServerScheduledSend;

    public string ScheduledSendIndicatorText => IsScheduledSendFailed
        ? Translator.SendLater_FailedTooltip
        : (ScheduledSendUtc ?? MailCopy?.ServerScheduledSendUtc) is { } sendAtUtc
            ? string.Format(Translator.SendLater_ScheduledFormat, Wino.Core.Domain.Models.Reminders.SnoozePresets.FormatShort(DateTime.SpecifyKind(sendAtUtc, DateTimeKind.Utc).ToLocalTime(), DateTime.Now))
            : string.Empty;

    public void ApplyScheduledSend(ScheduledSend scheduledSend)
    {
        ScheduledSendUtc = scheduledSend?.SendAtUtc;
        IsScheduledSendFailed = scheduledSend?.IsFailed == true;
    }

    // Compatibility state for non-mail-list surfaces. The active threaded mail
    // list never writes this property; native container selection is authoritative.
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>
    /// Indicates if this mail item is currently being processed by a network operation.
    /// Used to show loading state in the UI.
    /// </summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIntelligenceTiles))]
    [NotifyPropertyChangedFor(nameof(HasRowIntelligenceTiles))]
    [NotifyPropertyChangedFor(nameof(HasRowTiles))]
    public partial bool CanShowIntelligence { get; set; }

    /// <summary>
    /// One-shot navigation hint used only when this draft was just created by a compose action.
    /// Existing drafts opened from the mail list leave keyboard focus in the list.
    /// </summary>
    public bool ShouldFocusComposerOnOpen { get; set; }

    public bool IsThreadExpanded => false;

    public Guid StableId => UniqueId;

    private string? _threadKeyCache;
    private string? _threadKeyCacheThreadId;
    private Guid _threadKeyCacheAccountId;

    /// <summary>
    /// Conversation key in the list. The projection reads it several times per item on every
    /// rebuild, so the formatted key is cached until the thread or account it derives from
    /// changes.
    /// </summary>
    public string? ThreadKey
    {
        get
        {
            var mailCopy = MailCopy;
            if (mailCopy is null)
            {
                return null;
            }

            var threadId = mailCopy.ThreadId ?? string.Empty;
            var accountId = Wino.Core.Domain.Extensions.MailConversationIdentity.AccountId(mailCopy);
            if (_threadKeyCacheThreadId is not null &&
                accountId == _threadKeyCacheAccountId &&
                string.Equals(threadId, _threadKeyCacheThreadId, StringComparison.Ordinal))
            {
                return _threadKeyCache;
            }

            _threadKeyCache = Wino.Core.Domain.Extensions.MailConversationIdentity.ThreadKey(mailCopy);
            _threadKeyCacheThreadId = threadId;
            _threadKeyCacheAccountId = accountId;
            return _threadKeyCache;
        }
    }

    public DateTimeOffset DateSortKey => new(CreationDate);

    public string NameSortKey => SortingName ?? string.Empty;

    public AccountContact SenderContact => MailCopy.SenderContact;

    public DateTime CreationDate
    {
        get => MailCopy.CreationDate;
        set => SetProperty(MailCopy.CreationDate, value, MailCopy, (u, n) => u.CreationDate = n);
    }

    [ObservableProperty]
    public partial bool ThumbnailUpdatedEvent { get; set; } = false;

    public bool IsFlagged
    {
        get => MailCopy.IsFlagged;
        set => SetProperty(MailCopy.IsFlagged, value, MailCopy, (u, n) => u.IsFlagged = n);
    }

    public bool IsPinned
    {
        get => MailCopy.IsPinned;
        set => SetProperty(MailCopy.IsPinned, value, MailCopy, (u, n) => u.IsPinned = n);
    }

    public string FromName
    {
        get => string.IsNullOrEmpty(MailCopy.FromName) ? MailCopy.FromAddress : MailCopy.FromName;
        set => SetProperty(MailCopy.FromName, value, MailCopy, (u, n) => u.FromName = n);
    }

    public bool IsFocused
    {
        get => MailCopy.IsFocused;
        set => SetProperty(MailCopy.IsFocused, value, MailCopy, (u, n) => u.IsFocused = n);
    }

    public bool IsRead
    {
        get => MailCopy.IsRead;
        set => SetProperty(MailCopy.IsRead, value, MailCopy, (u, n) => u.IsRead = n);
    }

    public bool IsDraft
    {
        get => MailCopy.IsDraft;
        set => SetProperty(MailCopy.IsDraft, value, MailCopy, (u, n) => u.IsDraft = n);
    }

    public bool IsLocalDraft => MailCopy.IsLocalDraft;

    public DraftSyncState DraftSyncState => MailCopy.DraftSyncState;

    public bool IsDraftSyncFailed => MailCopy.IsDraftSyncFailed;

    public bool ShouldShowDraftSyncWarning => IsLocalDraft && DraftSyncState != Wino.Core.Domain.Enums.DraftSyncState.Synced;

    public string DraftSyncTooltip => IsDraftSyncFailed
        ? Translator.Draft_SyncFailedTooltip
        : Translator.Draft_NotSyncedTooltip;

    public bool HasReadReceiptTracking => MailCopy.IsReadReceiptRequested;

    public bool IsReadReceiptAcknowledged => MailCopy.ReadReceiptStatus == SentMailReceiptStatus.Acknowledged;

    public string ReadReceiptDisplayText => MailCopy.ReadReceiptStatus switch
    {
        SentMailReceiptStatus.Acknowledged => Translator.MailReceiptStatus_Acknowledged,
        SentMailReceiptStatus.Requested => Translator.MailReceiptStatus_Requested,
        _ => string.Empty
    };

    /// <summary>The real folder of a row in a virtual folder over several folders; the account chip names it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountNickname))]
    public partial string VirtualFolderLabel { get; set; } = string.Empty;

    public string AccountNickname => string.IsNullOrEmpty(VirtualFolderLabel)
        ? MailCopy.AssignedAccount?.Name
        : $"{MailCopy.AssignedAccount?.Name} · {VirtualFolderLabel}";
    public string AccountColorHex => MailCopy.AssignedAccount?.AccountColorHex;

    [ObservableProperty]
    public partial AccountNicknamePosition AccountNicknamePosition { get; set; }

    public ObservableCollection<MailCategory> Categories { get; }

    public bool HasCategories => Categories.Count > 0;

    // Mail in the Junk folder never offers the on-device model's code.
    public IReadOnlyList<WinoIntelligenceTile> IntelligenceTiles => MailIntelligenceTileFactory.Create(
        MailCopy?.AssignedFolder?.SpecialFolderType == SpecialFolderType.Junk && MailCopy.IntelligenceMetadata is { } metadata
            ? metadata with { LocalAction = null }
            : MailCopy?.IntelligenceMetadata,
        MailCopy?.AssignedAccount?.Preferences?.ExcludedIntelligenceIndicatorIds);

    public bool HasIntelligenceTiles => CanShowIntelligence && IntelligenceTiles.Count > 0;

    /// <summary>
    /// The tiles a mail row shows. Briefing facts are left out: they are a headline the reading pane
    /// spells out in full, and as an icon with no label they say nothing in a list row.
    /// </summary>
    public IReadOnlyList<WinoIntelligenceTile> RowIntelligenceTiles
        => IntelligenceTiles.ToArray();

    public bool HasRowIntelligenceTiles => CanShowIntelligence && RowIntelligenceTiles.Count > 0;

    /// <summary>
    /// Intelligence metadata and categories in one list so a mail row renders both through a single
    /// items control. Categories lead, so intelligence tiles trail them and wrap underneath once the
    /// line runs out. <see cref="Categories"/> stays category-only because it is written back to
    /// <see cref="MailCopy"/>.
    /// </summary>
    public List<object> RowTiles
    {
        get
        {
            var tiles = RowIntelligenceTiles;
            var items = new List<object>(tiles.Count + Categories.Count);
            items.AddRange(Categories);
            items.AddRange(tiles);

            return items;
        }
    }

    public bool HasRowTiles => HasRowIntelligenceTiles || HasCategories;

    public void RefreshIntelligenceTiles()
    {
        OnPropertyChanged(nameof(IntelligenceTiles));
        OnPropertyChanged(nameof(HasIntelligenceTiles));
        OnPropertyChanged(nameof(RowIntelligenceTiles));
        OnPropertyChanged(nameof(HasRowIntelligenceTiles));
        OnPropertyChanged(nameof(RowTiles));
        OnPropertyChanged(nameof(HasRowTiles));
    }

    public void ApplyIntelligenceVisibility(IEnumerable<string>? excludedIndicatorIds)
    {
        var preferences = MailCopy?.AssignedAccount?.Preferences;
        if (preferences is null)
            return;

        preferences.ExcludedIntelligenceIndicatorIds =
            IntelligenceIndicatorId.NormalizeExcluded(excludedIndicatorIds);
        RefreshIntelligenceTiles();
    }

    partial void OnMailCopyChanged(MailCopy value)
    {
        ReplaceCategoryItems(value?.Categories);
    }

    private void CategoriesCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (!isSyncingCategories)
        {
            MailCopy.Categories = Categories.ToList();
        }

        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(HasCategories));
        OnPropertyChanged(nameof(RowTiles));
        OnPropertyChanged(nameof(HasRowTiles));
    }

    private void ReplaceCategoryItems(IEnumerable<MailCategory> categories)
    {
        isSyncingCategories = true;

        try
        {
            Categories.Clear();

            foreach (var category in categories ?? [])
            {
                Categories.Add(category);
            }
        }
        finally
        {
            isSyncingCategories = false;
        }

        if (MailCopy != null)
        {
            MailCopy.Categories = Categories.ToList();
        }

        OnPropertyChanged(nameof(Categories));
        OnPropertyChanged(nameof(HasCategories));
        OnPropertyChanged(nameof(RowTiles));
        OnPropertyChanged(nameof(HasRowTiles));
    }

    public string DraftId
    {
        get => MailCopy.DraftId;
        set => SetProperty(MailCopy.DraftId, value, MailCopy, (u, n) => u.DraftId = n);
    }

    public string Id
    {
        get => MailCopy.Id;
        set => SetProperty(MailCopy.Id, value, MailCopy, (u, n) => u.Id = n);
    }

    public string Subject
    {
        get => MailCopy.Subject ?? string.Empty;
        set => SetProperty(MailCopy.Subject, value ?? string.Empty, MailCopy, (u, n) => u.Subject = n);
    }

    /// <summary>Why Smart Search listed this mail. A row shows it in place of the preview text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewText))]
    [NotifyPropertyChangedFor(nameof(HasSearchReason))]
    public partial string SearchReason { get; set; }

    public bool HasSearchReason => !string.IsNullOrEmpty(SearchReason);

    public string PreviewText
    {
        get => HasSearchReason ? SearchReason : MailCopy.PreviewText;
        set => SetProperty(MailCopy.PreviewText, value, MailCopy, (u, n) => u.PreviewText = n);
    }

    public string FromAddress
    {
        get => MailCopy.FromAddress;
        set => SetProperty(MailCopy.FromAddress, value, MailCopy, (u, n) => u.FromAddress = n);
    }

    public string ToDisplay => MailCopy.ToDisplay;

    /// <summary>Sent and draft rows name the recipients once they are known; every other row names the sender.</summary>
    public bool ShowsRecipients => !string.IsNullOrWhiteSpace(MailCopy.ToDisplay) && MailRecipientDisplay.ShowsRecipients(MailCopy);

    /// <summary>The name a list row shows: the recipients ("Anna, Ben") for sent and draft mail, the sender otherwise.</summary>
    public string ListPartyName => ShowsRecipients ? MailCopy.ToDisplay : FromName;

    /// <summary>The address beside <see cref="ListPartyName"/>; none when the row names its recipients.</summary>
    public string ListPartyAddress => ShowsRecipients ? string.Empty : FromAddress;

    /// <summary>The attachment index wins over the server's flag once the message was parsed.</summary>
    public bool HasAttachments
    {
        get => MailCopy.IndexedAttachmentCount is int count ? count > 0 : MailCopy.HasAttachments;
        set
        {
            // An explicit value replaces an index result that disagrees with it.
            if (MailCopy.IndexedAttachmentCount is int count && count > 0 != value)
                MailCopy.IndexedAttachmentCount = null;

            SetProperty(MailCopy.HasAttachments, value, MailCopy, (u, n) => u.HasAttachments = n);
        }
    }

    public void ApplyIndexedAttachmentCount(int count)
    {
        if (MailCopy.IndexedAttachmentCount == count)
            return;

        MailCopy.IndexedAttachmentCount = count;
        OnPropertyChanged(nameof(HasAttachments));
    }

    /// <summary>The reader parsed this message's MIME, which already stored its To line; the open row shows it now.</summary>
    public void ApplyToDisplay(string toDisplay)
    {
        if (string.IsNullOrWhiteSpace(toDisplay) || MailCopy.ToDisplay == toDisplay)
            return;

        MailCopy.ToDisplay = toDisplay;
        OnPropertyChanged(nameof(ToDisplay));
        OnPropertyChanged(nameof(ShowsRecipients));
        OnPropertyChanged(nameof(ListPartyName));
        OnPropertyChanged(nameof(ListPartyAddress));
    }

    public bool IsCalendarEvent => MailCopy.ItemType == MailItemType.CalendarInvitation;

    /// <summary>
    /// The reader loaded this message's calendar part, so rows that show event details from it
    /// (IMAP sync stores no MIME) can read them now.
    /// </summary>
    public void NotifyCalendarDetailsAvailable() => OnPropertyChanged(nameof(IsCalendarEvent));

    public MailImportance Importance
    {
        get => MailCopy.Importance;
        set => SetProperty(MailCopy.Importance, value, MailCopy, (u, n) => u.Importance = n);
    }

    public string ThreadId
    {
        get => MailCopy.ThreadId;
        set => SetProperty(MailCopy.ThreadId, value, MailCopy, (u, n) => u.ThreadId = n);
    }

    public string MessageId
    {
        get => MailCopy.MessageId;
        set => SetProperty(MailCopy.MessageId, value, MailCopy, (u, n) => u.MessageId = n);
    }

    public string References
    {
        get => MailCopy.References;
        set => SetProperty(MailCopy.References, value, MailCopy, (u, n) => u.References = n);
    }

    public string InReplyTo
    {
        get => MailCopy.InReplyTo;
        set => SetProperty(MailCopy.InReplyTo, value, MailCopy, (u, n) => u.InReplyTo = n);
    }

    public Guid FileId
    {
        get => MailCopy.FileId;
        set => SetProperty(MailCopy.FileId, value, MailCopy, (u, n) => u.FileId = n);
    }

    public Guid FolderId
    {
        get => MailCopy.FolderId;
        set => SetProperty(MailCopy.FolderId, value, MailCopy, (u, n) => u.FolderId = n);
    }

    public Guid UniqueId
    {
        get => MailCopy.UniqueId;
        set => SetProperty(MailCopy.UniqueId, value, MailCopy, (u, n) => u.UniqueId = n);
    }

    public Guid? ContactPictureFileId
    {
        get => MailCopy.SenderContact?.ContactPictureFileId;
        set => SetProperty(MailCopy.SenderContact?.ContactPictureFileId, value, MailCopy, (u, n) =>
        {
            if (u.SenderContact != null)
                u.SenderContact.ContactPictureFileId = n;
        });
    }

    public DateTime SortingDate => CreationDate;

    public string SortingName => FromName;

    public IEnumerable<Guid> GetContainingIds() => new[] { MailCopy.UniqueId };

    public IEnumerable<MailItemViewModel> GetSelectedMailItems()
    {
        if (IsSelected)
        {
            yield return this;
        }
    }

    public static MailCopyChangeFlags GetChangeFlagsForProperty(string propertyName)
    {
        return propertyName switch
        {
            nameof(CreationDate) or nameof(SortingDate) => MailCopyChangeFlags.CreationDate,
            nameof(IsFlagged) => MailCopyChangeFlags.IsFlagged,
            nameof(IsPinned) => MailCopyChangeFlags.IsPinned,
            nameof(FromName) or nameof(SortingName) => MailCopyChangeFlags.FromName,
            nameof(ToDisplay) or nameof(ShowsRecipients) or nameof(ListPartyName) or nameof(ListPartyAddress) => MailCopyChangeFlags.ToDisplay,
            nameof(IsFocused) => MailCopyChangeFlags.IsFocused,
            nameof(IsRead) => MailCopyChangeFlags.IsRead,
            nameof(IsDraft) => MailCopyChangeFlags.IsDraft,
            nameof(HasReadReceiptTracking) or nameof(IsReadReceiptAcknowledged) or nameof(ReadReceiptDisplayText) => MailCopyChangeFlags.ReadReceiptState,
            nameof(DraftId) => MailCopyChangeFlags.DraftId,
            nameof(DraftSyncState) or nameof(IsLocalDraft) or nameof(IsDraftSyncFailed) or nameof(ShouldShowDraftSyncWarning) or nameof(DraftSyncTooltip) => MailCopyChangeFlags.DraftSyncState,
            nameof(Id) => MailCopyChangeFlags.Id,
            nameof(Subject) => MailCopyChangeFlags.Subject,
            nameof(PreviewText) => MailCopyChangeFlags.PreviewText,
            nameof(FromAddress) => MailCopyChangeFlags.FromAddress,
            nameof(HasAttachments) => MailCopyChangeFlags.HasAttachments,
            nameof(IsCalendarEvent) => MailCopyChangeFlags.ItemType,
            nameof(Importance) => MailCopyChangeFlags.Importance,
            nameof(ThreadId) => MailCopyChangeFlags.ThreadId,
            nameof(MessageId) => MailCopyChangeFlags.MessageId,
            nameof(References) => MailCopyChangeFlags.References,
            nameof(InReplyTo) => MailCopyChangeFlags.InReplyTo,
            nameof(FileId) => MailCopyChangeFlags.FileId,
            nameof(FolderId) => MailCopyChangeFlags.FolderId,
            nameof(UniqueId) => MailCopyChangeFlags.UniqueId,
            nameof(ContactPictureFileId) or nameof(SenderContact) => MailCopyChangeFlags.SenderContact,
            nameof(Categories) or nameof(HasCategories) => MailCopyChangeFlags.Categories,
            nameof(IntelligenceTiles) or nameof(HasIntelligenceTiles) => MailCopyChangeFlags.IntelligenceMetadata,
            nameof(RowIntelligenceTiles) or nameof(HasRowIntelligenceTiles) => MailCopyChangeFlags.IntelligenceMetadata,
            nameof(RowTiles) or nameof(HasRowTiles) => MailCopyChangeFlags.Categories | MailCopyChangeFlags.IntelligenceMetadata,
            _ => MailCopyChangeFlags.None
        };
    }

    /// <summary>
    /// Updates the existing <see cref="MailCopy"/> while raising only the relevant UI notifications.
    /// </summary>
    /// <param name="source">Source data used to update this item.</param>
    /// <param name="changeHint">
    /// Optional set of known changes. This is required when <paramref name="source"/> is the same instance
    /// and has already been mutated by Apply/Revert flows.
    /// </param>
    /// <returns>The effective set of changed fields used for notifications.</returns>
    public MailCopyChangeFlags UpdateFrom(MailCopy source, MailCopyChangeFlags changeHint = MailCopyChangeFlags.None)
    {
        if (source == null) return MailCopyChangeFlags.None;

        var changedFlags = MailCopyChangeFlags.None;
        var isSameReference = ReferenceEquals(MailCopy, source);

        if (!isSameReference)
        {
            changedFlags |= SetIfChanged(MailCopy.Id, source.Id, value => MailCopy.Id = value, MailCopyChangeFlags.Id);
            changedFlags |= SetIfChanged(MailCopy.FolderId, source.FolderId, value => MailCopy.FolderId = value, MailCopyChangeFlags.FolderId);
            changedFlags |= SetIfChanged(MailCopy.ThreadId, source.ThreadId, value => MailCopy.ThreadId = value, MailCopyChangeFlags.ThreadId);
            changedFlags |= SetIfChanged(MailCopy.MessageId, source.MessageId, value => MailCopy.MessageId = value, MailCopyChangeFlags.MessageId);
            changedFlags |= SetIfChanged(MailCopy.References, source.References, value => MailCopy.References = value, MailCopyChangeFlags.References);
            changedFlags |= SetIfChanged(MailCopy.InReplyTo, source.InReplyTo, value => MailCopy.InReplyTo = value, MailCopyChangeFlags.InReplyTo);
            changedFlags |= SetIfChanged(MailCopy.IsDraft, source.IsDraft, value => MailCopy.IsDraft = value, MailCopyChangeFlags.IsDraft);
            changedFlags |= SetIfChanged(MailCopy.ServerScheduledSendUtc, source.ServerScheduledSendUtc, value => MailCopy.ServerScheduledSendUtc = value, MailCopyChangeFlags.IsDraft);
            changedFlags |= SetIfChanged(MailCopy.DraftId, source.DraftId, value => MailCopy.DraftId = value, MailCopyChangeFlags.DraftId);
            changedFlags |= SetIfChanged(MailCopy.DraftSyncState, source.DraftSyncState, value => MailCopy.DraftSyncState = value, MailCopyChangeFlags.DraftSyncState);
            changedFlags |= SetIfChanged(MailCopy.DraftSyncAttemptCount, source.DraftSyncAttemptCount, value => MailCopy.DraftSyncAttemptCount = value, MailCopyChangeFlags.DraftSyncState);
            changedFlags |= SetIfChanged(MailCopy.LastDraftSyncAttemptUtc, source.LastDraftSyncAttemptUtc, value => MailCopy.LastDraftSyncAttemptUtc = value, MailCopyChangeFlags.DraftSyncState);
            changedFlags |= SetIfChanged(MailCopy.LastDraftSyncError, source.LastDraftSyncError, value => MailCopy.LastDraftSyncError = value, MailCopyChangeFlags.DraftSyncState);
            changedFlags |= SetIfChanged(MailCopy.CreationDate, source.CreationDate, value => MailCopy.CreationDate = value, MailCopyChangeFlags.CreationDate);
            changedFlags |= SetIfChanged(MailCopy.Subject, source.Subject, value => MailCopy.Subject = value, MailCopyChangeFlags.Subject);
            changedFlags |= SetIfChanged(MailCopy.PreviewText, source.PreviewText, value => MailCopy.PreviewText = value, MailCopyChangeFlags.PreviewText);
            changedFlags |= SetIfChanged(MailCopy.FromName, source.FromName, value => MailCopy.FromName = value, MailCopyChangeFlags.FromName);
            changedFlags |= SetIfChanged(MailCopy.FromAddress, source.FromAddress, value => MailCopy.FromAddress = value, MailCopyChangeFlags.FromAddress);

            // A copy that was not filled yet carries no To line; keep the one already known.
            if (source.ToDisplay != null)
                changedFlags |= SetIfChanged(MailCopy.ToDisplay, source.ToDisplay, value => MailCopy.ToDisplay = value, MailCopyChangeFlags.ToDisplay);
            changedFlags |= SetIfChanged(MailCopy.HasAttachments, source.HasAttachments, value => MailCopy.HasAttachments = value, MailCopyChangeFlags.HasAttachments);

            // A copy that was not hydrated carries no index result; keep the one already known.
            if (source.IndexedAttachmentCount is int indexedCount)
                changedFlags |= SetIfChanged(MailCopy.IndexedAttachmentCount, indexedCount, value => MailCopy.IndexedAttachmentCount = value, MailCopyChangeFlags.HasAttachments);
            changedFlags |= SetIfChanged(MailCopy.Importance, source.Importance, value => MailCopy.Importance = value, MailCopyChangeFlags.Importance);
            changedFlags |= SetIfChanged(MailCopy.IsRead, source.IsRead, value => MailCopy.IsRead = value, MailCopyChangeFlags.IsRead);
            changedFlags |= SetIfChanged(MailCopy.IsFlagged, source.IsFlagged, value => MailCopy.IsFlagged = value, MailCopyChangeFlags.IsFlagged);
            changedFlags |= SetIfChanged(MailCopy.IsPinned, source.IsPinned, value => MailCopy.IsPinned = value, MailCopyChangeFlags.IsPinned);
            changedFlags |= SetIfChanged(MailCopy.IsFocused, source.IsFocused, value => MailCopy.IsFocused = value, MailCopyChangeFlags.IsFocused);
            changedFlags |= SetIfChanged(MailCopy.FileId, source.FileId, value => MailCopy.FileId = value, MailCopyChangeFlags.FileId);
            changedFlags |= SetIfChanged(MailCopy.ItemType, source.ItemType, value => MailCopy.ItemType = value, MailCopyChangeFlags.ItemType);
            changedFlags |= SetIfChangedIfNotNull(MailCopy.SenderContact, source.SenderContact, value => MailCopy.SenderContact = value, MailCopyChangeFlags.SenderContact);
            changedFlags |= SetIfChangedIfNotNull(MailCopy.AssignedAccount, source.AssignedAccount, value => MailCopy.AssignedAccount = value, MailCopyChangeFlags.AssignedAccount);
            changedFlags |= SetIfChangedIfNotNull(MailCopy.AssignedFolder, source.AssignedFolder, value => MailCopy.AssignedFolder = value, MailCopyChangeFlags.AssignedFolder);
            changedFlags |= SetIfChanged(MailCopy.UniqueId, source.UniqueId, value => MailCopy.UniqueId = value, MailCopyChangeFlags.UniqueId);
            changedFlags |= SetIfChanged(MailCopy.IsReadReceiptRequested, source.IsReadReceiptRequested, value => MailCopy.IsReadReceiptRequested = value, MailCopyChangeFlags.ReadReceiptState);
            changedFlags |= SetIfChanged(MailCopy.ReadReceiptStatus, source.ReadReceiptStatus, value => MailCopy.ReadReceiptStatus = value, MailCopyChangeFlags.ReadReceiptState);
            changedFlags |= SetIfChanged(MailCopy.ReadReceiptAcknowledgedAtUtc, source.ReadReceiptAcknowledgedAtUtc, value => MailCopy.ReadReceiptAcknowledgedAtUtc = value, MailCopyChangeFlags.ReadReceiptState);
            changedFlags |= SetIfChanged(MailCopy.ReadReceiptMessageUniqueId, source.ReadReceiptMessageUniqueId, value => MailCopy.ReadReceiptMessageUniqueId = value, MailCopyChangeFlags.ReadReceiptState);
            changedFlags |= SetIfChanged(MailCopy.IntelligenceMetadata, source.IntelligenceMetadata, value => MailCopy.IntelligenceMetadata = value, MailCopyChangeFlags.IntelligenceMetadata);
        }

        if (changeHint == MailCopyChangeFlags.All)
        {
            if (isSameReference && changedFlags == MailCopyChangeFlags.None)
            {
                // Without a hint there is no reliable way to diff in-place updates on the same instance.
                // Fall back to full refresh to preserve correctness.
                changedFlags = MailCopyChangeFlags.All;
            }
        }
        else
        {
            changedFlags |= changeHint;
        }

        if (isSameReference && changedFlags == MailCopyChangeFlags.None)
        {
            // Without a hint there is no reliable way to diff in-place updates on the same instance.
            // Fall back to full refresh to preserve correctness.
            changedFlags = MailCopyChangeFlags.All;
        }

        RaisePropertyChanges(changedFlags);

        return changedFlags;
    }

    public MailCopyChangeFlags ApplyStateChanges(bool? isRead = null, bool? isFlagged = null)
    {
        var changedFlags = MailCopyChangeFlags.None;

        if (isRead.HasValue && MailCopy.IsRead != isRead.Value)
        {
            MailCopy.IsRead = isRead.Value;
            changedFlags |= MailCopyChangeFlags.IsRead;
        }

        if (isFlagged.HasValue && MailCopy.IsFlagged != isFlagged.Value)
        {
            MailCopy.IsFlagged = isFlagged.Value;
            changedFlags |= MailCopyChangeFlags.IsFlagged;
        }

        if (changedFlags != MailCopyChangeFlags.None)
        {
            RaisePropertyChanges(changedFlags);
        }

        return changedFlags;
    }

    private static MailCopyChangeFlags SetIfChanged<T>(T currentValue, T newValue, Action<T> setter, MailCopyChangeFlags flag)
    {
        if (EqualityComparer<T>.Default.Equals(currentValue, newValue))
            return MailCopyChangeFlags.None;

        setter(newValue);
        return flag;
    }

    private static MailCopyChangeFlags SetIfChangedIfNotNull<T>(T currentValue, T newValue, Action<T> setter, MailCopyChangeFlags flag) where T : class
    {
        if (newValue == null)
            return MailCopyChangeFlags.None;

        return SetIfChanged(currentValue, newValue, setter, flag);
    }

    private void RaisePropertyChanges(MailCopyChangeFlags changedFlags)
    {
        if (changedFlags == MailCopyChangeFlags.None)
            return;

        var changedProperties = new List<string>(12);

        void Queue(string propertyName)
        {
            if (!changedProperties.Contains(propertyName))
            {
                changedProperties.Add(propertyName);
            }
        }

        if ((changedFlags & MailCopyChangeFlags.CreationDate) != 0)
        {
            Queue(nameof(CreationDate));
            Queue(nameof(SortingDate));
            Queue(nameof(DateSortKey));
        }

        if ((changedFlags & MailCopyChangeFlags.IsFlagged) != 0)
            Queue(nameof(IsFlagged));

        if ((changedFlags & MailCopyChangeFlags.IsPinned) != 0)
            Queue(nameof(IsPinned));

        if ((changedFlags & MailCopyChangeFlags.FromName) != 0)
        {
            Queue(nameof(FromName));
            Queue(nameof(SortingName));
            Queue(nameof(NameSortKey));
        }

        if ((changedFlags & MailCopyChangeFlags.FromAddress) != 0)
        {
            Queue(nameof(FromAddress));
            Queue(nameof(FromName));
            Queue(nameof(SortingName));
            Queue(nameof(NameSortKey));
        }

        if ((changedFlags & (MailCopyChangeFlags.ToDisplay | MailCopyChangeFlags.FromName | MailCopyChangeFlags.FromAddress | MailCopyChangeFlags.AssignedFolder)) != 0)
        {
            Queue(nameof(ToDisplay));
            Queue(nameof(ShowsRecipients));
            Queue(nameof(ListPartyName));
            Queue(nameof(ListPartyAddress));
        }

        if ((changedFlags & MailCopyChangeFlags.IsFocused) != 0)
            Queue(nameof(IsFocused));

        if ((changedFlags & MailCopyChangeFlags.IsRead) != 0)
            Queue(nameof(IsRead));

        if ((changedFlags & MailCopyChangeFlags.IsDraft) != 0)
        {
            Queue(nameof(IsDraft));
            Queue(nameof(IsServerScheduledSend));
            Queue(nameof(IsSendScheduled));
            Queue(nameof(ScheduledSendIndicatorText));
        }

        if ((changedFlags & MailCopyChangeFlags.ReadReceiptState) != 0)
        {
            Queue(nameof(HasReadReceiptTracking));
            Queue(nameof(IsReadReceiptAcknowledged));
            Queue(nameof(ReadReceiptDisplayText));
        }

        if ((changedFlags & MailCopyChangeFlags.DraftId) != 0)
        {
            Queue(nameof(DraftId));
            Queue(nameof(IsLocalDraft));
            Queue(nameof(IsDraftSyncFailed));
            Queue(nameof(ShouldShowDraftSyncWarning));
            Queue(nameof(DraftSyncTooltip));
        }

        if ((changedFlags & MailCopyChangeFlags.DraftSyncState) != 0)
        {
            Queue(nameof(DraftSyncState));
            Queue(nameof(IsDraftSyncFailed));
            Queue(nameof(ShouldShowDraftSyncWarning));
            Queue(nameof(DraftSyncTooltip));
        }

        if ((changedFlags & MailCopyChangeFlags.Id) != 0)
            Queue(nameof(Id));

        if ((changedFlags & MailCopyChangeFlags.Subject) != 0)
            Queue(nameof(Subject));

        if ((changedFlags & MailCopyChangeFlags.PreviewText) != 0)
            Queue(nameof(PreviewText));

        if ((changedFlags & MailCopyChangeFlags.HasAttachments) != 0)
            Queue(nameof(HasAttachments));

        if ((changedFlags & MailCopyChangeFlags.ItemType) != 0)
            Queue(nameof(IsCalendarEvent));

        if ((changedFlags & MailCopyChangeFlags.Importance) != 0)
            Queue(nameof(Importance));

        if ((changedFlags & (MailCopyChangeFlags.ThreadId | MailCopyChangeFlags.AssignedAccount | MailCopyChangeFlags.AssignedFolder)) != 0)
        {
            Queue(nameof(ThreadId));
            Queue(nameof(ThreadKey));
        }

        if ((changedFlags & MailCopyChangeFlags.MessageId) != 0)
            Queue(nameof(MessageId));

        if ((changedFlags & MailCopyChangeFlags.References) != 0)
            Queue(nameof(References));

        if ((changedFlags & MailCopyChangeFlags.InReplyTo) != 0)
            Queue(nameof(InReplyTo));

        if ((changedFlags & MailCopyChangeFlags.FileId) != 0)
            Queue(nameof(FileId));

        if ((changedFlags & MailCopyChangeFlags.FolderId) != 0)
            Queue(nameof(FolderId));

        if ((changedFlags & MailCopyChangeFlags.UniqueId) != 0)
        {
            Queue(nameof(UniqueId));
            Queue(nameof(StableId));
        }

        if ((changedFlags & MailCopyChangeFlags.SenderContact) != 0)
        {
            Queue(nameof(ContactPictureFileId));
            Queue(nameof(SenderContact));
        }

        if ((changedFlags & MailCopyChangeFlags.Categories) != 0)
        {
            Queue(nameof(Categories));
            Queue(nameof(HasCategories));
        }

        if ((changedFlags & MailCopyChangeFlags.IntelligenceMetadata) != 0)
        {
            Queue(nameof(IntelligenceTiles));
            Queue(nameof(HasIntelligenceTiles));
            Queue(nameof(RowIntelligenceTiles));
            Queue(nameof(HasRowIntelligenceTiles));
        }

        if ((changedFlags & (MailCopyChangeFlags.Categories | MailCopyChangeFlags.IntelligenceMetadata)) != 0)
        {
            Queue(nameof(RowTiles));
            Queue(nameof(HasRowTiles));
        }

        foreach (var changedProperty in changedProperties)
        {
            OnPropertyChanged(changedProperty);
        }
    }

    public void UpdateCategories(IReadOnlyList<MailCategory> categories)
    {
        ReplaceCategoryItems(categories);
    }
}
