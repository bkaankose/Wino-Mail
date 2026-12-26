namespace Wino.Core.Domain.Enums;

public enum DeviceTextModelState
{
    /// <summary>Not asked yet.</summary>
    Unknown,

    Available,

    /// <summary>The hardware cannot run the model, or the head has no model at all.</summary>
    Unsupported,

    /// <summary>The device could run the model with a newer operating system.</summary>
    SystemUpdateNeeded,

    /// <summary>The user or an administrator turned the system's AI off.</summary>
    TurnedOffInSystem,

    /// <summary>The model is not on the device yet.</summary>
    DownloadNeeded,

    Downloading,

    Failed
}
