#nullable enable
using System;

namespace Wino.Core.Domain.Models.DeviceAi;

/// <param name="BodyText">The newest message as plain text, without quoted history and signatures.</param>
public sealed record DeviceMailSummaryRequest(
    Guid AccountId,
    Guid FileId,
    string Sender,
    string Subject,
    string BodyText);
