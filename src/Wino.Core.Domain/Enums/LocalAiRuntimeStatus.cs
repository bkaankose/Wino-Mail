namespace Wino.Core.Domain.Enums;

/// <summary>What the local inference runtime reports about itself. Unknown means it has not been probed yet.</summary>
public enum LocalAiRuntimeStatus
{
    Unknown,
    Ready,
    Unsupported,
    Failed
}
