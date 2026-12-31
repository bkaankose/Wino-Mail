#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Attachments;

namespace Wino.Services;

internal sealed class AttachmentFileService(
    IContentTypeDetectionService contentTypeDetectionService,
    IExternalLauncher externalLauncher,
    IAttachmentPlatformService attachmentPlatformService,
    IApplicationConfiguration applicationConfiguration,
    IWinoLogger logger) : IAttachmentFileService
{
    // Windows Attachment Services and StorageFile reject paths of MAX_PATH (260, with the terminating null) or more,
    // although .NET can write them.
    private const int MaxShellPathLength = 259;

    // The Linux and Android file systems limit a name to 255 UTF-8 bytes, which is about 127 Hebrew or Arabic letters.
    private const int MaxUnixFileNameBytes = 255;

    private static readonly string[] ReservedNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    ];

    public async ValueTask<ContentTypeDetectionResult> InspectAsync(
        AttachmentFileSource source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        try
        {
            await using var content = await source.OpenReadAsync(cancellationToken).ConfigureAwait(false);
            return await contentTypeDetectionService
                .DetectAsync(content, source.FileName, source.DeclaredMimeType, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.CaptureException(ex, "AttachmentContentTypeInspection");
            return new ContentTypeDetectionResult(ContentTypeDetectionStatus.Failed);
        }
    }

    public async Task<AttachmentFileOperationResult> OpenAsync(
        AttachmentFileSource source,
        string workingFolderPath,
        ContentTypeDetectionResult? knownDetection,
        bool mismatchApproved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        try
        {
            var detection = knownDetection ?? await InspectAsync(source, cancellationToken);
            if (detection.RequiresOpenConfirmation && !mismatchApproved)
            {
                return new AttachmentFileOperationResult(
                    AttachmentFileOperationStatus.ConfirmationRequired,
                    Detection: detection);
            }

            if (source.Origin == AttachmentFileOrigin.Local &&
                !string.IsNullOrWhiteSpace(source.LocalFilePath) &&
                File.Exists(source.LocalFilePath))
            {
                var launch = await externalLauncher.LaunchFileAsync(source.LocalFilePath, cancellationToken);
                return new AttachmentFileOperationResult(
                    MapLaunchStatus(launch.Status),
                    source.LocalFilePath,
                    detection,
                    launch.ErrorMessage);
            }

            var materializedPath = await MaterializeReceivedFileAsync(source, workingFolderPath, cancellationToken);
            var opened = await attachmentPlatformService.OpenReceivedAsync(materializedPath, cancellationToken);
            return opened with { FilePath = materializedPath, Detection = detection };
        }
        catch (OperationCanceledException)
        {
            return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Cancelled);
        }
        catch (Exception ex)
        {
            logger.CaptureException(ex, "AttachmentFileOpen");
            return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Failed, ErrorMessage: ex.Message);
        }
    }

    public async Task<AttachmentFileOperationResult> MaterializeAsync(
        AttachmentFileSource source,
        string workingFolderPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        try
        {
            if (source.Origin == AttachmentFileOrigin.Local &&
                !string.IsNullOrWhiteSpace(source.LocalFilePath) &&
                File.Exists(source.LocalFilePath))
            {
                return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Succeeded, source.LocalFilePath);
            }

            var materializedPath = await MaterializeReceivedFileAsync(source, workingFolderPath, cancellationToken);
            var policy = await attachmentPlatformService.ApplySavePolicyAsync(materializedPath, cancellationToken);
            return policy with { FilePath = materializedPath };
        }
        catch (OperationCanceledException)
        {
            return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Cancelled);
        }
        catch (Exception ex)
        {
            logger.CaptureException(ex, "AttachmentFileMaterialize");
            return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Failed, ErrorMessage: ex.Message);
        }
    }

    public async Task<AttachmentFileOperationResult> SaveAsync(
        AttachmentFileSource source,
        string destinationFolderPath,
        string? destinationFileName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        try
        {
            var destinationFolder = Path.GetFullPath(destinationFolderPath);
            Directory.CreateDirectory(destinationFolder);
            var destination = Path.GetFullPath(Path.Combine(
                destinationFolder,
                SanitizeFileName(destinationFileName ?? source.FileName)));
            var expectedPrefix = destinationFolder.EndsWith(Path.DirectorySeparatorChar)
                ? destinationFolder
                : destinationFolder + Path.DirectorySeparatorChar;

            if (!destination.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The attachment filename resolves outside its destination directory.");

            if (source.Origin == AttachmentFileOrigin.Local &&
                !string.IsNullOrWhiteSpace(source.LocalFilePath) &&
                File.Exists(source.LocalFilePath))
            {
                File.Copy(source.LocalFilePath, destination, overwrite: true);
            }
            else
            {
                await using var input = await source.OpenReadAsync(cancellationToken);
                await using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    await input.CopyToAsync(output, cancellationToken);
                    await output.FlushAsync(cancellationToken);
                }

                var policy = await attachmentPlatformService.ApplySavePolicyAsync(destination, cancellationToken);
                if (!policy.IsSuccess)
                    return policy with { FilePath = destination };
            }

            return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Succeeded, destination);
        }
        catch (OperationCanceledException)
        {
            return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Cancelled);
        }
        catch (Exception ex)
        {
            logger.CaptureException(ex, "AttachmentFileSave");
            return new AttachmentFileOperationResult(AttachmentFileOperationStatus.Failed, ErrorMessage: ex.Message);
        }
    }

    private static AttachmentFileOperationStatus MapLaunchStatus(PlatformOperationStatus status)
        => status switch
        {
            PlatformOperationStatus.Succeeded => AttachmentFileOperationStatus.Succeeded,
            PlatformOperationStatus.Cancelled => AttachmentFileOperationStatus.Cancelled,
            PlatformOperationStatus.Unavailable => AttachmentFileOperationStatus.Unavailable,
            _ => AttachmentFileOperationStatus.Failed
        };

    internal static string SanitizeFileName(string? fileName)
    {
        var candidate = Path.GetFileName(fileName ?? string.Empty).Trim().TrimEnd('.', ' ');
        var invalidCharacters = Path.GetInvalidFileNameChars();
        candidate = new string(candidate.Select(character =>
            invalidCharacters.Contains(character) || character == ':' ? '_' : character).ToArray());

        if (string.IsNullOrWhiteSpace(candidate))
            candidate = "attachment.bin";

        var stem = Path.GetFileNameWithoutExtension(candidate);
        if (ReservedNames.Contains(stem, StringComparer.OrdinalIgnoreCase))
            candidate = $"_{candidate}";

        return OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() ? LimitFileNameBytes(candidate) : candidate;
    }

    private static string LimitFileNameBytes(string fileName)
    {
        if (Encoding.UTF8.GetByteCount(fileName) <= MaxUnixFileNameBytes)
            return fileName;

        var extension = Path.GetExtension(fileName);
        var available = MaxUnixFileNameBytes - Encoding.UTF8.GetByteCount(extension);

        if (available < 1)
        {
            extension = string.Empty;
            available = MaxUnixFileNameBytes;
        }

        var stemLength = 0;

        foreach (var rune in fileName.EnumerateRunes())
        {
            available -= rune.Utf8SequenceLength;

            if (available < 0)
                break;

            stemLength += rune.Utf16SequenceLength;
        }

        var stem = fileName[..stemLength].TrimEnd('.', ' ');
        return (stem.Length == 0 ? "_" : stem) + extension;
    }

    private static bool FitsShellPath(string folder, string fileName)
        => folder.Length + 1 + fileName.Length <= MaxShellPathLength;

    private static string ShortenFileName(string folder, string fileName)
    {
        if (FitsShellPath(folder, fileName))
            return fileName;

        var extension = Path.GetExtension(fileName);
        var stemLength = MaxShellPathLength - folder.Length - 1 - extension.Length;

        if (stemLength < 1)
            return fileName;

        if (char.IsHighSurrogate(fileName[stemLength - 1]))
            stemLength--;

        var stem = fileName[..stemLength].TrimEnd('.', ' ');
        return (stem.Length == 0 ? "_" : stem) + extension;
    }

    private async Task<string> MaterializeReceivedFileAsync(
        AttachmentFileSource source,
        string workingFolderPath,
        CancellationToken cancellationToken)
    {
        var fileName = SanitizeFileName(source.FileName);
        var operationName = Guid.NewGuid().ToString("N");
        var operationFolder = Path.Combine(Path.GetFullPath(workingFolderPath), operationName);

        // The MIME folder of a message is already about 180 characters deep in the Windows package.
        if (!FitsShellPath(operationFolder, fileName) &&
            !string.IsNullOrWhiteSpace(applicationConfiguration.ApplicationTempFolderPath))
        {
            var temporaryFolder = Path.Combine(Path.GetFullPath(applicationConfiguration.ApplicationTempFolderPath), operationName);

            if (temporaryFolder.Length < operationFolder.Length)
                operationFolder = temporaryFolder;
        }

        Directory.CreateDirectory(operationFolder);

        var destination = Path.GetFullPath(Path.Combine(operationFolder, ShortenFileName(operationFolder, fileName)));
        var expectedPrefix = operationFolder.EndsWith(Path.DirectorySeparatorChar)
            ? operationFolder
            : operationFolder + Path.DirectorySeparatorChar;

        if (!destination.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The attachment filename resolves outside its working directory.");

        try
        {
            await using var input = await source.OpenReadAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);

            return destination;
        }
        catch
        {
            // Only this operation owns this newly created directory. Successful launches
            // retain their files for the external application and host temp cleanup.
            try
            {
                Directory.Delete(operationFolder, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            throw;
        }
    }
}
