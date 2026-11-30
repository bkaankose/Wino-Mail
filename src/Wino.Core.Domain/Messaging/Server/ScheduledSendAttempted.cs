#nullable enable
using System;

namespace Wino.Core.Domain.Messaging.Server;

/// <summary>A synchronizer ran the send of a scheduled draft. Sent through the default messenger.</summary>
public record ScheduledSendAttempted(Guid ScheduledSendId, bool Succeeded, string? Error);
