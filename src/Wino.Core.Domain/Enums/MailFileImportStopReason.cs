namespace Wino.Core.Domain.Enums;

/// <summary>Why an import ended before it tried every message.</summary>
public enum MailFileImportStopReason
{
    None,

    /// <summary>The account has not granted, or has withdrawn, the permission the import needs.</summary>
    PermissionRequired,

    /// <summary>The server refused the sign-in for the import protocol.</summary>
    SignInRejected,

    FolderCreationFailed,

    /// <summary>Several messages failed one after another, so the connection or the server has a problem.</summary>
    TooManyFailures,

    FileUnreadable
}
