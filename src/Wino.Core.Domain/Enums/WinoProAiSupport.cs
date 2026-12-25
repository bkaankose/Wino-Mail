namespace Wino.Core.Domain.Enums;

/// <summary>What the AI part of Wino Pro does on this device, so the window claims nothing else.</summary>
public enum WinoProAiSupport
{
    /// <summary>The device cannot run the models.</summary>
    None,

    /// <summary>Only the attachment content check runs (iPhone and iPad).</summary>
    AttachmentsOnly,

    Full
}
