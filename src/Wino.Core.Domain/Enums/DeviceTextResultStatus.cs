namespace Wino.Core.Domain.Enums;

public enum DeviceTextResultStatus
{
    Completed,
    Canceled,
    Unavailable,

    /// <summary>The system's content safety stopped the prompt or the answer.</summary>
    Blocked,

    UnsupportedLanguage,

    /// <summary>The prompt does not fit the model's context.</summary>
    TooLong,

    Failed
}
