#nullable enable
using Wino.Mail.Contracts.Intelligence;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>
/// One frame of a streamed batch. <see cref="ErrorReason"/> is the <c>reason</c> an error frame names next to its error
/// code (<c>allowance_used</c>), which the contracts package does not describe yet.
/// </summary>
public sealed record MailIntelligenceStreamFrame(MailIntelligenceStreamFrameDto Frame, string? ErrorReason = null);
