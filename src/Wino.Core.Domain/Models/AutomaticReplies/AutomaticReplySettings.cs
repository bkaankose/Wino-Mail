#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.AutomaticReplies;

/// <summary>The automatic reply of a mailbox as the server reports it. Messages are HTML.</summary>
public sealed record AutomaticReplySettings
{
    public AutomaticReplyStatus Status { get; init; }

    public AutomaticReplyExternalAudience ExternalAudience { get; init; }

    public string InternalMessageHtml { get; init; } = string.Empty;

    public string ExternalMessageHtml { get; init; } = string.Empty;

    public DateTimeOffset? ScheduledStartUtc { get; init; }

    public DateTimeOffset? ScheduledEndUtc { get; init; }

    /// <summary>The mailbox tells senders inside and outside the organization apart and has an audience choice.</summary>
    public bool SupportsExternalAudience { get; init; } = true;

    /// <summary>Senders outside the organization get a message of their own.</summary>
    public bool SupportsSeparateExternalMessage { get; init; } = true;

    /// <summary>A scheduled reply stays <see cref="AutomaticReplyStatus.Scheduled"/> on the server outside its period.</summary>
    public bool IsActiveAt(DateTimeOffset moment) => Status switch
    {
        AutomaticReplyStatus.AlwaysEnabled => true,
        AutomaticReplyStatus.Scheduled => ScheduledStartUtc is { } start
                                          && ScheduledEndUtc is { } end
                                          && start <= moment
                                          && moment < end,
        _ => false
    };
}
