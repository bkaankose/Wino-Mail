#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Windows.AI;
using Microsoft.Windows.AI.Text;
using Serilog;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.DeviceAi;

namespace Wino.Platform.Windows.Services;

/// <summary>
/// The language model Windows shares between apps on a Copilot+ PC (Windows App SDK, package capability systemAIModels).
/// On every other PC, and on Windows versions without the API, the state is unsupported.
/// </summary>
public sealed partial class WindowsDeviceTextModel(IExternalLauncher launcher) : IDeviceTextModel, IDisposable
{
    private static readonly Uri SystemSettings = new("ms-settings:privacy-systemaimodels");

    private readonly SemaphoreSlim _modelGate = new(1, 1);
    private LanguageModel? _model;

    public DeviceTextModelKind Kind => DeviceTextModelKind.WindowsAi;

    public bool CanDownload => true;

    public bool CanOpenSystemSettings => true;

    public Task<DeviceTextModelStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        => Task.Run(ReadStatus, cancellationToken);

    public async Task<DeviceTextModelStatus> DownloadAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var operation = LanguageModel.EnsureReadyAsync();
        operation.Progress = (_, value) => progress?.Report(value);
        var result = await operation.AsTask(cancellationToken).ConfigureAwait(false);
        if (result.Status == AIFeatureReadyResultState.Success)
            return await GetStatusAsync(cancellationToken).ConfigureAwait(false);

        Log.Warning(result.ExtendedError, "The Windows AI model could not be downloaded: {Error}", result.ErrorDisplayText);
        return new DeviceTextModelStatus(DeviceTextModelState.Failed, result.ErrorDisplayText);
    }

    public Task OpenSystemSettingsAsync() => launcher.LaunchUriAsync(SystemSettings);

    public string? DetectLanguage(string text) => null;

    public async Task<DeviceTextResult> GenerateAsync(string instructions, string prompt, CancellationToken cancellationToken = default)
    {
        try
        {
            if (ReadStatus().State != DeviceTextModelState.Available)
                return new DeviceTextResult(DeviceTextResultStatus.Unavailable);

            var model = await GetModelAsync(cancellationToken).ConfigureAwait(false);
            using var context = model.CreateContext(instructions);
            var response = await model
                .GenerateResponseAsync(context, prompt, new LanguageModelOptions { Temperature = 0.3f })
                .AsTask(cancellationToken)
                .ConfigureAwait(false);

            return response.Status switch
            {
                LanguageModelResponseStatus.Complete => new DeviceTextResult(DeviceTextResultStatus.Completed, response.Text),
                LanguageModelResponseStatus.PromptLargerThanContext => new DeviceTextResult(DeviceTextResultStatus.TooLong),
                LanguageModelResponseStatus.BlockedByPolicy
                    or LanguageModelResponseStatus.PromptBlockedByContentModeration
                    or LanguageModelResponseStatus.ResponseBlockedByContentModeration => new DeviceTextResult(DeviceTextResultStatus.Blocked),
                _ => new DeviceTextResult(MapNewerStatus(response.Status), ErrorText: response.ExtendedError?.Message ?? response.Status.ToString())
            };
        }
        catch (OperationCanceledException)
        {
            return new DeviceTextResult(DeviceTextResultStatus.Canceled);
        }
        catch (Exception exception)
        {
            // The system can replace the model while Wino runs; the next message connects again.
            await ReleaseModelAsync().ConfigureAwait(false);
            return new DeviceTextResult(DeviceTextResultStatus.Failed, ErrorText: exception.Message);
        }
    }

    public void Dispose()
    {
        _model?.Dispose();
        _model = null;
        _modelGate.Dispose();
    }

    private static DeviceTextResultStatus MapNewerStatus(LanguageModelResponseStatus status)
        => status.ToString() is "UnsupportedLanguage" or "LanguageMismatch" ? DeviceTextResultStatus.UnsupportedLanguage : DeviceTextResultStatus.Failed;

    private static DeviceTextModelStatus ReadStatus()
    {
        try
        {
            var state = LanguageModel.GetReadyState();
            return state switch
            {
                AIFeatureReadyState.Ready => new(DeviceTextModelState.Available),
                AIFeatureReadyState.NotReady => new(DeviceTextModelState.DownloadNeeded),
                AIFeatureReadyState.DisabledByUser => new(DeviceTextModelState.TurnedOffInSystem),
                AIFeatureReadyState.OSUpdateNeeded => new(DeviceTextModelState.SystemUpdateNeeded),
                AIFeatureReadyState.CapabilityMissing => new(DeviceTextModelState.Failed, state.ToString()),
                _ => new(DeviceTextModelState.Unsupported)
            };
        }
        catch (Exception exception)
        {
            // Windows versions without the API fail to activate the class.
            Log.Debug(exception, "The Windows AI model state could not be read");
            return new(DeviceTextModelState.Unsupported);
        }
    }

    private async Task<LanguageModel> GetModelAsync(CancellationToken cancellationToken)
    {
        await _modelGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _model ??= await LanguageModel.CreateAsync().AsTask(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _modelGate.Release();
        }
    }

    private async Task ReleaseModelAsync()
    {
        await _modelGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _model?.Dispose();
            _model = null;
        }
        finally
        {
            _modelGate.Release();
        }
    }
}
