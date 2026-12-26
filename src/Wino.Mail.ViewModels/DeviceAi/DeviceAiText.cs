#nullable enable
using System;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.DeviceAi;

namespace Wino.Mail.ViewModels.DeviceAi;

/// <summary>The wording of on-device AI, which names the model after the system it comes from.</summary>
public static class DeviceAiText
{
    public static string MadeBy(DeviceTextModelKind kind) => kind switch
    {
        DeviceTextModelKind.AppleIntelligence => Translator.OnDeviceAi_MadeByApple,
        DeviceTextModelKind.WindowsAi => Translator.OnDeviceAi_MadeByWindows,
        _ => string.Empty
    };

    /// <summary>Why the model cannot be used now; empty while it can or while the answer is not known yet.</summary>
    public static string Problem(DeviceTextModelKind kind, DeviceTextModelStatus status, double downloadProgress)
    {
        if (kind == DeviceTextModelKind.None)
            return string.Empty;

        var isApple = kind == DeviceTextModelKind.AppleIntelligence;
        return status.State switch
        {
            DeviceTextModelState.Unsupported => isApple ? Translator.OnDeviceAi_Apple_Unsupported : Translator.OnDeviceAi_Windows_Unsupported,
            DeviceTextModelState.SystemUpdateNeeded => isApple ? Translator.OnDeviceAi_Apple_UpdateNeeded : Translator.OnDeviceAi_Windows_UpdateNeeded,
            DeviceTextModelState.TurnedOffInSystem => isApple ? Translator.OnDeviceAi_Apple_TurnedOff : Translator.OnDeviceAi_Windows_TurnedOff,
            DeviceTextModelState.DownloadNeeded => isApple ? Translator.OnDeviceAi_Apple_DownloadNeeded : Translator.OnDeviceAi_Windows_DownloadNeeded,
            DeviceTextModelState.Downloading => downloadProgress > 0
                ? string.Format(Translator.OnDeviceAi_DownloadingFormat, Math.Round(downloadProgress * 100))
                : Translator.OnDeviceAi_Downloading,
            DeviceTextModelState.Failed => string.IsNullOrWhiteSpace(status.ErrorText)
                ? Translator.OnDeviceAi_Failed
                : string.Format(Translator.OnDeviceAi_FailedFormat, status.ErrorText),
            _ => string.Empty
        };
    }
}
