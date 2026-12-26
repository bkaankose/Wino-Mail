#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.DeviceAi;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The generative text model of the operating system: Apple Intelligence, or the Windows AI model of a Copilot+ PC.
/// Nothing leaves the device. A head without such a model registers no implementation.
/// </summary>
public interface IDeviceTextModel
{
    DeviceTextModelKind Kind { get; }

    /// <summary>Whether <see cref="DownloadAsync"/> can start the download. Apple systems download the model themselves.</summary>
    bool CanDownload { get; }

    /// <summary>Whether <see cref="OpenSystemSettingsAsync"/> can open the right page; iOS has no address for it.</summary>
    bool CanOpenSystemSettings { get; }

    /// <summary>Asks the system; never starts a download and never loads the model.</summary>
    Task<DeviceTextModelStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Downloads the model. Call it only for a click of the user.</summary>
    /// <param name="progress">0 to 1.</param>
    Task<DeviceTextModelStatus> DownloadAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Opens the page of the system settings where the user turns the model on.</summary>
    Task OpenSystemSettingsAsync();

    /// <summary>The English name of the language <paramref name="text"/> is written in, or null when the system cannot tell.</summary>
    string? DetectLanguage(string text);

    /// <summary>Answers <paramref name="prompt"/> under <paramref name="instructions"/>. Reports failures in the result and does not throw.</summary>
    Task<DeviceTextResult> GenerateAsync(string instructions, string prompt, CancellationToken cancellationToken = default);
}
