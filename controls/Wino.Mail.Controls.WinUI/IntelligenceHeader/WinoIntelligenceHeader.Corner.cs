using System.Linq;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
           && !(HasInsights && (IntelligenceTiles ?? []).Any(static x => x is not null));

    /// <summary>Moves the Translate and Summarize buttons between the row and the corner of the To line.</summary>
    [DynamicWindowsRuntimeCast(typeof(Panel))]
    private void PlaceCompactTools(bool inCorner)
    {
        _isRowEmpty = inCorner;
        if (_compactToolsPanel is not { } tools) return;
        var host = CornerHost;

        if (inCorner && host is not null)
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

        if (host is not null && ReferenceEquals(host.Content, tools))
        {
            host.Content = null;
        }
        if (host is not null) host.Visibility = Visibility.Collapsed;
        if (tools.Parent is null && _compactRow is Panel row && _compactToolsIndex >= 0)
            row.Children.Insert(System.Math.Min(_compactToolsIndex, row.Children.Count), tools);
    }

    /// <summary>In the corner the buttons are outside this control, so Escape there closes their form here.</summary>
    private void OnCompactToolsKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && _isRowEmpty && TryCloseInnermost())
            e.Handled = true;
    }
}
