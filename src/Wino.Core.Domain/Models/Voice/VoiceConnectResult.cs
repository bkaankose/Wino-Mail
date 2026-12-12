#nullable enable
using System.Net.WebSockets;

namespace Wino.Core.Domain.Models.Voice;

/// <summary>
/// An open voice interpret socket, or why it could not be opened. <see cref="ErrorCode"/> is an API error code
/// (<c>AI_PACK_REQUIRED</c>, <c>AI_QUOTA_EXCEEDED</c>...) or a <see cref="WinoAccountClientErrorCodes"/> value.
/// </summary>
/// <param name="ErrorReason">The <c>X-Wino-Error-Reason</c> header of the refusal, when the service sent one.</param>
public sealed record VoiceConnectResult(WebSocket? Socket, string? ErrorCode, string? ErrorReason = null)
{
    public static VoiceConnectResult Failed(string errorCode, string? errorReason = null) => new(null, errorCode, errorReason);
}
