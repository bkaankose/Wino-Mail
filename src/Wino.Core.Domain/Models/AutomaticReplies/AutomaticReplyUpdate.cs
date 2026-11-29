#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.AutomaticReplies;

/// <summary>
/// The automatic reply the user wants. A null message or audience keeps what the server has, so formatting written in
/// another app survives as long as that message is not edited here.
/// </summary>
public sealed record AutomaticReplyUpdate(AutomaticReplyStatus Status)
{
    public DateTimeOffset? ScheduledStartUtc { get; init; }

    public DateTimeOffset? ScheduledEndUtc { get; init; }

    public AutomaticReplyExternalAudience? ExternalAudience { get; init; }

    public string? InternalMessageHtml { get; init; }

    public string? ExternalMessageHtml { get; init; }
}
