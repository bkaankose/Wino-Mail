#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>
/// What shared code needs to know about a mail provider, as data. Each provider module states its own values;
/// <see cref="None"/> is what an unregistered provider type answers: every flag is off.
/// </summary>
public sealed record MailProviderTraits
{
    public static MailProviderTraits None { get; } = new();

    /// <summary>The largest message the provider accepts for sending, in bytes, when the provider documents one; null when unknown.</summary>
    public long? MaximumMessageBytes { get; init; }

    /// <summary>Signs in through the provider's interactive OAuth consent, and asks for it again when a mode is turned on.</summary>
    public bool UsesInteractiveOAuth { get; init; }

    /// <summary>The provider's own API serves calendar, contacts and To Do when the account chooses the provider as their source.</summary>
    public bool ServesModesFromProvider { get; init; }

    /// <summary>Source kind of the address books the provider creates; null when the provider serves no contacts.</summary>
    public ContactSourceKind? ProviderContactSource { get; init; }

    /// <summary>Source kind of the task lists the provider creates; null when the provider serves no To Do.</summary>
    public TaskSourceKind? ProviderTaskSource { get; init; }

    /// <summary>Address books can be created, renamed and deleted on the provider.</summary>
    public bool ManagesProviderContactCollections { get; init; }

    /// <summary>Provider tasks have checklist steps.</summary>
    public bool ManagesProviderTaskSteps { get; init; }

    /// <summary>Calendar and To Do can come from a CalDAV server configured on the account.</summary>
    public bool SupportsDavIntegration { get; init; }

    /// <summary>Mail invitations are answered through the provider's calendar API.</summary>
    public bool AnswersInvitationsThroughProvider { get; init; }

    /// <summary>Archiving moves the message into the account's Archive folder, which must exist.</summary>
    public bool ArchiveRequiresArchiveFolder { get; init; }

    /// <summary>Junk and not-junk are plain folder moves instead of a junk-state change.</summary>
    public bool MovesJunkAsFolderMove { get; init; }

    /// <summary>Category definitions live on the server and synchronize with it.</summary>
    public bool SupportsCategorySync { get; init; }

    /// <summary>
    /// The categories assigned to a mail are read from and written to the server. A provider can do this without a
    /// server category list (<see cref="SupportsCategorySync"/> off): it then knows categories by name only.
    /// </summary>
    public bool SynchronizesCategoryAssignments { get; init; }

    /// <summary>The source stamped on categories that come from the server; null when categories stay on the device.</summary>
    public MailCategorySource? CategorySource { get; init; }

    /// <summary>A contact photo can be written to the address books the provider serves (<see cref="ProviderContactSource"/>).</summary>
    public bool SupportsContactPhotoWrite { get; init; }

    /// <summary>The sender addresses (aliases) of the mailbox are read from the server.</summary>
    public bool SupportsAliasSync { get; init; }

    /// <summary>The display name and picture of the mailbox are read from the server.</summary>
    public bool SupportsProfileInfoSync { get; init; }

    public bool SupportsFocusedInbox { get; init; }

    /// <summary>A folder can be moved under another folder, or to the top level, on the server.</summary>
    public bool SupportsFolderMove { get; init; }

    public bool SupportsProviderMailFilters { get; init; }

    /// <summary>The synchronizer reads and changes the mailbox's server-side automatic reply.</summary>
    public bool SupportsAutomaticReplies { get; init; }

    /// <summary>The opt-in permission automatic replies need; null when the account's own sign-in covers them.</summary>
    public ProviderFeature? AutomaticRepliesRequiredFeature { get; init; }

    /// <summary>
    /// The provider's web settings page where the user changes the automatic reply when Wino cannot. <c>{0}</c> is the
    /// URI-escaped account address. Null when Wino manages it or the provider has none.
    /// </summary>
    public string? AutomaticRepliesWebSettingsUri { get; init; }

    /// <summary>
    /// The synchronizer runs Wino's own rules on new mail (local filters, ignored conversations, blocked senders),
    /// so the actions that depend on them are offered.
    /// </summary>
    public bool RunsLocalMailRules { get; init; }

    /// <summary>Receiving mail moved from another account needs the opt-in <see cref="ProviderFeature.CrossAccountMoveImport"/>.</summary>
    public bool MailImportRequiresAuthorization { get; init; }

    /// <summary>The server removes an event from the calendar once the user declines it.</summary>
    public bool RemovesDeclinedEvents { get; init; }

    /// <summary>A message can sit in several folders at once (labels), so one remote message maps to several local copies.</summary>
    public bool StoresMessageInSeveralFolders { get; init; }

    /// <summary>Automatic To Do and contact synchronization from the provider runs inside the quota window.</summary>
    public bool UsesQuotaWindowForTasksAndContacts { get; init; }

    /// <summary>The account's mail synchronization range limits what its first synchronization downloads.</summary>
    public bool AppliesMailSynchronizationRange { get; init; }

    /// <summary>The mail synchronization range can be widened after the first synchronization.</summary>
    public bool SupportsMailSynchronizationRangeChange { get; init; }

    /// <summary>Mail changes are tracked for the whole mailbox (the account's delta identifier), not per folder.</summary>
    public bool TracksMailChangesPerAccount { get; init; }

    /// <summary>The synchronizer can send a read receipt (an RFC 8098 disposition notification) for a received message.</summary>
    public bool SendsReadReceipts { get; init; }

    /// <summary>The synchronizer can send the mail that asks a mailing list to stop, without a draft.</summary>
    public bool SendsUnsubscribeMail { get; init; }

    /// <summary>
    /// Drafts and sent messages reach the server as the MIME Wino built, not as separate body and attachment fields.
    /// OpenPGP needs that.
    /// </summary>
    public bool SendsRawMime { get; init; }

    /// <summary>The server holds a message sent with a deferred send time and sends it then; otherwise Wino sends it at that time.</summary>
    public bool SupportsServerScheduledSend { get; init; }

    /// <summary>
    /// Other mailboxes the user can open (shared mailboxes) can be added to the account by their address and are
    /// synchronized as folder trees inside it.
    /// </summary>
    public bool SupportsSharedMailboxes { get; init; }

    /// <summary>
    /// How many messages a minute the background MIME download fetches from the server, one at a time; 0 leaves the
    /// provider out of it.
    /// </summary>
    public int MimeBackfillPerMinute { get; init; }

    /// <summary>
    /// Which Authentication-Results field of a received message the provider's own receiving server wrote, so its SPF,
    /// DKIM and DMARC verdicts can be believed. Any other field may come from the sender and is ignored.
    /// </summary>
    public AuthenticationResultsTrust AuthenticationResultsTrust { get; init; }

    /// <summary>The authserv-id, lower case, of the field to trust when <see cref="AuthenticationResultsTrust"/> is <see cref="AuthenticationResultsTrust.AuthServId"/>.</summary>
    public string? TrustedAuthServId { get; init; }

    /// <summary>What delivers live mail updates on desktop.</summary>
    public LiveCoverageKind LiveCoverage { get; init; }
}
