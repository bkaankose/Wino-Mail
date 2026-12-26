#nullable enable
using System.Globalization;
using Wino.Core.Apple.Bindings.DeviceAi;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.DeviceAi;

namespace Wino.Platform.Apple.Services;

/// <summary>Apple Intelligence as Wino's device text model. The system downloads the model itself.</summary>
/// <param name="systemSettings">The address of the Apple Intelligence page in the system settings; null where there is none.</param>
public sealed class AppleDeviceTextModel(IExternalLauncher launcher, Uri? systemSettings) : IDeviceTextModel
{
    public DeviceTextModelKind Kind => DeviceTextModelKind.AppleIntelligence;

    public bool CanDownload => false;

    public bool CanOpenSystemSettings => systemSettings is not null;

    public Task<DeviceTextModelStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        => Task.Run(() => new DeviceTextModelStatus(DeviceAiClient.GetState() switch
        {
            DeviceAiState.Available => DeviceTextModelState.Available,
            DeviceAiState.DeviceNotEligible => DeviceTextModelState.Unsupported,
            DeviceAiState.AppleIntelligenceNotEnabled => DeviceTextModelState.TurnedOffInSystem,
            DeviceAiState.ModelNotReady => DeviceTextModelState.DownloadNeeded,
            DeviceAiState.SystemTooOld => DeviceTextModelState.SystemUpdateNeeded,
            _ => DeviceTextModelState.Failed
        }), cancellationToken);

    public Task<DeviceTextModelStatus> DownloadAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        => GetStatusAsync(cancellationToken);

    public async Task OpenSystemSettingsAsync()
    {
        if (systemSettings is not null)
            await launcher.LaunchUriAsync(systemSettings).ConfigureAwait(false);
    }

    public string? DetectLanguage(string text)
    {
        if (DeviceAiClient.DetectLanguage(text) is not { Length: > 0 } code)
            return null;

        try
        {
            return CultureInfo.GetCultureInfo(code).EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    public async Task<DeviceTextResult> GenerateAsync(string instructions, string prompt, CancellationToken cancellationToken = default)
    {
        try
        {
            var reply = await DeviceAiClient.GenerateAsync(instructions, prompt, cancellationToken).ConfigureAwait(false);
            return new DeviceTextResult(reply.Status switch
            {
                "completed" => DeviceTextResultStatus.Completed,
                "canceled" => DeviceTextResultStatus.Canceled,
                "unavailable" => DeviceTextResultStatus.Unavailable,
                "blocked" => DeviceTextResultStatus.Blocked,
                "unsupportedLanguage" => DeviceTextResultStatus.UnsupportedLanguage,
                "tooLong" => DeviceTextResultStatus.TooLong,
                _ => DeviceTextResultStatus.Failed
            }, reply.Text, reply.Error);
        }
        catch (OperationCanceledException)
        {
            return new DeviceTextResult(DeviceTextResultStatus.Canceled);
        }
        catch (Exception exception)
        {
            return new DeviceTextResult(DeviceTextResultStatus.Failed, ErrorText: exception.Message);
        }
    }
}
