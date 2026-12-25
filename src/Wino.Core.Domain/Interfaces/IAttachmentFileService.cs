#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Attachments;

namespace Wino.Core.Domain.Interfaces;

public interface IAttachmentFileService
{
    ValueTask<ContentTypeDetectionResult> InspectAsync(
        AttachmentFileSource source,
        CancellationToken cancellationToken = default);

    Task<AttachmentFileOperationResult> OpenAsync(
        AttachmentFileSource source,
        string workingFolderPath,
        ContentTypeDetectionResult? knownDetection,
        bool mismatchApproved,
        CancellationToken cancellationToken = default);

    /// <summary>Writes the attachment to a file under the working folder and returns its path, without opening it.</summary>
    Task<AttachmentFileOperationResult> MaterializeAsync(
        AttachmentFileSource source,
        string workingFolderPath,
        CancellationToken cancellationToken = default);

    Task<AttachmentFileOperationResult> SaveAsync(
        AttachmentFileSource source,
        string destinationFolderPath,
        string? destinationFileName = null,
        CancellationToken cancellationToken = default);
}
