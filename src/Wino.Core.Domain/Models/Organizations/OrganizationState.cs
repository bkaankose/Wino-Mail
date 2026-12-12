#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// The last Wino Business state the API reported for the signed-in Wino Account. Policies apply only while the
/// organization is active; the API sends none otherwise.
/// </summary>
public sealed record OrganizationState(Guid? WinoAccountId, OrganizationStateDto? Payload)
{
    public static readonly OrganizationState None = new(null, null);

    public OrganizationSummaryDto? Organization => Payload?.Organization;

    public bool IsMember => Organization is not null;

    public bool IsActive => Organization?.IsActive == true;

    public string OrganizationName => Organization?.Name ?? string.Empty;

    public string Role => Organization?.Role ?? string.Empty;

    public bool IsAdmin => IsMember && (Role == OrganizationRoles.Owner || Role == OrganizationRoles.Admin);

    public bool IsOwner => IsMember && Role == OrganizationRoles.Owner;

    /// <summary>The organization's tier; an organization from an API older than tiers is a Business. Empty without one.</summary>
    public string Tier
        => !IsMember ? string.Empty
            : Payload?.Tier == OrganizationTiers.Team ? OrganizationTiers.Team
            : OrganizationTiers.Business;

    public bool IsTeam => Tier == OrganizationTiers.Team;

    /// <summary>"Wino Team" or "Wino Business"; empty without an organization.</summary>
    public string PlanDisplayName
        => !IsMember ? string.Empty
            : IsTeam ? Translator.OrganizationPlanName_Team
            : Translator.OrganizationPlanName_Business;

    /// <summary>The Settings page title: the plan name, or "Team and Business" without an organization.</summary>
    public string SettingsTitle => IsMember ? PlanDisplayName : Translator.Business_SettingsTitle;

    /// <summary>
    /// True when the organization has <paramref name="feature"/>, one of <see cref="OrganizationFeatures"/>. An API older
    /// than tiers sends no list, which means every feature; an empty list means none. False without an organization.
    /// </summary>
    public bool HasFeature(string feature)
    {
        if (!IsMember)
            return false;

        var features = Payload?.Features;
        return features is null || features.Contains(feature, StringComparer.Ordinal);
    }

    private OrganizationPoliciesDto? ActivePolicies => IsActive ? Payload?.Policies : null;

    public bool IsAiDisabled => ActivePolicies is { AiEnabled: false };

    public bool IsAiDisabledByGroup => IsAiDisabled && ActivePolicies?.AiDisabledBy == OrganizationAiDisabledBy.Group;

    /// <summary>The caller's Intelligence seat while the organization is active and its policy allows Intelligence.</summary>
    public OrganizationMemberIntelligenceDto? Intelligence => IsActive && !IsAiDisabled ? Payload?.Intelligence : null;

    /// <summary>The organization's plan includes the caller's Wino Intelligence.</summary>
    public bool ProvidesIntelligence => Intelligence?.Provided == true;

    /// <summary>When the provided monthly allowance starts again; null without one or from an older API.</summary>
    public DateTimeOffset? IntelligenceAllowanceResetsUtc => Intelligence is { Provided: true } seat ? seat.AllowanceResetsUtc : null;

    /// <summary>The caller pays for a personal AI Pack that the organization's seat replaces while it is on.</summary>
    public bool HasUnusedPersonalPack => Intelligence is { Provided: true, HasPersonalPack: true };

    /// <summary>Where the personal AI Pack of <see cref="HasUnusedPersonalPack"/> is managed; null when unknown.</summary>
    public string? UnusedPersonalPackSource => Intelligence is { Provided: true, HasPersonalPack: true } seat ? seat.PersonalPackSource : null;

    /// <summary>An unpaid invoice past its due date, for the owner and admins while the organization is still active.</summary>
    public OrganizationBillingNoticeDto? OverdueInvoice
        => IsActive && IsAdmin && Payload?.BillingNotice is { Kind: OrganizationBillingNoticeKinds.InvoiceOverdue } notice ? notice : null;

    /// <summary>The overdue invoice's hosted payment page, for the owner only; null when the API didn't send one.</summary>
    public Uri? OverdueInvoiceUri
        => IsOwner && Uri.TryCreate(OverdueInvoice?.InvoiceUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

    /// <summary>The caller's own groups that make a managed setting stricter than the organization's.</summary>
    public IReadOnlyList<string> PolicyGroupNames
        => ActivePolicies?.GroupNames is { Count: > 0 } names && HasFeature(OrganizationFeatures.GroupPolicies) ? names : Array.Empty<string>();

    public bool RequireAppLock => ActivePolicies?.RequireAppLock == true;

    public bool BlockRemoteContent => ActivePolicies?.BlockRemoteContent == true;

    public string? CompanySignatureHtml => IsActive && !string.IsNullOrWhiteSpace(Payload?.Signature?.Html) ? Payload!.Signature!.Html : null;

    public bool HasPro => Payload?.Entitlements?.Pro == true;

    public bool HasUnlimitedAccounts => Payload?.Entitlements?.UnlimitedAccounts == true;

    public int PendingInviteCount => PendingInvites.Count;

    /// <summary>Invitations the caller can accept; the API sends only those for the caller's <see cref="AccountKind"/>.</summary>
    public IReadOnlyList<OrganizationPendingInviteDto> PendingInvites
        => Payload?.PendingInvites is { Count: > 0 } invites ? invites : Array.Empty<OrganizationPendingInviteDto>();

    /// <summary>One of <see cref="AccountKinds"/>; an API older than work email sign-in means a personal account.</summary>
    public string AccountKind => Payload?.AccountKind == AccountKinds.Business ? AccountKinds.Business : AccountKinds.Personal;

    /// <summary>The Wino Account is a work email identity: it signs in with a code, has no password and buys nothing.</summary>
    public bool IsBusinessIdentity => WinoAccountId is not null && AccountKind == AccountKinds.Business;

    /// <summary>An admin turned the caller's account off in <see cref="Organization"/>; nothing of the organization applies.</summary>
    public bool IsAccessDisabled => IsMember && Payload?.AccessDisabled == true;

    /// <summary>
    /// The anonymous address of an organization's logo or banner (<see cref="OrganizationBrandingKinds"/>) on the API at
    /// <paramref name="apiBase"/>; null without an organization id or an image.
    /// </summary>
    public static Uri? BrandingImageUri(Uri? apiBase, Guid? organizationId, string kind, Guid? revision)
    {
        if (apiBase is null || organizationId is not { } id || id == Guid.Empty || revision is not { } version || version == Guid.Empty)
            return null;

        var root = apiBase.AbsoluteUri.EndsWith('/') ? apiBase : new Uri(apiBase.AbsoluteUri + "/");
        return new Uri(root, $"api/v1/organizations/{id:D}/branding/{Uri.EscapeDataString(kind)}?v={version:N}");
    }

    public long Revision => Payload?.Revision ?? 0;

    public bool ConfirmLinks => ActivePolicies?.ConfirmLinks == true;

    public bool StripLinkTracking => ActivePolicies?.StripLinkTracking == true;

    public bool AttachmentSafety => ActivePolicies?.AttachmentSafety == true;

    public bool ShowSenderAddress => ActivePolicies?.ShowSenderAddress == true;

    public bool HideNotificationContent => ActivePolicies?.HideNotificationContent == true;

    public IReadOnlyList<string> InternalDomains => ActivePolicies?.InternalDomains is { Count: > 0 } domains ? domains : Array.Empty<string>();

    /// <summary>External-mail features need at least one company domain; without one they stay off.</summary>
    public bool TagExternalSenders => ActivePolicies?.TagExternalSenders == true && InternalDomains.Count > 0;

    public bool ConfirmExternalRecipients => ActivePolicies?.ConfirmExternalRecipients == true && InternalDomains.Count > 0;

    public bool SignatureIsDefault => ActivePolicies?.SignatureIsDefault == true && CompanySignatureHtml is not null;

    public long TemplatesRevision => IsActive ? Payload?.TemplatesRevision ?? 0 : 0;

    public IReadOnlyList<string> AllowedAccountDomains => ActivePolicies?.AllowedAccountDomains is { Count: > 0 } domains ? domains : Array.Empty<string>();

    /// <summary>Account restriction needs at least one allowed domain; without one it stays off.</summary>
    public bool RestrictAccountDomains
        => ActivePolicies?.RestrictAccountDomains == true && AllowedAccountDomains.Count > 0 && HasFeature(OrganizationFeatures.AllowedAccountDomains);

    public bool BlockCloudBackup => ActivePolicies?.BlockCloudBackup == true;

    public bool DirectoryEnabled => ActivePolicies?.DirectoryEnabled == true;

    public long DirectoryRevision => IsActive ? Payload?.DirectoryRevision ?? 0 : 0;

    public OrganizationSupportDto? Support => IsActive ? Payload?.Support : null;

    public OrganizationAnnouncementDto? Announcement
        => IsActive && !string.IsNullOrWhiteSpace(Payload?.Announcement?.Text) ? Payload!.Announcement : null;

    public OrganizationJoinableDto? Joinable => IsMember ? null : Payload?.Joinable;

    /// <summary>Where "Report to IT" sends a message: the report address, else the support email, else null.</summary>
    public string? ReportAddress
        => !string.IsNullOrWhiteSpace(Support?.ReportEmail) ? Support!.ReportEmail!.Trim()
            : !string.IsNullOrWhiteSpace(Support?.Email) ? Support!.Email!.Trim()
            : null;

    /// <summary>The support email, else the support link, else empty.</summary>
    public string SupportContactText
        => !string.IsNullOrWhiteSpace(Support?.Email) ? Support!.Email!.Trim()
            : !string.IsNullOrWhiteSpace(Support?.Url) ? Support!.Url!.Trim()
            : string.Empty;

    /// <summary>
    /// True when a mail account with <paramref name="address"/> may be added. An empty address (a local-only account)
    /// is always allowed. A domain also covers its subdomains.
    /// </summary>
    public bool IsAccountAddressAllowed(string? address)
    {
        if (!RestrictAccountDomains || string.IsNullOrWhiteSpace(address))
            return true;

        var domain = NormalizedDomainOf(address);
        return domain is not null && MatchesAny(domain, AllowedAccountDomains);
    }

    public bool BlockPushRelay => ActivePolicies?.BlockPushRelay == true;

    public bool BlockReadReceipts => ActivePolicies?.BlockReadReceipts == true;

    public bool BlockSenderPictureLookups => ActivePolicies?.BlockSenderPictureLookups == true;

    public bool BlockExecutableAttachments => ActivePolicies?.BlockExecutableAttachments == true;

    /// <summary>True when the app lock is required and Wino must stay closed until it is set.</summary>
    public bool IsAppLockBlocking => RequireAppLock && ActivePolicies?.AppLockEnforcement == OrganizationAppLockEnforcement.Block;

    public IReadOnlyList<OrganizationAccountPresetDto> AccountPresets
        => IsActive && Payload?.AccountPresets is { Count: > 0 } presets && HasFeature(OrganizationFeatures.Presets)
            ? presets
            : Array.Empty<OrganizationAccountPresetDto>();

    /// <summary>The preset whose domain matches <paramref name="address"/>, or a parent domain of it; the longest match wins.</summary>
    public OrganizationAccountPresetDto? FindAccountPreset(string? address)
    {
        var presets = AccountPresets;
        if (presets.Count == 0 || string.IsNullOrWhiteSpace(address))
            return null;

        var domain = NormalizedDomainOf(address);
        if (domain is null)
            return null;

        OrganizationAccountPresetDto? best = null;
        foreach (var preset in presets)
        {
            var presetDomain = preset.Domain?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(presetDomain) || !MatchesDomain(domain, presetDomain))
                continue;

            if (best is null || presetDomain.Length > (best.Domain?.Length ?? 0))
                best = preset;
        }

        return best;
    }

    /// <summary>True when the domain of <paramref name="address"/> is one of <paramref name="domains"/> or a subdomain of one.</summary>
    public static bool IsAddressOnDomains(string? address, IReadOnlyList<string> domains)
    {
        if (domains.Count == 0 || string.IsNullOrWhiteSpace(address))
            return false;

        var domain = NormalizedDomainOf(address);
        return domain is not null && MatchesAny(domain, domains);
    }

    /// <summary>
    /// The outgoing mail footer; null unless the organization is active and has a footer for all mail, or for external
    /// mail with at least one company domain to tell external from internal.
    /// </summary>
    public OrganizationFooterDto? Footer
        => IsActive
           && Payload?.Footer is { } footer
           && !string.IsNullOrWhiteSpace(footer.Text)
           && (footer.Scope == OrganizationFooterScopes.All
               || (footer.Scope == OrganizationFooterScopes.External && InternalDomains.Count > 0))
            ? footer
            : null;

    /// <summary>
    /// True when the footer goes on a message to <paramref name="recipients"/>. "External" needs at least one recipient
    /// outside the company domains; the sender's own addresses count as internal.
    /// </summary>
    public bool ShouldAddFooter(IEnumerable<string?> recipients, IEnumerable<string>? ownAddresses = null)
    {
        var footer = Footer;
        if (footer is null)
            return false;

        if (footer.Scope == OrganizationFooterScopes.All)
            return true;

        if (InternalDomains.Count == 0)
            return false;

        var own = ownAddresses?.ToList();
        return recipients.Any(recipient => IsExternalAddress(recipient, own));
    }

    public IReadOnlyList<string> FlaggedSenders => ActivePolicies?.FlaggedSenders is { Count: > 0 } senders ? senders : Array.Empty<string>();

    /// <summary>True when <paramref name="address"/> is a flagged address, or its domain is a flagged domain or a subdomain of one.</summary>
    public bool IsFlaggedSender(string? address)
        => FlaggedSenders.Count > 0 && new FlaggedSenderMatcher(FlaggedSenders).Matches(address);

    public OrganizationWelcomeDto? Welcome
        => IsActive && !string.IsNullOrWhiteSpace(Payload?.Welcome?.Text) ? Payload!.Welcome : null;

    public DateTimeOffset? JoinedUtc => IsMember ? Payload?.Membership?.JoinedUtc : null;

    public bool IsProfileComplete => Payload?.Membership?.ProfileComplete == true;

    /// <summary>The group whose signature the caller gets; null for the company signature.</summary>
    public string? SignatureGroupName => CompanySignatureHtml is not null ? Payload?.Signature?.GroupName : null;

    public bool HasManagedDataControls => BlockPushRelay || BlockReadReceipts || BlockSenderPictureLookups || BlockExecutableAttachments;

    public bool SafetyTips => ActivePolicies?.SafetyTips == true;

    public bool RequireUndoSend => ActivePolicies?.RequireUndoSend == true;

    public bool ConfirmLargeSends => ActivePolicies?.ConfirmLargeSends == true;

    public IReadOnlyList<string> ProtectedNames => ActivePolicies?.ProtectedNames is { Count: > 0 } names ? names : Array.Empty<string>();

    private OrganizationReportingDto? ActiveReporting => IsActive ? Payload?.Reporting : null;

    /// <summary>Report to IT files a report with the organization.</summary>
    public bool IsReportPortalOn => ActiveReporting?.Portal == true && HasFeature(OrganizationFeatures.ReportQueue);

    /// <summary>A link starting with this is one of the organization's practice emails; null when practice is off.</summary>
    public string? SimulationLinkPrefix
        => ActiveReporting?.SimulationLinkPrefix is { } prefix && !string.IsNullOrWhiteSpace(prefix) && HasFeature(OrganizationFeatures.PhishingPractice)
            ? prefix
            : null;

    /// <summary>The organization may send practice phishing emails, and the member is told so.</summary>
    public bool PracticeNotice => ActiveReporting?.PracticeNotice == true && HasFeature(OrganizationFeatures.PhishingPractice);

    public DateTimeOffset? LatestReportVerdictUtc => ActiveReporting?.LatestVerdictUtc;

    public string? LatestReportVerdict => ActiveReporting?.LatestVerdict;

    /// <summary>Report to IT is offered: reports go to the organization, or a report address takes the message.</summary>
    public bool CanReport => IsActive && (IsReportPortalOn || ReportAddress is not null);

    /// <summary>
    /// The effective managed switches, keyed with the API's setting keys plus <c>appLockBlock</c>, in a fixed order.
    /// Used to name what changed between two states; nothing is stored.
    /// </summary>
    public OrganizationManagedSetting[] ManagedSettings()
        => new OrganizationManagedSetting[]
        {
            new(OrganizationManagedSettingKeys.AiDisabled, IsAiDisabled),
            new(OrganizationManagedSettingKeys.RequireAppLock, RequireAppLock),
            new(OrganizationManagedSettingKeys.AppLockBlock, IsAppLockBlocking),
            new(OrganizationManagedSettingKeys.BlockRemoteContent, BlockRemoteContent),
            new(OrganizationManagedSettingKeys.ConfirmLinks, ConfirmLinks),
            new(OrganizationManagedSettingKeys.StripLinkTracking, StripLinkTracking),
            new(OrganizationManagedSettingKeys.AttachmentSafety, AttachmentSafety),
            new(OrganizationManagedSettingKeys.ShowSenderAddress, ShowSenderAddress),
            new(OrganizationManagedSettingKeys.HideNotificationContent, HideNotificationContent),
            new(OrganizationManagedSettingKeys.TagExternalSenders, TagExternalSenders),
            new(OrganizationManagedSettingKeys.ConfirmExternalRecipients, ConfirmExternalRecipients),
            new(OrganizationManagedSettingKeys.RestrictAccountDomains, RestrictAccountDomains),
            new(OrganizationManagedSettingKeys.BlockCloudBackup, BlockCloudBackup),
            new(OrganizationManagedSettingKeys.BlockPushRelay, BlockPushRelay),
            new(OrganizationManagedSettingKeys.BlockReadReceipts, BlockReadReceipts),
            new(OrganizationManagedSettingKeys.BlockSenderPictureLookups, BlockSenderPictureLookups),
            new(OrganizationManagedSettingKeys.BlockExecutableAttachments, BlockExecutableAttachments),
            new(OrganizationManagedSettingKeys.SafetyTips, SafetyTips),
            new(OrganizationManagedSettingKeys.RequireUndoSend, RequireUndoSend),
            new(OrganizationManagedSettingKeys.ConfirmLargeSends, ConfirmLargeSends),
        };

    public bool[] ManagedSwitches()
        => ManagedSettings().Select(setting => setting.IsOn).ToArray();

    public bool HasManagedSecuritySettings => ConfirmLinks || StripLinkTracking || AttachmentSafety || ShowSenderAddress || HideNotificationContent;

    /// <summary>
    /// True when <paramref name="address"/> is outside every company domain. A domain also covers its subdomains.
    /// Addresses in <paramref name="ownAddresses"/> always count as internal.
    /// </summary>
    public bool IsExternalAddress(string? address, IEnumerable<string>? ownAddresses = null)
    {
        if (InternalDomains.Count == 0 || string.IsNullOrWhiteSpace(address))
            return false;

        var trimmed = address.Trim();
        if (ownAddresses is not null && ownAddresses.Any(own => string.Equals(own?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
            return false;

        var domain = NormalizedDomainOf(trimmed);
        if (domain is null)
            return !trimmed.EndsWith('@') && trimmed.Contains('@');

        return !MatchesAny(domain, InternalDomains);
    }

    /// <summary>The lower-case ASCII domain of <paramref name="address"/>; null when it has none or it is not a valid name.</summary>
    internal static string? NormalizedDomainOf(string address)
    {
        var trimmed = address.Trim();
        var at = trimmed.LastIndexOf('@');
        if (at < 0 || at == trimmed.Length - 1)
            return null;

        var domain = trimmed[(at + 1)..].TrimEnd('.').ToLowerInvariant();
        try
        {
            return new IdnMapping().GetAscii(domain);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool MatchesAny(string domain, IReadOnlyList<string> domains)
    {
        foreach (var candidate in domains)
        {
            if (!string.IsNullOrEmpty(candidate) && MatchesDomain(domain, candidate))
                return true;
        }

        return false;
    }

    internal static bool MatchesDomain(string domain, string candidate)
        => domain == candidate || domain.EndsWith("." + candidate, StringComparison.Ordinal);

    public static string DomainOf(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return string.Empty;

        var at = address.LastIndexOf('@');
        return at < 0 ? string.Empty : address[(at + 1)..].Trim();
    }
}
