#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Api.Contracts.Users;

namespace Wino.Services;

/// <summary>
/// The plaintext of a sync snapshot. Every section is optional so older and newer builds can read
/// each other's documents; a missing section means "not exported". Local ids never travel:
/// per-account items name their account by address and provider, and everything else by name.
/// </summary>
internal sealed class WinoSyncSnapshotDocument
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public DateTime ExportedAtUtc { get; set; }
    public string? PreferencesJson { get; set; }
    public List<UserMailboxSyncItemDto>? Mailboxes { get; set; }
    public List<SnapshotTemplate>? Templates { get; set; }
    public List<SnapshotShortcut>? Shortcuts { get; set; }
    public List<SnapshotRemoteContentRule>? RemoteContentRules { get; set; }
    public List<SnapshotFilter>? Filters { get; set; }
    public List<SnapshotCategory>? Categories { get; set; }
    public List<SnapshotAlias>? Aliases { get; set; }
    public List<SnapshotMergedInbox>? MergedInboxes { get; set; }

    /// <summary>
    /// Which modes each mailbox had turned on. The server mailbox contract only carries calendar
    /// consent, so the rest travels here. A missing section restores with contacts and To Do off.
    /// </summary>
    public List<SnapshotAccountCapabilities>? AccountCapabilities { get; set; }
    public SyncSnapshotAppearance? Appearance { get; set; }

    /// <summary>
    /// The real authentication methods and OAuth registration of mailboxes that sign in with OAuth2.
    /// <see cref="Mailboxes"/> carries <c>Auto</c> for them, because older builds fall back to PLAIN for IMAP and
    /// throw for SMTP on a method they do not know. Never holds tokens.
    /// </summary>
    public List<SnapshotOAuthProfile>? OAuthProfiles { get; set; }
}

internal sealed class SnapshotTemplate
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string HtmlContent { get; set; } = string.Empty;

    /// <summary>Null in snapshots written before templates had a subject; such an import keeps the local subject.</summary>
    public string? Subject { get; set; }

    /// <summary>Null in snapshots written before templates had recipients and a signature; such an import keeps the local values.</summary>
    public string? To { get; set; }

    /// <summary>An <see cref="Wino.Core.Domain.Enums.EmailTemplateSignatureKind"/>.</summary>
    public int? SignatureKind { get; set; }

    // A signature id differs between devices, so the account and the name find it.
    public string? SignatureAccountAddress { get; set; }
    public int? SignatureProviderType { get; set; }
    public string? SignatureName { get; set; }
}

internal sealed class SnapshotShortcut
{
    public int Mode { get; set; }
    public string Key { get; set; } = string.Empty;
    public int ModifierKeys { get; set; }
    public int Action { get; set; }
    public bool IsEnabled { get; set; }
}

/// <summary>
/// A remote content sender rule. Rules match by pattern on import.
/// </summary>
internal sealed class SnapshotRemoteContentRule
{
    public string Pattern { get; set; } = string.Empty;
    public int Policy { get; set; }
    public int Source { get; set; }
    public DateTime CreatedUtc { get; set; }
}

internal sealed class SnapshotFilter
{
    public string AccountAddress { get; set; } = string.Empty;
    public int ProviderType { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SourceRemoteFolderId { get; set; } = string.Empty;
    public int MatchMode { get; set; }
    public bool IsEnabled { get; set; }
    public int Sequence { get; set; }
    public bool StopProcessing { get; set; }
    public List<SnapshotFilterCondition> Conditions { get; set; } = [];
    public List<SnapshotFilterAction> Actions { get; set; } = [];
}

internal sealed class SnapshotFilterCondition
{
    public int Order { get; set; }
    public int Field { get; set; }
    public int Operator { get; set; }
    public string Value { get; set; } = string.Empty;
}

internal sealed class SnapshotFilterAction
{
    public int Order { get; set; }
    public int Type { get; set; }
    public string? TargetRemoteFolderId { get; set; }
}

internal sealed class SnapshotCategory
{
    public string AccountAddress { get; set; } = string.Empty;
    public int ProviderType { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsFavorite { get; set; }
    public string? BackgroundColorHex { get; set; }
    public string? TextColorHex { get; set; }
    public int Source { get; set; }
}

internal sealed class SnapshotAlias
{
    public string AccountAddress { get; set; } = string.Empty;
    public int ProviderType { get; set; }
    public string AliasAddress { get; set; } = string.Empty;
    public string? ReplyToAddress { get; set; }
    public string? AliasSenderName { get; set; }
}

internal sealed class SnapshotMergedInbox
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Missing in snapshots from builds before account groups, whose groups were all combined.</summary>
    public bool? CombineFolders { get; set; }

    public string? ColorKey { get; set; }

    /// <summary>The stored <see cref="Wino.Core.Domain.Enums.AccountGroupIcon"/> value.</summary>
    public int? Icon { get; set; }

    public List<SnapshotMailboxReference> Members { get; set; } = [];
}

internal sealed class SnapshotAccountCapabilities
{
    public string AccountAddress { get; set; } = string.Empty;
    public int ProviderType { get; set; }
    public bool IsCalendarEnabled { get; set; }
    public int CalendarIntegrationSource { get; set; }
    public bool IsContactsEnabled { get; set; }
    public int ContactIntegrationSource { get; set; }

    /// <summary>
    /// CardDAV endpoint of a custom mailbox. The server mailbox contract only carries the CalDAV one.
    /// </summary>
    public string? CardDavServiceUrl { get; set; }
    public bool IsTasksEnabled { get; set; }
    public int TaskIntegrationSource { get; set; }

    /// <summary>
    /// The Entra app an Outlook mailbox signs in with. Absent for the legacy app, so restored accounts stay on their client.
    /// </summary>
    public string? OutlookClientId { get; set; }
}

internal sealed class SnapshotOAuthProfile
{
    public string AccountAddress { get; set; } = string.Empty;
    public int ProviderType { get; set; }
    public int IncomingAuthenticationMethod { get; set; }
    public int OutgoingAuthenticationMethod { get; set; }
    public SnapshotOAuthClientProfile? Profile { get; set; }
}

internal sealed class SnapshotOAuthClientProfile
{
    public string Issuer { get; set; } = string.Empty;
    public string? AuthorizationEndpoint { get; set; }
    public string? TokenEndpoint { get; set; }
    public string? RevocationEndpoint { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string Scopes { get; set; } = string.Empty;
    public string? Resource { get; set; }
    public int RedirectKind { get; set; }
    public int? LoopbackPort { get; set; }
    public int TrustSource { get; set; }
    public int SaslMechanism { get; set; }
}

internal sealed class SnapshotMailboxReference
{
    public string AccountAddress { get; set; } = string.Empty;
    public int ProviderType { get; set; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(WinoSyncSnapshotDocument))]
[JsonSerializable(typeof(List<UserMailboxSyncItemDto>))]
[JsonSerializable(typeof(List<SnapshotOAuthProfile>))]
internal sealed partial class WinoSyncSnapshotJsonContext : JsonSerializerContext;
