namespace Wino.Core.Domain.Enums;

public enum MimeDownloadResult
{
    Downloaded,

    /// <summary>The message was already stored on this device; nothing was downloaded.</summary>
    AlreadyPresent,

    /// <summary>The server no longer has the message; the local copy was removed.</summary>
    NotFound,

    /// <summary>The provider refused the download because of its rate limit.</summary>
    Throttled,

    /// <summary>The server reported the message as larger than the caller accepts.</summary>
    TooLarge,

    /// <summary>The server could not be reached (no network, name resolution, a dropped connection or a timeout); the message itself is not at fault.</summary>
    Offline,

    /// <summary>The account needs attention, or the server refused its sign-in or token.</summary>
    AuthenticationFailed,

    Failed
}
