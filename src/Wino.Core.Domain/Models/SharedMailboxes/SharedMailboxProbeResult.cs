namespace Wino.Core.Domain.Models.SharedMailboxes;

public enum SharedMailboxProbeStatus
{
    /// <summary>The user can open the mailbox; the result carries its folder root.</summary>
    Accessible,

    /// <summary>The mailbox does not exist, or the user has no rights on it.</summary>
    NoAccess,

    /// <summary>The account's provider cannot open other mailboxes.</summary>
    NotSupported,

    /// <summary>The server could not be asked, for example because the network or the sign-in failed.</summary>
    Failed
}

/// <summary>What the account's server answered when asked whether the user can open a mailbox by its address.</summary>
public sealed record SharedMailboxProbeResult(
    SharedMailboxProbeStatus Status,
    string RootFolderId = null,
    string DisplayName = null,
    string ErrorMessage = null)
{
    public static SharedMailboxProbeResult NotSupported { get; } = new(SharedMailboxProbeStatus.NotSupported);
}
