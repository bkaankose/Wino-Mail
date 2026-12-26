#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.DeviceAi;
using Wino.Core.Domain.Models.Settings;

namespace Wino.Services.DeviceAi;

/// <summary>
/// Runs the operating system's text model for the reader. Nothing works in the background: a line is made only for the
/// message the user opened, one at a time, and the model is asked only while both switches are on.
/// </summary>
public sealed class DeviceAiService : IDeviceAiService, IDisposable
{
    private const int MaxAttempts = 3;

    private readonly IPreferencesService _preferences;
    private readonly IAccountService _accounts;
    private readonly IMailIntelligenceStore _store;
    private readonly IWinoIntelligenceCoordinator _intelligence;
    private readonly IDeviceTextModel? _model;
    private readonly ILogger _logger = Log.ForContext<DeviceAiService>();
    private readonly SemaphoreSlim _generation = new(1, 1);
    private readonly Lock _gate = new();

    private DeviceTextModelStatus _status = new(DeviceTextModelState.Unknown);
    private double _downloadProgress;
    private bool _isDownloading;
    private bool _isTipClaimed;

    public DeviceAiService(
        IPreferencesService preferences,
        IPlatformCapabilities capabilities,
        IAccountService accounts,
        IMailIntelligenceStore store,
        IWinoIntelligenceCoordinator intelligence,
        IDeviceTextModel? model = null)
    {
        _preferences = preferences;
        _accounts = accounts;
        _store = store;
        _intelligence = intelligence;
        _model = SettingAvailability.IsAvailable(PlatformSetting.DeviceTextModel, capabilities) ? model : null;

        if (_model is null)
            _status = new(DeviceTextModelState.Unsupported);
    }

    public event EventHandler? StatusChanged;

    public DeviceTextModelKind Kind => _model?.Kind ?? DeviceTextModelKind.None;

    public bool CanDownload => _model?.CanDownload == true;

    public bool CanOpenSystemSettings => _model?.CanOpenSystemSettings == true;

    public DeviceTextModelStatus Status
    {
        get
        {
            lock (_gate)
                return _status;
        }
    }

    public double DownloadProgress
    {
        get
        {
            lock (_gate)
                return _downloadProgress;
        }
    }

    public async Task<DeviceTextModelStatus> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_model is null)
            return Status;

        lock (_gate)
        {
            if (_isDownloading)
                return _status;
        }

        DeviceTextModelStatus status;
        try
        {
            status = await _model.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            status = new(DeviceTextModelState.Failed, exception.Message);
        }

        SetStatus(status, onlyWhenIdle: true);
        return Status;
    }

    public async Task DownloadAsync(CancellationToken cancellationToken = default)
    {
        if (_model is not { CanDownload: true })
            return;

        lock (_gate)
        {
            if (_isDownloading)
                return;

            _isDownloading = true;
            _downloadProgress = 0;
        }

        SetStatus(new(DeviceTextModelState.Downloading));

        DeviceTextModelStatus status;
        try
        {
            status = await _model.DownloadAsync(new DownloadProgressSink(this), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            status = new(DeviceTextModelState.DownloadNeeded);
        }
        catch (Exception exception)
        {
            status = new(DeviceTextModelState.Failed, exception.Message);
        }

        lock (_gate)
            _isDownloading = false;

        SetStatus(status);
    }

    public Task OpenSystemSettingsAsync() => _model?.OpenSystemSettingsAsync() ?? Task.CompletedTask;

    public Task<bool> IsCoveredByIntelligenceAsync(MailAccount account, CancellationToken cancellationToken = default)
        => _intelligence.IsOnForAccountAsync(account.Id, account.Preferences?.IsSemanticIndexingEnabled == true, cancellationToken);

    public async Task<DeviceAiCoverage> GetCoverageAsync(CancellationToken cancellationToken = default)
    {
        var covered = new List<string>();
        var hasUncovered = false;
        foreach (var account in await _accounts.GetAccountsAsync().ConfigureAwait(false) ?? [])
        {
            if (!account.IsMailAccessGranted)
                continue;

            if (await IsCoveredByIntelligenceAsync(account, cancellationToken).ConfigureAwait(false))
                covered.Add(string.IsNullOrWhiteSpace(account.Name) ? account.Address : account.Name);
            else
                hasUncovered = true;
        }

        return new DeviceAiCoverage(covered, hasUncovered);
    }

    public async Task<bool> CanSummarizeAsync(MailAccount account, CancellationToken cancellationToken = default)
    {
        if (!IsSummaryOn)
            return false;

        // The model can arrive, or be turned off, while Wino runs.
        if (Status.State != DeviceTextModelState.Available
            && (await RefreshAsync(cancellationToken).ConfigureAwait(false)).State != DeviceTextModelState.Available)
        {
            return false;
        }

        return !await IsCoveredByIntelligenceAsync(account, cancellationToken).ConfigureAwait(false);
    }

    public bool IsWorthSummarizing(DeviceMailSummaryRequest request) => DeviceSummaryPrompt.IsWorthSummarizing(request);

    public Task<string?> GetStoredSummaryAsync(DeviceMailSummaryRequest request, CancellationToken cancellationToken = default)
        => _model is null || !IsSummaryOn
            ? Task.FromResult<string?>(null)
            : _store.GetDeviceSummaryAsync(request.AccountId, request.FileId, HashOf(request), cancellationToken);

    public async Task<string?> SummarizeAsync(DeviceMailSummaryRequest request, CancellationToken cancellationToken = default)
    {
        if (_model is null || !IsSummaryOn || !DeviceSummaryPrompt.IsWorthSummarizing(request))
            return null;

        if (!request.IgnoreStored
            && await GetStoredSummaryAsync(request, cancellationToken).ConfigureAwait(false) is { Length: > 0 } stored)
        {
            return stored;
        }

        await _generation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var line = await GenerateAsync(_model, request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (line.Length == 0)
                return null;

            await _store.SaveDeviceSummaryAsync(request.AccountId, request.FileId, HashOf(request), line, cancellationToken).ConfigureAwait(false);
            return line;
        }
        finally
        {
            _generation.Release();
        }
    }

    public async Task<bool> TryClaimDownloadTipAsync(CancellationToken cancellationToken = default)
    {
        if (_model is null || !IsSummaryOn || _preferences.IsDeviceAiTipHidden || _isTipClaimed)
            return false;

        if ((await RefreshAsync(cancellationToken).ConfigureAwait(false)).State != DeviceTextModelState.DownloadNeeded)
            return false;

        if (!(await GetCoverageAsync(cancellationToken).ConfigureAwait(false)).HasUncoveredAccounts)
            return false;

        lock (_gate)
        {
            if (_isTipClaimed)
                return false;

            _isTipClaimed = true;
            return true;
        }
    }

    public void NeverShowDownloadTip() => _preferences.IsDeviceAiTipHidden = true;

    public void Dispose() => _generation.Dispose();

    private bool IsSummaryOn => _preferences.IsDeviceAiEnabled && _preferences.IsDeviceSummaryEnabled;

    private string HashOf(DeviceMailSummaryRequest request) => DeviceSummaryPrompt.ContentHash(request, Kind.ToString());

    private async Task<string> GenerateAsync(IDeviceTextModel model, DeviceMailSummaryRequest request, CancellationToken cancellationToken)
    {
        var instructions = DeviceSummaryPrompt.Instructions(model.DetectLanguage(request.BodyText));
        var length = DeviceSummaryPrompt.MaxBodyLength;
        for (var attempt = 1; ; attempt++)
        {
            var result = await model.GenerateAsync(instructions, DeviceSummaryPrompt.Prompt(request, length), cancellationToken).ConfigureAwait(false);
            switch (result.Status)
            {
                case DeviceTextResultStatus.Completed:
                    return DeviceSummaryPrompt.Clean(result.Text);

                // Token counts differ by language, so a text that does not fit is cut shorter.
                case DeviceTextResultStatus.TooLong when attempt < MaxAttempts:
                    length = Math.Min(length, request.BodyText.Length) / 2;
                    continue;

                case DeviceTextResultStatus.Unavailable:
                    await RefreshAsync(cancellationToken).ConfigureAwait(false);
                    return string.Empty;

                case DeviceTextResultStatus.Failed:
                    _logger.Warning("The device text model gave no summary: {Error}", result.ErrorText);
                    return string.Empty;

                default:
                    return string.Empty;
            }
        }
    }

    private void SetStatus(DeviceTextModelStatus status, bool onlyWhenIdle = false)
    {
        lock (_gate)
        {
            if (_status == status || (onlyWhenIdle && _isDownloading))
                return;

            _status = status;
        }

        _logger.Information("Device text model is {State} {Error}", status.State, status.ErrorText);
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ReportDownload(double value)
    {
        lock (_gate)
        {
            // One event per percent is enough for the page.
            if (!_isDownloading || Math.Abs(value - _downloadProgress) < 0.01)
                return;

            _downloadProgress = Math.Clamp(value, 0, 1);
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    // Progress<T> would post to a captured context and could report after the download ended.
    private sealed class DownloadProgressSink(DeviceAiService owner) : IProgress<double>
    {
        public void Report(double value) => owner.ReportDownload(value);
    }
}
