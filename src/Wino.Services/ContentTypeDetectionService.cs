#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.AI;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Attachments;

namespace Wino.Services;

public sealed class ContentTypeDetectionService(
    IContentTypeClassifier classifier,
    IAiRuntime runtime,
    ILocalAiAvailability localAiAvailability,
    IWinoLogger logger) : IContentTypeDetectionService
{
    private static readonly HashSet<string> GenericMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/octet-stream",
        "binary/octet-stream",
        "application/unknown",
        "unknown/unknown"
    };

    private int _unavailabilityReported;

    public async ValueTask<ContentTypeDetectionResult> DetectAsync(
        Stream content,
        string fileName,
        string? declaredMimeType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        try
        {
            // A Pro feature behind the AI Features switch; turned off or not entitled is the user's state, not an error.
            var state = await localAiAvailability.GetStateAsync(cancellationToken).ConfigureAwait(false);
            if (state != LocalAiState.Available)
            {
                if (runtime.State is AiRuntimeState.Unsupported or AiRuntimeState.Failed)
                    ReportUnavailabilityOnce();

                return ContentTypeDetectionResult.Unavailable;
            }

            ContentTypeClassification classification;
            try
            {
                classification = await classifier.ClassifyAsync(content, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // Turned off while the file was read: the model it loaded must not wait for the idle unload.
                if (!localAiAvailability.IsAvailable)
                    await runtime.TrimAsync().ConfigureAwait(false);
            }

            if (classification.Status == ContentTypeClassificationStatus.Unavailable)
            {
                ReportUnavailabilityOnce();
                return ContentTypeDetectionResult.Unavailable;
            }

            var status = classification.Status switch
            {
                ContentTypeClassificationStatus.Detected => ContentTypeDetectionStatus.Detected,
                ContentTypeClassificationStatus.LowConfidence => ContentTypeDetectionStatus.LowConfidence,
                _ => ContentTypeDetectionStatus.Failed
            };

            var extension = Path.GetExtension(fileName).TrimStart('.');
            var hasExtensionMismatch = status == ContentTypeDetectionStatus.Detected &&
                !string.IsNullOrWhiteSpace(extension) &&
                classification.CompatibleExtensions.Count > 0 &&
                !classification.CompatibleExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
            var hasMimeMismatch = status == ContentTypeDetectionStatus.Detected &&
                IsSpecificMimeType(declaredMimeType) &&
                IsSpecificMimeType(classification.MimeType) &&
                !declaredMimeType!.Equals(classification.MimeType, StringComparison.OrdinalIgnoreCase);

            return new ContentTypeDetectionResult(
                status,
                classification.Label,
                classification.MimeType,
                classification.Description,
                classification.Group,
                classification.Confidence,
                classification.CompatibleExtensions,
                hasExtensionMismatch,
                hasMimeMismatch,
                classification.Provider,
                classification.ModelVersion);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.CaptureException(ex, "AttachmentContentTypeDetection");
            return new ContentTypeDetectionResult(ContentTypeDetectionStatus.Failed);
        }
    }

    private void ReportUnavailabilityOnce()
    {
        if (Interlocked.Exchange(ref _unavailabilityReported, 1) != 0)
            return;

        var reason = runtime.StateReason ?? "unknown reason";
        Log.Warning("Attachment content-type detection is unavailable: {Reason}", reason);
        // The reason names runtime library files and versions only, never user paths.
        logger.TrackEvent("AttachmentContentTypeDetectionUnavailable", new Dictionary<string, string> { ["reason"] = reason });
    }

    private static bool IsSpecificMimeType(string? mimeType) =>
        !string.IsNullOrWhiteSpace(mimeType) && !GenericMimeTypes.Contains(mimeType);
}
