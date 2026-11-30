#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Reader;

/// <summary>
/// One tracking host of the shown message: the distinct URLs from it that one rule matched, with the outcome.
/// <paramref name="Service"/> names the tracking service when the reader knows it.
/// </summary>
public sealed record MailTrackerSource(string Host, string? Service, BlockedResourceReason Reason, int Count, bool Blocked);

/// <summary>
/// The trackers the reader found in the shown message, whatever the remote content mode: <paramref name="Count"/>
/// distinct tracker URLs, <paramref name="BlockedCount"/> of them kept from loading.
/// </summary>
public sealed record MailTrackerReport(int Count, int BlockedCount, IReadOnlyList<MailTrackerSource> Sources)
{
    public static MailTrackerReport Empty { get; } = new(0, 0, Array.Empty<MailTrackerSource>());

    public int LoadedCount => Math.Max(0, Count - BlockedCount);
}
