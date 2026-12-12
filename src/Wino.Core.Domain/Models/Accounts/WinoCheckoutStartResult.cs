#nullable enable
namespace Wino.Core.Domain.Models.Accounts;

/// <param name="ErrorCode">The API's error code when Checkout did not open; null when it opened or failed without one.</param>
public sealed record WinoCheckoutStartResult(bool IsOpened, string? ErrorCode = null);
