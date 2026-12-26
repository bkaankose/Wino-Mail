#nullable enable
using System;

namespace Wino.Core.Domain.Models.DeviceAi;

/// <param name="BodyText">The newest message as plain text, without quoted history and signatures.</param>
/// <param name="IgnoreStored">Makes a new line even when one is stored for the same text.</param>
public sealed record DeviceMailSummaryRequest(
    Guid AccountId,
    Guid FileId,
    string Sender,
    string Subject,
    string BodyText,
    bool IgnoreStored = false);
