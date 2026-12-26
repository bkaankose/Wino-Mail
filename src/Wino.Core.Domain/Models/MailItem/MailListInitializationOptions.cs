using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;

namespace Wino.Core.Domain.Models.MailItem;

public record MailListInitializationOptions(IReadOnlyList<IMailItemFolder> Folders,
                                            FilterOptionType FilterType,
                                            SortingOptionType SortingOptionType,
                                            bool CreateThreads,
                                            bool? IsFocusedOnly,
                                            string SearchQuery,
                                            ConcurrentDictionary<Guid, bool> ExistingUniqueIds = null,
                                            List<MailCopy> PreFetchMailCopies = null,
                                            bool DeduplicateByServerId = false,
                                            bool PreservePreFetchedOrder = false,
                                            int Skip = 0,
                                            int Take = 0)
{
    public IReadOnlyList<Guid> CategoryIds { get; init; }
    public string Sender { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public DateTimeOffset? ReceivedAfterUtc { get; init; }
    public DateTimeOffset? ReceivedBeforeUtc { get; init; }
    public bool RequireAttachments { get; init; }

    /// <summary>Part of the file name of one of the mail's indexed attachments.</summary>
    public string AttachmentFileName { get; init; } = string.Empty;
    public MailReadStatusFilter ReadStatus { get; init; }
    public bool RequireFlagged { get; init; }

    /// <summary>Only mails from this kind of sender, as <see cref="Contacts.MailSenderClassifier"/> decides on the device.</summary>
    public MailSenderKind SenderKind { get; init; }
    public bool ExcludeDrafts { get; init; }
    public bool IsCategoryView => CategoryIds?.Count > 0;

    /// <summary>Lists only snoozed and back-from-snooze conversations of <see cref="Folders"/>.</summary>
    public bool IsSnoozedView { get; init; }

    /// <summary>
    /// Set by the mail service while any conversation is snoozed: the moment that decides which snoozes still hide
    /// their conversation and which ones have come back.
    /// </summary>
    public DateTime? SnoozeNowUtc { get; init; }

    /// <summary>The conditions of the virtual folder whose folders are <see cref="Folders"/>.</summary>
    public VirtualFolderQuery VirtualFolder { get; init; }

    public bool IsSearch => !string.IsNullOrWhiteSpace(SearchQuery) || !string.IsNullOrWhiteSpace(Sender) || !string.IsNullOrWhiteSpace(Subject)
        || !string.IsNullOrWhiteSpace(AttachmentFileName);
}
