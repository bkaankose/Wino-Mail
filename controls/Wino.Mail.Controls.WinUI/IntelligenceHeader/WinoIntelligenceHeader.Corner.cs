using System.Linq;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Windows.System;
using WinRT;

namespace Wino.Mail.Controls.IntelligenceHeader;

/// <summary>
/// The compact card's empty state: with nothing to show in the row (no summary, fact, label, status or button), the row is
/// not drawn and the Translate and Summarize buttons move into <see cref="CornerHost"/>, which the reader places at the right
/// end of the mail header's To line. Their inline forms work there the same way; the finished summary still opens below.
/// </summary>
public sealed partial class WinoIntelligenceHeader
{
    private int _compactToolsIndex = -1;
    private bool _isRowEmpty;
    private bool _isToolsMoveQueued;

    /// <summary>Where the Translate and Summarize buttons go while the row has nothing to show. Null keeps them in the row.</summary>
    [GeneratedDependencyProperty]
    public partial ContentControl? CornerHost { get; set; }

    /// <summary>The compact row is not drawn because it has nothing to show; its buttons are in <see cref="CornerHost"/>.</summary>
    public bool IsRowEmpty => _isRowEmpty;

    private ContentControl? _cornerHost;

    partial void OnCornerHostChanged(ContentControl? newValue)
    {
        if (_cornerHost is { } old && !ReferenceEquals(old, newValue) && _compactToolsPanel is not null && ReferenceEquals(old.Content, _compactToolsPanel))
        {
            old.Content = null;
            old.Visibility = Visibility.Collapsed;
        }
        _cornerHost = newValue;
        SyncCompactVisuals();
    }

    [DynamicWindowsRuntimeCast(typeof(Panel))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RememberToolsPlace()
    {
        // A host still holding the previous template's buttons lets them go.
        if (CornerHost is { Content: FrameworkElement old } host && !ReferenceEquals(old, _compactToolsPanel))
            host.Content = null;

        _compactToolsIndex = _compactToolsPanel?.Parent is Panel panel ? panel.Children.IndexOf(_compactToolsPanel) : -1;
        _isRowEmpty = false;
    }

    private bool ResolveRowEmpty(bool showSummary, bool showSuggestion, bool showStatus)
        => CornerHost is not null
           && IsIntelligenceOn
           && !showSummary && !showSuggestion && !showStatus
           && !HasLeadArea && !HasHostActions
           && !HasInlineActivity
           && !(HasInsights && (IntelligenceTiles ?? []).Any(static x => x is not null));

    /// <summary>
    /// A Translate or Summarize form, progress, result or error is showing. It needs the card's surface, so the row is drawn
    /// and the buttons go back into it, also when they were started from the To line.
    /// </summary>
    private bool HasInlineActivity
        => (IsTranslateAvailable && (_isTranslateFormOpen || IsTranslationBusy || HasTranslationResult || !string.IsNullOrWhiteSpace(TranslationErrorText)))
           || (IsSummaryAvailable && (SummaryState == WinoIntelligenceFeatureState.Busy || !string.IsNullOrWhiteSpace(_summaryError) || IsCompactSummaryOpen));

    /// <summary>Moves the Translate and Summarize buttons between the row and the corner of the To line.</summary>
    private void PlaceCompactTools(bool inCorner)
    {
        _isRowEmpty = inCorner;
        if (_compactToolsPanel is not { } tools) return;
        var host = CornerHost;
        var inCornerNow = host is not null && ReferenceEquals(host.Content, tools);
        var wantCorner = inCorner && host is not null;

        if (wantCorner == inCornerNow && (inCornerNow || tools.Parent is not null))
        {
            if (host is not null) host.Visibility = ToVisibility(inCornerNow);
            return;
        }

        // The move usually comes from a click on one of these buttons, which is still being routed through them. They move
        // once it has finished, ahead of the focus request that the click queued.
        if (_isToolsMoveQueued) return;
        _isToolsMoveQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () =>
        {
            _isToolsMoveQueued = false;
            MoveCompactTools(_isRowEmpty && CornerHost is not null);
            SyncCompactVisuals();
        });
    }

    [DynamicWindowsRuntimeCast(typeof(Panel))]
    private void MoveCompactTools(bool toCorner)
    {
        if (_compactToolsPanel is not { } tools) return;
        var host = CornerHost;

        if (toCorner && host is not null)
        {
            if (!ReferenceEquals(host.Content, tools))
            {
                if (tools.Parent is Panel parent) parent.Children.Remove(tools);
                host.Content = tools;
            }
            tools.Margin = default;
            host.Visibility = Visibility.Visible;
            return;
        }

        if (host is not null)
        {
            if (ReferenceEquals(host.Content, tools)) host.Content = null;
            host.Visibility = Visibility.Collapsed;
        }
        InsertToolsIntoRow();
    }

    [DynamicWindowsRuntimeCast(typeof(Panel))]
    private void InsertToolsIntoRow()
    {
        if (_compactToolsPanel is { Parent: null } tools && _compactRow is Panel row && _compactToolsIndex >= 0)
            row.Children.Insert(System.Math.Min(_compactToolsIndex, row.Children.Count), tools);
    }

    /// <summary>In the corner the buttons are outside this control, so Escape there closes their form here.</summary>
    private void OnCompactToolsKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && _isRowEmpty && TryCloseInnermost())
            e.Handled = true;
    }
}
