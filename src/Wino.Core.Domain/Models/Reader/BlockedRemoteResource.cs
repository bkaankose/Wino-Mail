using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Reader;

/// <summary>
/// A remote resource the reader did not load. <paramref name="IsTracker"/> is true when the tracker rules matched it,
/// also when the remote content setting blocked it first and <paramref name="Reason"/> says so.
/// </summary>
public sealed record BlockedRemoteResource(string Host, string Url, BlockedResourceReason Reason, bool IsTracker = false);
