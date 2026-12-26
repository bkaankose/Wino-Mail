#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.DeviceAi;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// On-device AI: the free features the operating system's own text model provides. Wino Intelligence comes first; an
/// account it is on for gets nothing from here.
/// </summary>
public interface IDeviceAiService
{
    DeviceTextModelKind Kind { get; }

    bool CanDownload { get; }

    bool CanOpenSystemSettings { get; }

    /// <summary>The last known state; <see cref="DeviceTextModelState.Unknown"/> until the first <see cref="RefreshAsync"/>.</summary>
    DeviceTextModelStatus Status { get; }

    /// <summary>Download progress from 0 to 1 while the state is <see cref="DeviceTextModelState.Downloading"/>.</summary>
    double DownloadProgress { get; }

    /// <summary>Raised on any thread when <see cref="Status"/> or <see cref="DownloadProgress"/> changes.</summary>
    event EventHandler? StatusChanged;

    Task<DeviceTextModelStatus> RefreshAsync(CancellationToken cancellationToken = default);

    Task DownloadAsync(CancellationToken cancellationToken = default);

    Task OpenSystemSettingsAsync();

    /// <summary>Whether Wino Intelligence is on for the account: subscription, consent and the account's own switch.</summary>
    Task<bool> IsCoveredByIntelligenceAsync(MailAccount account, CancellationToken cancellationToken = default);

    Task<DeviceAiCoverage> GetCoverageAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether a line can be made for a message of this account now: both switches are on, the model is available and
    /// Wino Intelligence is off for the account.
    /// </summary>
    Task<bool> CanSummarizeAsync(MailAccount account, CancellationToken cancellationToken = default);

    /// <summary>False for a text that is about as short as its summary would be.</summary>
    bool IsWorthSummarizing(DeviceMailSummaryRequest request);

    /// <summary>The stored line for the same text, or null.</summary>
    Task<string?> GetStoredSummaryAsync(DeviceMailSummaryRequest request, CancellationToken cancellationToken = default);

    /// <summary>One line about the message in its own language, or null when the model gave none. Runs one message at a time.</summary>
    Task<string?> SummarizeAsync(DeviceMailSummaryRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the shell should tell the user that the model is not downloaded yet. True at most once per app run, and
    /// never again after <see cref="NeverShowDownloadTip"/>.
    /// </summary>
    Task<bool> TryClaimDownloadTipAsync(CancellationToken cancellationToken = default);

    void NeverShowDownloadTip();
}
