namespace Wino.Core.Domain.Enums;

public enum AutomaticReplyStatus
{
    Disabled,
    AlwaysEnabled,
    Scheduled
}

public enum AutomaticReplyExternalAudience
{
    None,
    ContactsOnly,
    All
}

/// <summary>Whether Wino can read and change the automatic replies of an account, and what stands in the way.</summary>
public enum AutomaticReplyAvailability
{
    Available,
    NeedsPermission,
    ReauthorizationRequired,
    ManagedOnWeb,
    NotSupported
}
