using System;
using System.Linq;
using Wino.Core.Domain.Models.Reader;
using Wino.Services.Models.Reader;
using Wino.Tuval;
using Wino.Tuval.Policy;
using DomainBlockedResourceReason = Wino.Core.Domain.Enums.BlockedResourceReason;

namespace Wino.Mail.Rendering;

public sealed partial class EngineMailMessageReader
{
    // The model the last finished render returned. Null while a render runs: its report arrives with the model, and
    // a report raised meanwhile may still belong to the message before it.
    private MailRenderModel? _trackerModel;
    private TrackerReport? _reportedTrackers;

    /// <summary>
    /// Raised on the UI thread when the trackers of the shown message change after its render model was returned, for
    /// example when images that turn out to be hidden pixels are laid out. The returned model's
    /// <see cref="MailRenderModel.Trackers"/> is updated before it is raised.
    /// </summary>
    public event EventHandler<MailTrackerReport>? TrackersChanged;

    private void BeginTrackerReport()
    {
        _trackerModel = null;
        _reportedTrackers = null;
    }

    private void EndTrackerReport(MailRenderModel model, TrackerReport report)
    {
        model.Trackers = ToDomainReport(report);
        _reportedTrackers = report;
        _trackerModel = model;
    }

    private void Reader_TrackersChanged(object? sender, TrackerReport report)
    {
        if (sender is not MailReaderSession reader || !ReferenceEquals(reader, _watchedReader))
            return;

        if (_trackerModel is not { } model || ReferenceEquals(report, _reportedTrackers))
            return;

        _reportedTrackers = report;

        var trackers = ToDomainReport(report);
        model.Trackers = trackers;
        TrackersChanged?.Invoke(this, trackers);
    }

    private static MailTrackerReport ToDomainReport(TrackerReport report)
        => report.Count == 0 && report.Sources.Count == 0
            ? MailTrackerReport.Empty
            : new MailTrackerReport(
                report.Count,
                report.BlockedCount,
                report.Sources.Select(static source => new MailTrackerSource(
                    source.Host,
                    source.Service,
                    ToDomainTrackerReason(source.Reason),
                    source.Count,
                    source.Blocked)).ToArray());

    private static DomainBlockedResourceReason ToDomainTrackerReason(BlockedResourceReason reason) => reason switch
    {
        BlockedResourceReason.HiddenImage => DomainBlockedResourceReason.HiddenImage,
        BlockedResourceReason.TinyImage => DomainBlockedResourceReason.TinyImage,
        BlockedResourceReason.TrackingPath => DomainBlockedResourceReason.TrackingPath,
        _ => DomainBlockedResourceReason.KnownTracker
    };
}
