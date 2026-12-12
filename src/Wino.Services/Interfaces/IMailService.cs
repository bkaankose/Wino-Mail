using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MailKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.MailItem;
using Wino.Services.Models.MailItem;

namespace Wino.Services.Interfaces;

public interface IMailService
{
    Task<MailCopy> GetSingleMailItemAsync(string mailCopyId, string remoteFolderId);
    Task<MailCopy> GetSingleMailItemAsync(Guid uniqueMailId);
    Task<MailCopy> DiscardLocalDraftAsync(Guid accountId, Guid uniqueMailId);

    /// <summary>
    /// Returns the single mail item with the given mail copy id.
    /// Caution: This method is not safe. Use other overrides.
    /// </summary>
    Task<MailCopy> GetSingleMailItemAsync(string mailCopyId);

    /// <summary>
    /// Returns the multiple mail item with the given mail copy ids.
    /// Caution: This method is not safe. Use other overrides.
    /// </summary>
    Task<List<MailCopy>> GetMailItemsAsync(IEnumerable<string> mailCopyIds);

    /// <summary>The mail copies with these unique ids, in the order given, without hydration; missing ids are skipped.</summary>
    Task<List<MailCopy>> GetMailCopiesByUniqueIdsAsync(IReadOnlyList<Guid> uniqueIds);
    Task<MailFetchPage> FetchMailPageAsync(MailListInitializationOptions options, MailFetchCursor cursor = null, CancellationToken cancellationToken = default);
    Task<List<MailCopy>> FetchMailsAsync(MailListInitializationOptions options, CancellationToken cancellationToken = default);
    Task<int> CountMailsAsync(MailListInitializationOptions options, CancellationToken cancellationToken = default);
    Task<List<MailCopy>> FetchPinnedMailsAsync(MailListInitializationOptions options, CancellationToken cancellationToken = default);
    Task HydrateIntelligenceMetadataAsync(IReadOnlyCollection<MailCopy> mailCopies, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes all mail copies for all folders.
    /// </summary>
    /// <param name="accountId">Account to remove from</param>
    /// <param name="mailCopyId">Mail copy id to remove.</param>
    Task DeleteMailAsync(Guid accountId, string mailCopyId);
    Task DeleteMailsAsync(Guid accountId, IEnumerable<string> mailCopyIds);

    Task ChangeReadStatusAsync(string mailCopyId, bool isRead);
    Task ChangeFlagStatusAsync(string mailCopyId, bool isFlagged);
    Task ChangePinnedStatusAsync(IEnumerable<Guid> uniqueMailIds, bool isPinned);
    Task ApplyMailStateUpdatesAsync(IEnumerable<MailCopyStateUpdate> updates);

    Task CreateAssignmentAsync(Guid accountId, string mailCopyId, string remoteFolderId);
    Task DeleteAssignmentAsync(Guid accountId, string mailCopyId, string remoteFolderId);
    Task CreateAssignmentsAsync(Guid accountId, IEnumerable<MailFolderAssignmentUpdate> assignments);
    Task DeleteAssignmentsAsync(Guid accountId, IEnumerable<MailFolderAssignmentUpdate> assignments);

    Task<bool> CreateMailAsync(Guid accountId, NewMailItemPackage package);
    Task CreateMailsAsync(Guid accountId, IReadOnlyList<NewMailItemPackage> packages);

    /// <summary>
    /// Maps new mail item with the existing local draft copy.
    /// In case of failure, it returns false.
    /// Then synchronizers must insert a new mail item.
    /// </summary>
    /// <param name="accountId">Id of the account. It's important to map to the account since if the user use the same account with different providers, this call must map the correct one.</param>
    /// <param name="localDraftCopyUniqueId">UniqueId of the local draft copy.</param>
    /// <param name="newMailCopyId">New assigned remote mail item id.</param>
    /// <param name="newDraftId">New assigned draft id if exists.</param>
    /// <param name="newThreadId">New message's thread/conversation id.</param>
    /// <returns>True if mapping is done. False if local copy doesn't exists.</returns>
    Task<bool> MapLocalDraftAsync(Guid accountId, Guid localDraftCopyUniqueId, string newMailCopyId, string newDraftId, string newThreadId);
    Task<bool> RefreshMappedDraftMetadataAsync(Guid accountId, Guid uniqueId, MailCopy remoteCopy);

    Task<bool> MapLocalDraftAsync(Guid accountId, Guid localDraftCopyUniqueId, string newMailCopyId, string newDraftId, string newThreadId, uint imapUid, uint imapUidValidity);

    Task MarkDraftSyncFailedAsync(Guid mailUniqueId, string error);

    Task MarkDraftSyncAttemptAsync(Guid mailUniqueId);

    Task<List<MailCopy>> GetUnsyncedLocalDraftsAsync(Guid accountId);

    /// <summary>
    /// Maps new mail item with the existing local draft copy.
    /// </summary>
    /// <param name="newMailCopyId"></param>
    /// <param name="newDraftId"></param>
    /// <param name="newThreadId"></param>
    Task MapLocalDraftAsync(string newMailCopyId, string newDraftId, string newThreadId);

    Task UpdateDraftIdentityAsync(Guid accountId, Guid uniqueId, DraftUpdateIdentity identity);
    /// <summary>
    /// Copies the compose metadata onto the stored draft.
    /// </summary>
    /// <returns>False when the draft no longer exists for the account (deleted or sent meanwhile); nothing is written.</returns>
    Task<bool> SaveDraftMetadataAsync(Guid accountId, MailCopy snapshot);

    Task UpdateMailAsync(MailCopy mailCopy);

    /// <summary>
    /// Gets the new inserted unread mails after the synchronization.
    /// </summary>
    /// <param name="accountId">Account id.</param>
    /// <param name="downloadedMailCopyIds">
    /// Mail ids that synchronizer tried to download. If there was an issue with the
    /// Items that tried and actually downloaded may differ. This function will return only new inserted ones.
    /// </param>
    /// <returns>Newly inserted unread mails in any folder of the account, one copy per message.</returns>
    Task<List<MailCopy>> GetDownloadedUnreadMailsAsync(Guid accountId, IEnumerable<string> downloadedMailCopyIds);

    /// <summary>
    /// Returns the account that this mail copy unique id is assigned.
    /// Used in toast notification handler.
    /// </summary>
    /// <param name="uniqueMailId">Unique id of the mail item.</param>
    /// <returns>Account that mail belongs to.</returns>
    Task<MailAccount> GetMailAccountByUniqueIdAsync(Guid uniqueMailId);

    /// <summary>
    /// Checks whether the given mail copy id exists in the database.
    /// Safely used for Outlook to prevent downloading the same mail twice.
    /// For Gmail, it should be avoided since one mail may belong to multiple folders.
    /// </summary>
    /// <param name="mailCopyId">Native mail id of the message.</param>
    Task<bool> IsMailExistsAsync(string mailCopyId);

    Task<bool> IsMailExistsAsync(Guid accountId, Guid mailUniqueId);

    /// <summary>
    /// Checks whether the given mail copy ids exists in the database.
    /// Safely used for Outlook to prevent downloading the same mail twice.
    /// For Gmail, it should be avoided since one mail may belong to multiple folders.
    /// </summary>
    /// <param name="mailCopyIds">Native mail id of the messages.</param>
    /// <returns>List of Mail ids that already exists in the database.</returns>
    Task<List<string>> AreMailsExistsAsync(IEnumerable<string> mailCopyIds);

    /// <summary>
    /// Returns all mails for given folder id.
    /// </summary>
    /// <param name="folderId">Folder id to get mails for</param>
    Task<List<MailCopy>> GetMailsByFolderIdAsync(Guid folderId);
    Task<List<MailCopy>> GetImapSynchronizationMailsAsync(Guid folderId);

    /// <summary>
    /// Returns all unread mails for given folder id.
    /// </summary>
    /// <param name="folderId">Folder id to get unread mails for.</param>
    Task<List<MailCopy>> GetUnreadMailsByFolderIdAsync(Guid folderId);
    Task<Dictionary<string, int>> GetUnreadSenderCountsAsync(
        IReadOnlyCollection<Guid> folderIds,
        IReadOnlyCollection<string> senderAddresses,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether the mail exists in the folder.
    /// When deciding Create or Update existing mail, we need to check if the mail exists in the folder.
    /// </summary>
    /// <param name="mailCopyId">MailCopy id</param>
    /// <param name="folderId">Folder's local id.</param>
    /// <returns>Whether mail exists in the folder or not.</returns>
    Task<bool> IsMailExistsAsync(string mailCopyId, Guid folderId);

    /// <summary>
    /// Creates a draft MailCopy and MimeMessage based on the given options.
    /// For forward/reply it would include the referenced message.
    /// </summary>
    /// <param name="accountId">AccountId which should have new draft.</param>
    /// <param name="draftCreationOptions">Options like new email/forward/draft.</param>
    /// <returns>Draft MailCopy and Draft MimeMessage as base64.</returns>
    Task<(MailCopy draftMailCopy, string draftBase64MimeMessage)> CreateDraftAsync(Guid accountId, DraftCreationOptions draftCreationOptions);

    /// <summary>
    /// Finds a mail copy in the given account by RFC Message-Id.
    /// Returns null when no local match exists.
    /// </summary>
    Task<MailCopy> GetMailCopyByMessageIdAsync(Guid accountId, string messageId);

    /// <summary>Flagged mails of every account, newest first, outside Deleted items and Junk; one copy per message.</summary>
    Task<List<MailCopy>> GetFlaggedMailsAsync(int maxCount);

    /// <summary>
    /// Returns ids 
    /// </summary>
    /// <param name="folderId"></param>
    /// <param name="uniqueIds"></param>
    /// <returns></returns>
    Task<List<MailCopy>> GetExistingMailsAsync(Guid folderId, IEnumerable<UniqueId> uniqueIds);

    /// <summary>
    /// Creates a new mail from a package without doing any existence check.
    /// Use it with caution.
    /// </summary>
    /// <param name="account">Account that mail belongs to.</param>
    /// <param name="mailItemFolder">Assigned folder.</param>
    /// <param name="package">Mail creation package.</param>
    /// <returns></returns>
    Task CreateMailRawAsync(MailAccount account, MailItemFolder mailItemFolder, NewMailItemPackage package);

    /// <summary>
    /// Checks whether the account has any draft mail locally.
    /// </summary>
    /// <param name="accountId">Account id.</param>
    Task<bool> HasAccountAnyDraftAsync(Guid accountId);

    /// <summary>
    /// Compares the ids returned from online search result for Archive folder against the local database.
    /// </summary>
    /// <param name="archiveFolderId">Archive folder id.</param>
    /// <param name="onlineArchiveMailIds">Retrieved MailCopy ids from search result.</param>
    /// <returns>Result model that contains added and removed mail copy ids.</returns>
    Task<GmailArchiveComparisonResult> GetGmailArchiveComparisonResultAsync(Guid archiveFolderId, List<string> onlineArchiveMailIds);

    /// <summary>
    /// Returns all mail copies for the account created before the given UTC date.
    /// </summary>
    Task<List<MailCopy>> GetMailCopiesBeforeDateAsync(Guid accountId, DateTime cutoffDateUtc);

    /// <summary>
    /// What the account knows about a sender, for the first-contact safety tip: whether another message from
    /// <paramref name="address"/> exists besides the open one, and whether the account has synced at least
    /// <paramref name="minimumMailCount"/> messages at all. The open message is excluded by its server id and Message-ID,
    /// so its other copies (Gmail labels, a message stored in two folders) don't count.
    /// </summary>
    Task<(bool HasOtherMail, bool HasEnoughMail)> GetSenderHistoryAsync(Guid accountId, string address, Guid excludeUniqueId, string? excludeMailId, string? excludeMessageId, int minimumMailCount);
}
