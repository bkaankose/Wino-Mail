#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.DeviceAi;

public sealed record DeviceTextResult(DeviceTextResultStatus Status, string Text = "", string? ErrorText = null);
