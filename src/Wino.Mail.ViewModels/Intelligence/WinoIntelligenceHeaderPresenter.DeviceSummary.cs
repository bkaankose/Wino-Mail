#nullable enable
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.DeviceAi;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.ViewModels.DeviceAi;

namespace Wino.Mail.ViewModels.Intelligence;

/// <summary>
/// The one-line summary the operating system's text model makes of the opened message. It never sets
/// <see cref="BriefingFactText"/> or the processing state, so the message does not count as read by Wino Intelligence,
/// and a headline from the server takes its place.
/// </summary>
public sealed partial class WinoIntelligenceHeaderPresenter
{
    // Moving through the list with the arrow keys must not start the model for every message on the way.
    private static readonly TimeSpan DeviceSummaryDelay = TimeSpan.FromMilliseconds(350);

    private bool _isEncrypted;
    private DeviceMailSummaryRequest? _deviceSummaryRequest;
    private CancellationTokenSource? _deviceSummaryCancellation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeviceSummaryVisible))]
    public partial string DeviceSummaryText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeviceSummaryVisible))]
    public partial bool IsDeviceSummaryBusy { get; private set; }

    /// <summary>The reader shows the on-device line, or that it is being made. Nothing shows when the model gave no line.</summary>
    public bool IsDeviceSummaryVisible => IsDeviceSummaryBusy || DeviceSummaryText.Length > 0;

    /// <summary>Whose model makes the line; the header draws its icon after this.</summary>
    public DeviceTextModelKind DeviceModelKind => _deviceAi.Kind;

    /// <summary>"Made on this device by …", shown with the full line.</summary>
    public string DeviceSummarySourceText => DeviceAiText.MadeBy(_deviceAi.Kind);

    [RelayCommand]
    public async Task CopyDeviceSummaryAsync()
    {
        if (DeviceSummaryText.Length > 0)
            (await _clipboardService.CopyTextAsync(DeviceSummaryText)).ThrowIfNotSucceeded();
    }

    [RelayCommand]
    public async Task RemakeDeviceSummaryAsync()
    {
        if (_deviceSummaryRequest is not { } request || IsDeviceSummaryBusy)
            return;

        var previous = DeviceSummaryText;
        await RunDeviceSummaryAsync(request with { IgnoreStored = true }, TimeSpan.Zero);
        if (DeviceSummaryText.Length == 0 && _deviceSummaryRequest == request)
            DeviceSummaryText = previous;
    }

    /// <summary>Opens a new message to Wino support. It carries nothing from the mail; the user writes what is wrong.</summary>
    [RelayCommand]
    public async Task ReportDeviceSummaryAsync()
        => (await _externalLauncher.LaunchUriAsync(new Uri(
            $"{AppUrls.SupportEmail}?subject={Uri.EscapeDataString(Translator.OnDeviceAi_ReportSubject)}"))).ThrowIfNotSucceeded();

    private async Task UpdateDeviceSummaryAsync(WinoIntelligenceContext context, CancellationToken cancellationToken)
    {
        var mail = _currentMailItem?.MailCopy;
        if (_deviceAi.Kind == DeviceTextModelKind.None
            || mail?.AssignedAccount is not { } account
            || mail.IsDraft
            || _isEncrypted
            || mail.AssignedFolder?.RoleInMailbox == SpecialFolderType.Junk
            || !string.IsNullOrWhiteSpace(mail.IntelligenceMetadata?.Headline)
            || _inferenceProjection is not { } projection)
        {
            ClearDeviceSummary();
            return;
        }

        var request = new DeviceMailSummaryRequest(
            account.Id,
            mail.FileId,
            _sender,
            _subject,
            string.Join('\n', projection.Segments.Select(static segment => segment.Text)));

        if (!await _deviceAi.CanSummarizeAsync(account, cancellationToken))
        {
            if (ReferenceEquals(context, _intelligenceContext))
                ClearDeviceSummary();
            return;
        }

        // The body is rendered again for a theme change or a loaded picture; the line made for the same text stays.
        if (!ReferenceEquals(context, _intelligenceContext) || _deviceSummaryRequest == request)
            return;

        ClearDeviceSummary();
        _deviceSummaryRequest = request;
        if (_deviceAi.IsWorthSummarizing(request))
            _ = RunDeviceSummaryAsync(request, DeviceSummaryDelay);
    }

    private async Task RunDeviceSummaryAsync(DeviceMailSummaryRequest request, TimeSpan delay)
    {
        _deviceSummaryCancellation?.Cancel();
        var cancellation = _deviceSummaryCancellation = new CancellationTokenSource();
        try
        {
            if (!request.IgnoreStored && await _deviceAi.GetStoredSummaryAsync(request, cancellation.Token) is { Length: > 0 } stored)
            {
                if (_deviceSummaryCancellation == cancellation)
                    DeviceSummaryText = stored;
                return;
            }

            await Task.Delay(delay, cancellation.Token);
            if (_deviceSummaryCancellation != cancellation)
                return;

            IsDeviceSummaryBusy = true;
            DeviceSummaryText = string.Empty;
            var line = await _deviceAi.SummarizeAsync(request, cancellation.Token);
            if (_deviceSummaryCancellation == cancellation)
                DeviceSummaryText = line ?? string.Empty;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "The on-device summary failed");
        }
        finally
        {
            if (_deviceSummaryCancellation == cancellation)
            {
                _deviceSummaryCancellation = null;
                IsDeviceSummaryBusy = false;
            }

            cancellation.Dispose();
        }
    }

    private void ClearDeviceSummary()
    {
        var cancellation = _deviceSummaryCancellation;
        _deviceSummaryCancellation = null;
        _deviceSummaryRequest = null;
        cancellation?.Cancel();
        IsDeviceSummaryBusy = false;
        DeviceSummaryText = string.Empty;
    }
}
