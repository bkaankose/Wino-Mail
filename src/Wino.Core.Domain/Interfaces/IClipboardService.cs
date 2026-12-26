using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Platform;

namespace Wino.Core.Domain.Interfaces;

public interface IClipboardService
{
    Task<PlatformOperationResult> CopyTextAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Puts existing files on the clipboard. Unavailable where the platform does not support it.</summary>
    Task<PlatformOperationResult> CopyFilesAsync(IReadOnlyList<string> filePaths, CancellationToken cancellationToken = default)
        => Task.FromResult(new PlatformOperationResult(PlatformOperationStatus.Unavailable));
}
