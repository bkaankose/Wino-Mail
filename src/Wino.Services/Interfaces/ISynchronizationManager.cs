using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Authentication;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Services.Interfaces;

/// <summary>
/// Interface for the singleton synchronization manager that handles synchronizer instances and operations.
/// </summary>
public interface ISynchronizationManager
{
    Task<DraftUpdateIdentity> UpdateDraftAsync(DraftUpdateSnapshot snapshot, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tests IMAP server connectivity for the given server information.
    /// </summary>
    Task<ImapConnectivityTestResults> TestImapConnectivityAsync(CustomServerInformation serverInformation);

    /// <summary>
    /// Tests IMAP and SMTP connectivity, authenticating OAuth2 methods with tokens for <paramref name="oauthTokenKey"/>
    /// (the setup session key before the account exists).
    /// </summary>
    Task<ImapConnectivityTestResults> TestImapConnectivityAsync(CustomServerInformation serverInformation, IOAuthTokenService oauthTokenService, Guid oauthTokenKey);

    /// <summary>
    /// Starts a new mail synchronization for the given account.
    /// </summary>
    Task<MailSynchronizationResult> SynchronizeMailAsync(MailSynchronizationOptions options,
                                                         CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks if there is an ongoing synchronization for the given account.
    /// </summary>
    bool IsAccountSynchronizing(Guid accountId);

    /// <summary>
    /// Gets the latest centralized synchronization progress snapshot for the given account and category.
    /// </summary>
    AccountSynchronizationProgress GetSynchronizationProgress(Guid accountId, SynchronizationProgressCategory category);

    /// <summary>
    /// Queues a mail action request to the corresponding account's synchronizer with optional synchronization triggering.
    /// Pass <paramref name="allowUndo"/> false when no window can offer undo, so the request is not held in a grace period.
    /// </summary>
    Task QueueRequestAsync(IRequestBase request, Guid accountId, bool triggerSynchronization, bool allowUndo = true);

    /// <summary>
    /// Queues a grouped action that may contain requests for multiple accounts.
    /// </summary>
    Task QueueRequestPackAsync(IReadOnlyDictionary<Guid, List<IRequestBase>> requestsByAccount, bool triggerSynchronization);

    /// <summary>
    /// Queues several requests of one account. Pass <paramref name="allowUndo"/> false when the requests must not wait
    /// in an undo grace period.
    /// </summary>
    Task QueueRequestsAsync(IEnumerable<IRequestBase> requests, Guid accountId, bool triggerSynchronization, bool allowUndo = true);

    /// <summary>Whether the account's synchronizer can store mail moved from another account.</summary>
    Task<bool> CanImportMailAsync(Guid accountId);

    /// <summary>Whether the account's synchronizer can search the server.</summary>
    Task<bool> SupportsOnlineSearchAsync(Guid accountId);

    /// <summary>Stores a message moved from another account through the account's synchronizer.</summary>
    Task<MailImportResult> ImportMailAsync(Guid accountId, MailImportPackage package, CancellationToken cancellationToken = default);

    /// <summary>Opens a session that stores many messages through the account's synchronizer.</summary>
    Task<IMailImportSession> OpenMailImportSessionAsync(Guid accountId);

    /// <summary>
    /// Records the Message-ID as already announced for the account, so the synchronization that brings a moved
    /// message does not show it as new mail.
    /// </summary>
    void SuppressNewMailNotification(Guid accountId, string messageId);

    /// <summary>
    /// Raised with the account id after change requests were added to that account's synchronizer queue
    /// (after any undo delay), on the queuing thread. Mobile heads use it to schedule a flush that survives
    /// the app leaving the foreground (<see cref="IApplicationRuntime.FlushQueuedRequestsAsync"/>).
    /// </summary>
    event EventHandler<Guid> RequestsQueued;

    /// <summary>
    /// Cancels the latest undoable queued action for the given account. Returns false when no action was still
    /// waiting in its undo window, so nothing was undone.
    /// </summary>
    Task<bool> UndoLatestQueuedAction(Guid accountId);

    /// <summary>
    /// Cancels the latest undoable queued action for the given synchronizer account.
    /// </summary>
    Task UndoLatestQueuedAction(IWinoSynchronizerBase synchronizer);

    /// <summary>
    /// Whether requests of the account are still held in an undo grace period, before they reach its synchronizer queue.
    /// </summary>
    bool HasPendingUndoAction(Guid accountId);

    /// <summary>
    /// Checks whether a delete request for a mail is waiting in the undo queue.
    /// </summary>
    bool IsDeleteRequestQueued(Guid accountId, Guid uniqueMailId);

    /// <summary>
    /// Handles folder synchronization for the given account.
    /// </summary>
    Task<MailSynchronizationResult> SynchronizeFoldersAsync(Guid accountId,
                                                            CancellationToken cancellationToken = default);

    /// <summary>
    /// Handles alias synchronization for the given account.
    /// </summary>
    Task<MailSynchronizationResult> SynchronizeAliasesAsync(Guid accountId,
                                                            CancellationToken cancellationToken = default);

    /// <summary>
    /// Handles category synchronization for the given account.
    /// </summary>
    Task<MailSynchronizationResult> SynchronizeCategoriesAsync(Guid accountId,
                                                               CancellationToken cancellationToken = default);

    /// <summary>
    /// Handles profile synchronization for the given account.
    /// </summary>
    Task<MailSynchronizationResult> SynchronizeProfileAsync(Guid accountId,
                                                            CancellationToken cancellationToken = default);

    /// <summary>
    /// Handles calendar synchronization for the given account.
    /// </summary>
    Task<CalendarSynchronizationResult> SynchronizeCalendarAsync(CalendarSynchronizationOptions options,
                                                                  CancellationToken cancellationToken = default);

    Task<ContactSynchronizationResult> SynchronizeContactsAsync(ContactSynchronizationOptions options,
                                                                 CancellationToken cancellationToken = default);

    Task<TaskSynchronizationResult> SynchronizeTasksAsync(TaskSynchronizationOptions options,
                                                           CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads a MIME message for the given mail item.
    /// </summary>
    Task<string> DownloadMimeMessageAsync(MailCopy mailItem, Guid accountId,
                                         CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads the MIME of <paramref name="mailItem"/> through the same gate as <see cref="DownloadMimeMessageAsync"/>,
    /// and reports the outcome instead of logging it. Messages of every size are downloaded. Cancellation throws.
    /// </summary>
    Task<MimeDownloadResult> TryDownloadMimeAsync(MailCopy mailItem, Guid accountId, MimeDownloadPriority priority,
                                                  CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads a calendar event attachment to <paramref name="localFilePath"/>.
    /// </summary>
    Task DownloadCalendarAttachmentAsync(Wino.Core.Domain.Entities.Calendar.CalendarItem calendarItem,
                                         Wino.Core.Domain.Entities.Calendar.CalendarAttachment attachment,
                                         string localFilePath,
                                         CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new synchronizer for a newly added account.
    /// </summary>
    IWinoSynchronizerBase CreateSynchronizerForAccount(MailAccount account);

    /// <summary>
    /// Cancels ongoing synchronizations for the given account.
    /// </summary>
    Task CancelSynchronizationsAsync(Guid accountId);

    /// <summary>
    /// Destroys the synchronizer for the given account.
    /// </summary>
    Task DestroySynchronizerAsync(Guid accountId);

    /// <summary>
    /// Gets all cached synchronizers.
    /// </summary>
    IEnumerable<IWinoSynchronizerBase> GetAllSynchronizers();

    /// <summary>
    /// Gets a synchronizer for the given account ID.
    /// </summary>
    Task<IWinoSynchronizerBase> GetSynchronizerAsync(Guid accountId);

    /// <summary>
    /// Handles OAuth authentication for the specified provider.
    /// </summary>
    Task<TokenInformationEx> HandleAuthorizationAsync(MailProviderType providerType,
                                                     MailAccount account = null,
                                                     bool forceInteractive = false,
                                                     IReadOnlyCollection<ProviderFeature> requestedFeatures = null);
}
