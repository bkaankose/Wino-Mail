#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Organizations;

// Client copies of the Wino Mail API's organization state (GET api/v1/users/me/organization). Not part of
// Wino.Mail.Contracts yet: move them into the package before Business ships, and delete these.

/// <summary>Role values of <see cref="OrganizationSummaryDto.Role"/>.</summary>
public static class OrganizationRoles
{
    public const string Owner = "Owner";
    public const string Admin = "Admin";
    public const string Member = "Member";
}

/// <summary>Values of <see cref="OrganizationPoliciesDto.AiDisabledBy"/>.</summary>
public static class OrganizationAiDisabledBy
{
    public const string Organization = "Organization";
    public const string Group = "Group";
}

/// <summary>
/// Values of <see cref="OrganizationSummaryDto.SubscriptionStatus"/>. Only active and past due (an overdue invoice) are
/// serviceable; the app follows <see cref="OrganizationSummaryDto.IsActive"/>, not these values.
/// </summary>
public static class OrganizationSubscriptionStatuses
{
    public const string Active = "active";
    public const string PastDue = "past_due";
    public const string Canceled = "canceled";

    /// <summary>Not used since organizations are active at creation; not serviceable.</summary>
    public const string Pending = "pending";
}

/// <summary>Values of <see cref="OrganizationStateDto.Tier"/>.</summary>
public static class OrganizationTiers
{
    public const string Team = "Team";
    public const string Business = "Business";
}

/// <summary>Values of <see cref="OrganizationStateDto.Features"/>. A Team has none of them; a Business has all.</summary>
public static class OrganizationFeatures
{
    public const string Domains = "domains";
    public const string DomainJoin = "domainJoin";
    public const string AllowedAccountDomains = "allowedAccountDomains";
    public const string Presets = "presets";
    public const string GroupPolicies = "groupPolicies";
    public const string ReportQueue = "reportQueue";
    public const string PhishingPractice = "phishingPractice";
    public const string DeviceCompliance = "deviceCompliance";
    public const string SecuritySummary = "securitySummary";
    public const string Exports = "exports";
    public const string Branding = "branding";

    /// <summary>The account limit, and disabling and enabling members.</summary>
    public const string AccountControl = "accountControl";
}

/// <summary>Values of <see cref="OrganizationStateDto.AccountKind"/>.</summary>
public static class AccountKinds
{
    public const string Personal = "Personal";

    /// <summary>A work email identity that signs in with a code and has no password; only Wino Business organizations take it.</summary>
    public const string Business = "Business";
}

/// <summary>The <c>{kind}</c> of <c>GET api/v1/organizations/{id}/branding/{kind}</c>.</summary>
public static class OrganizationBrandingKinds
{
    public const string Logo = "logo";
    public const string Banner = "banner";
}

/// <summary>An organization's logo and banner; a null revision means none. The revision goes into the image address as <c>?v=</c>.</summary>
public sealed class OrganizationBrandingDto
{
    public Guid? LogoRevision { get; init; }

    public Guid? BannerRevision { get; init; }
}

/// <summary>Values of <see cref="OrganizationJoinableDto.RequestStatus"/>.</summary>
public static class OrganizationJoinRequestStatuses
{
    public const string Pending = "Pending";
}

/// <summary>Values of <see cref="JoinOrganizationResultDto.Status"/>.</summary>
public static class JoinOrganizationStatuses
{
    public const string Joined = "Joined";
    public const string Requested = "Requested";
}

/// <summary>The answer of <c>POST api/v1/organizations/join</c>.</summary>
public sealed class JoinOrganizationResultDto
{
    public string? Status { get; init; }

    public OrganizationStateDto? State { get; init; }
}

/// <summary>The answer of <c>POST api/v1/auth/business/code</c>.</summary>
public sealed class BusinessSignInCodeDto
{
    public int ExpiresInSeconds { get; init; }

    public int ResendAfterSeconds { get; init; }
}

/// <summary>API error codes of the work email sign-in and of joining a Wino Business organization.</summary>
public static class BusinessApiErrorCodes
{
    /// <summary>Wrong, expired or missing code; a wrong one carries <c>details.attemptsLeft</c>.</summary>
    public const string SignInCodeInvalid = "BUSINESS_SIGN_IN_CODE_INVALID";

    /// <summary>Three wrong codes; <c>details.blockedUntilUtc</c> and <c>Retry-After</c> say until when.</summary>
    public const string SignInBlocked = "BUSINESS_SIGN_IN_BLOCKED";

    public const string RateLimited = "RATE_LIMITED";

    /// <summary>The account limit is reached; the message is the B13 text.</summary>
    public const string OrganizationFull = "ORGANIZATION_FULL";

    public const string AccountDisabled = "ORGANIZATION_ACCOUNT_DISABLED";

    /// <summary>A Business organization takes only a work email identity, a Team only a personal account; <c>details.required</c> names the kind.</summary>
    public const string AccountKindMismatch = "ORGANIZATION_ACCOUNT_KIND_MISMATCH";

    public const string AlreadyMember = "ORGANIZATION_ALREADY_MEMBER";

    public const string InviteInvalid = "ORGANIZATION_INVITE_INVALID";
}

/// <summary>The Wino Intelligence source an organization seat adds to the API's <c>aiPack.source</c> and usage entitlement status.</summary>
public static class OrganizationAiPackBillingSources
{
    public const string Organization = "Organization";
}

/// <summary>The refusal of an Intelligence request for an organization seat, never sent for a personal AI Pack.</summary>
public static class OrganizationApiErrorCodes
{
    public const string AiOrganizationLimitReached = "AI_ORGANIZATION_LIMIT_REACHED";

    /// <summary>The response header that carries one of <see cref="OrganizationAiLimitReasons"/>.</summary>
    public const string ErrorReasonHeader = "X-Wino-Error-Reason";
}

/// <summary>Why the API refused an organization seat's Intelligence request.</summary>
public static class OrganizationAiLimitReasons
{
    /// <summary>The member used this month's allowance; Intelligence stops until the next monthly window.</summary>
    public const string AllowanceUsed = "allowance_used";
}

public sealed class OrganizationStateDto
{
    public long Revision { get; init; }

    /// <summary>"Free", "Plus" or "Business".</summary>
    public string? Plan { get; init; }

    public OrganizationEntitlementsDto? Entitlements { get; init; }

    public OrganizationSummaryDto? Organization { get; init; }

    public OrganizationPoliciesDto? Policies { get; init; }

    public OrganizationSignatureDto? Signature { get; init; }

    public List<OrganizationPendingInviteDto>? PendingInvites { get; init; }

    /// <summary>Changes whenever the organization's shared templates change; 0 without an active organization.</summary>
    public long TemplatesRevision { get; init; }

    /// <summary>Changes whenever the company directory changes; 0 when the directory is off or there is no active organization.</summary>
    public long DirectoryRevision { get; init; }

    public OrganizationSupportDto? Support { get; init; }

    public OrganizationAnnouncementDto? Announcement { get; init; }

    /// <summary>An organization the user can join by their verified company address; only sent without an organization.</summary>
    public OrganizationJoinableDto? Joinable { get; init; }

    /// <summary>Account setup presets for the organization's domains; empty without an active organization.</summary>
    public List<OrganizationAccountPresetDto>? AccountPresets { get; init; }

    /// <summary>The outgoing mail footer; null when it is off or empty.</summary>
    public OrganizationFooterDto? Footer { get; init; }

    public OrganizationWelcomeDto? Welcome { get; init; }

    /// <summary>The caller's membership; null without an active organization.</summary>
    public OrganizationMembershipDto? Membership { get; init; }

    /// <summary>Reported mail and phishing practice for the caller; null without an active organization.</summary>
    public OrganizationReportingDto? Reporting { get; init; }

    /// <summary>Whether the organization pays for the caller's Wino Intelligence; null without an active organization.</summary>
    public OrganizationMemberIntelligenceDto? Intelligence { get; init; }

    /// <summary>A billing problem for the owner and admins; members always get null.</summary>
    public OrganizationBillingNoticeDto? BillingNotice { get; init; }

    /// <summary>One of <see cref="OrganizationTiers"/>; null without an organization and from an API older than tiers.</summary>
    public string? Tier { get; init; }

    /// <summary>
    /// The <see cref="OrganizationFeatures"/> the organization has. Null from an API older than tiers, which means every
    /// feature; empty means none.
    /// </summary>
    public List<string>? Features { get; init; }

    /// <summary>One of <see cref="AccountKinds"/>; null from an API older than work email sign-in, which means personal.</summary>
    public string? AccountKind { get; init; }

    /// <summary>
    /// An admin turned the caller's account off: <see cref="Organization"/> is sent inactive, with no policies, no
    /// features and the personal entitlements.
    /// </summary>
    public bool AccessDisabled { get; init; }
}

/// <summary>Values of <see cref="OrganizationBillingNoticeDto.Kind"/>.</summary>
public static class OrganizationBillingNoticeKinds
{
    public const string InvoiceOverdue = "invoiceOverdue";
}

public sealed class OrganizationBillingNoticeDto
{
    public string? Kind { get; init; }

    /// <summary>The oldest unpaid invoice's due date; null when the API has none stored.</summary>
    public DateTimeOffset? DueUtc { get; init; }

    /// <summary>The unpaid invoice's hosted payment page; sent to the owner only.</summary>
    public string? InvoiceUrl { get; init; }
}

/// <summary>The caller's Wino Intelligence from an organization on the Intelligence plan. Members never see amounts.</summary>
public sealed class OrganizationMemberIntelligenceDto
{
    /// <summary>The organization's plan includes Wino Intelligence for the caller.</summary>
    public bool Provided { get; init; }

    /// <summary>The caller also has a personal AI Pack with access, which isn't used while the seat is on.</summary>
    public bool HasPersonalPack { get; init; }

    /// <summary>Where that personal AI Pack is billed and managed (<c>Stripe</c> or <c>AppStore</c>); null without one or from an older API.</summary>
    public string? PersonalPackSource { get; init; }

    /// <summary>When the monthly allowance window starts again; null from an older API.</summary>
    public DateTimeOffset? AllowanceResetsUtc { get; init; }
}

public sealed class OrganizationReportingDto
{
    /// <summary>Members can file reports of suspicious mail to the organization.</summary>
    public bool Portal { get; init; }

    /// <summary>A link starting with this is a practice email; null until the owner accepted the practice terms.</summary>
    public string? SimulationLinkPrefix { get; init; }

    /// <summary>The organization may send practice phishing emails; members are told so.</summary>
    public bool PracticeNotice { get; init; }

    public int Reviewed { get; init; }

    public DateTimeOffset? LatestVerdictUtc { get; init; }

    /// <summary>One of <see cref="OrganizationReportVerdicts"/>.</summary>
    public string? LatestVerdict { get; init; }
}

/// <summary>Values of <see cref="OrganizationReportRequest.Reason"/>.</summary>
public static class OrganizationReportReasons
{
    public const string Phishing = "Phishing";
    public const string Spam = "Spam";
    public const string Other = "Other";
}

/// <summary>Verdicts an admin gives a report; <see cref="Simulation"/> marks a reported practice email.</summary>
public static class OrganizationReportVerdicts
{
    public const string Phishing = "Phishing";
    public const string Spam = "Spam";
    public const string Safe = "Safe";
    public const string Simulation = "Simulation";
}

/// <summary>
/// One reported message (<c>POST api/v1/users/me/organization/reports</c>). Metadata only: the message text never leaves
/// the device, and the Message-ID is sent as a SHA-256 hash.
/// </summary>
public sealed class OrganizationReportRequest
{
    public string? MessageKey { get; init; }

    public string? SenderAddress { get; init; }

    public string? SenderName { get; init; }

    public string? Subject { get; init; }

    public DateTimeOffset? ReceivedUtc { get; init; }

    public string? Spf { get; init; }

    public string? Dkim { get; init; }

    public string? Dmarc { get; init; }

    public List<string>? LinkDomains { get; init; }

    public List<string>? AttachmentNames { get; init; }

    public List<string>? Signals { get; init; }

    public string? Reason { get; init; }

    public bool FullMessageEmailed { get; init; }

    public string? SimulationToken { get; init; }
}

public sealed class OrganizationReportResultDto
{
    public Guid Id { get; init; }

    public bool Duplicate { get; init; }

    /// <summary>The message was a practice email of the caller's organization.</summary>
    public bool Simulation { get; init; }
}

/// <summary>One of the caller's own reports (<c>GET api/v1/users/me/organization/reports</c>).</summary>
public sealed class OrganizationMemberReportDto
{
    public Guid Id { get; init; }

    public DateTimeOffset CreatedUtc { get; init; }

    public string? SenderAddress { get; init; }

    public string? Subject { get; init; }

    public string? Verdict { get; init; }

    public DateTimeOffset? VerdictUtc { get; init; }
}

/// <summary>Values of <see cref="OrganizationFooterDto.Scope"/>.</summary>
public static class OrganizationFooterScopes
{
    public const string Off = "Off";
    public const string All = "All";
    public const string External = "External";
}

public sealed class OrganizationFooterDto
{
    public string? Text { get; init; }

    public string? Scope { get; init; }

    public DateTimeOffset? UpdatedUtc { get; init; }
}

public sealed class OrganizationWelcomeDto
{
    public string? Text { get; init; }

    public string? Url { get; init; }

    public DateTimeOffset? UpdatedUtc { get; init; }
}

public sealed class OrganizationMembershipDto
{
    public DateTimeOffset? JoinedUtc { get; init; }

    public bool ProfileComplete { get; init; }
}

public sealed class OrganizationEntitlementsDto
{
    public bool UnlimitedAccounts { get; init; }

    public bool Pro { get; init; }
}

public sealed class OrganizationSummaryDto
{
    public Guid Id { get; init; }

    public string? Name { get; init; }

    public string? Role { get; init; }

    public int SeatCount { get; init; }

    public int SeatsUsed { get; init; }

    public string? SubscriptionStatus { get; init; }

    public bool IsActive { get; init; }

    public OrganizationBrandingDto? Branding { get; init; }
}

public sealed class OrganizationPoliciesDto
{
    public bool AiEnabled { get; init; } = true;

    public string? AiDisabledBy { get; init; }

    public bool RequireAppLock { get; init; }

    public bool BlockRemoteContent { get; init; }

    public bool ConfirmLinks { get; init; }

    public bool StripLinkTracking { get; init; }

    public bool AttachmentSafety { get; init; }

    public bool ShowSenderAddress { get; init; }

    public bool HideNotificationContent { get; init; }

    public bool TagExternalSenders { get; init; }

    public bool ConfirmExternalRecipients { get; init; }

    public bool SignatureIsDefault { get; init; }

    public List<string>? InternalDomains { get; init; }

    public bool RestrictAccountDomains { get; init; }

    /// <summary>The resolved list: internal and verified domains plus the extra allowed domains.</summary>
    public List<string>? AllowedAccountDomains { get; init; }

    public bool BlockCloudBackup { get; init; }

    public bool DirectoryEnabled { get; init; }

    public bool BlockPushRelay { get; init; }

    public bool BlockReadReceipts { get; init; }

    public bool BlockSenderPictureLookups { get; init; }

    public bool BlockExecutableAttachments { get; init; }

    /// <summary>One of <see cref="OrganizationAppLockEnforcement"/>; only read while <see cref="RequireAppLock"/> is on.</summary>
    public string? AppLockEnforcement { get; init; }

    /// <summary>Lower-case addresses and punycode domains the organization flagged; a domain covers its subdomains.</summary>
    public List<string>? FlaggedSenders { get; init; }

    /// <summary>The caller's own groups that turn on a setting the organization leaves off.</summary>
    public List<string>? GroupNames { get; init; }

    /// <summary>Warnings in the reader for first-time senders, look-alike domains, impersonated names and unverified mail.</summary>
    public bool SafetyTips { get; init; }

    public bool RequireUndoSend { get; init; }

    public bool ConfirmLargeSends { get; init; }

    /// <summary>Names (for example the directors) that mail from outside the company should not use.</summary>
    public List<string>? ProtectedNames { get; init; }
}

/// <summary>Values of <see cref="OrganizationPoliciesDto.AppLockEnforcement"/>.</summary>
public static class OrganizationAppLockEnforcement
{
    public const string Prompt = "Prompt";
    public const string Block = "Block";
}

/// <summary>Values of <see cref="OrganizationAccountPresetDto.Provider"/>.</summary>
public static class OrganizationPresetProviders
{
    public const string Auto = "Auto";
    public const string Google = "Google";
    public const string Microsoft = "Microsoft";
    public const string Exchange = "Exchange";
    public const string Imap = "Imap";
    public const string Pop3 = "Pop3";
}

/// <summary>Values of the preset security fields.</summary>
public static class OrganizationPresetSecurity
{
    public const string Auto = "Auto";
    public const string SslTls = "SslTls";
    public const string StartTls = "StartTls";
}

/// <summary>Values of <see cref="OrganizationAccountPresetDto.UsernameFormat"/>.</summary>
public static class OrganizationPresetUsernameFormats
{
    public const string Address = "Address";
    public const string LocalPart = "LocalPart";
    public const string Ask = "Ask";
}

/// <summary>Server settings an organization sets for one of its domains. Never carries a user name or a password.</summary>
public sealed class OrganizationAccountPresetDto
{
    public Guid Id { get; init; }

    public string? Domain { get; init; }

    public string? Provider { get; init; }

    public string? IncomingHost { get; init; }

    public int? IncomingPort { get; init; }

    public string? IncomingSecurity { get; init; }

    public string? OutgoingHost { get; init; }

    public int? OutgoingPort { get; init; }

    public string? OutgoingSecurity { get; init; }

    public string? UsernameFormat { get; init; }

    public string? CalDavUrl { get; init; }

    public string? CardDavUrl { get; init; }

    public string? ExchangeUrl { get; init; }

    public string? Note { get; init; }

    public DateTimeOffset? UpdatedUtc { get; init; }
}

public sealed class OrganizationSignatureDto
{
    public string? Html { get; init; }

    public DateTimeOffset? UpdatedUtc { get; init; }

    /// <summary>The group whose signature was chosen for the caller; null for the company signature.</summary>
    public string? GroupName { get; init; }
}

public sealed class OrganizationPendingInviteDto
{
    public Guid Id { get; init; }

    public string? OrganizationName { get; init; }

    public string? Role { get; init; }

    public string? InvitedByEmail { get; init; }

    public DateTimeOffset? ExpiresUtc { get; init; }

    public Guid? OrganizationId { get; init; }

    public Guid? LogoRevision { get; init; }

    /// <summary>One of <see cref="OrganizationTiers"/>.</summary>
    public string? Tier { get; init; }

    /// <summary>The organization reached its account limit; accepting is refused until an admin makes room.</summary>
    public bool IsFull { get; init; }
}

public sealed class OrganizationTemplateListDto
{
    public long Revision { get; init; }

    public List<OrganizationTemplateDto>? Templates { get; init; }
}

public sealed class OrganizationTemplateDto
{
    public Guid Id { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    public string? Subject { get; init; }

    public string? Html { get; init; }
}

public sealed class OrganizationSupportDto
{
    public string? Email { get; init; }

    public string? Url { get; init; }

    public string? Phone { get; init; }

    /// <summary>Where members report suspicious mail; falls back to <see cref="Email"/> when empty.</summary>
    public string? ReportEmail { get; init; }
}

public sealed class OrganizationAnnouncementDto
{
    public string? Id { get; init; }

    public string? Text { get; init; }

    public string? Url { get; init; }

    public DateTimeOffset? UpdatedUtc { get; init; }
}

/// <summary>Values of <see cref="OrganizationJoinableDto.Mode"/>.</summary>
public static class OrganizationJoinModes
{
    public const string Auto = "Auto";
    public const string Request = "Request";
}

public sealed class OrganizationJoinableDto
{
    public string? OrganizationName { get; init; }

    public string? Domain { get; init; }

    public string? Mode { get; init; }

    /// <summary>"Pending" while a request waits for an admin; null otherwise.</summary>
    public string? RequestStatus { get; init; }

    public Guid? OrganizationId { get; init; }

    public Guid? LogoRevision { get; init; }

    public Guid? BannerRevision { get; init; }

    /// <summary>The organization reached its account limit; nobody can join until an admin makes room.</summary>
    public bool IsFull { get; init; }
}

public sealed class OrganizationDirectoryDto
{
    public long Revision { get; init; }

    public List<OrganizationDirectoryEntryDto>? Entries { get; init; }

    public List<OrganizationDirectoryGroupDto>? Groups { get; init; }
}

public sealed class OrganizationDirectoryGroupDto
{
    public Guid Id { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Directory entry ids (member ids) of the group's visible members.</summary>
    public List<Guid>? MemberIds { get; init; }
}

public sealed class OrganizationDirectoryEntryDto
{
    public Guid Id { get; init; }

    public string? DisplayName { get; init; }

    public string? Email { get; init; }

    public string? JobTitle { get; init; }

    public string? Department { get; init; }

    public string? Phone { get; init; }
}

/// <summary>Values of <see cref="OrganizationDeviceReportRequest.AppLock"/>.</summary>
public static class OrganizationDeviceAppLock
{
    public const string Enabled = "Enabled";
    public const string NotSet = "NotSet";
    public const string Unsupported = "Unsupported";
}

public sealed class OrganizationDeviceReportRequest
{
    public Guid InstallationId { get; init; }

    public string? Platform { get; init; }

    public string? AppVersion { get; init; }

    public long AppliedRevision { get; init; }

    public string? AppLock { get; init; }

    public int DisallowedAccountCount { get; init; }
}
