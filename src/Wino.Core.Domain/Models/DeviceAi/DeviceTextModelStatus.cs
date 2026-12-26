#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.DeviceAi;

/// <param name="ErrorText">What the system reported with <see cref="DeviceTextModelState.Failed"/>; null otherwise.</param>
public sealed record DeviceTextModelStatus(DeviceTextModelState State, string? ErrorText = null);
