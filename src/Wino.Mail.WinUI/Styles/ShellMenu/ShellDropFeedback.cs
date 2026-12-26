#nullable enable

using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.WinUI.Controls;
using WinRT;

namespace Wino.Mail.WinUI.Styles.ShellMenu;

/// <summary>
/// What the navigation pane shows while something is dragged over it: one highlighted row, a collapsed row that opens
/// after the pointer rests on it, and scrolling near the top and bottom edge of the list.
/// </summary>
internal sealed class ShellDropFeedback
{
    private static readonly TimeSpan ExpandDelay = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan ScrollInterval = TimeSpan.FromMilliseconds(30);

    // Drag events stop without a leave when the drag is cancelled outside the pane, so scrolling ends on its own.
    private static readonly TimeSpan ScrollIdleLimit = TimeSpan.FromMilliseconds(400);

    private const double ScrollEdge = 40;
    private const double ScrollStep = 14;

    private WinoNavigationViewItem? _highlighted;
    private WinoNavigationViewItem? _expandCandidate;
    private DispatcherTimer? _expandTimer;
    private DispatcherTimer? _scrollTimer;
    private ScrollViewer? _scrollViewer;
    private double _scrollDelta;
    private long _lastHoverTick;

    public void Highlight(WinoNavigationViewItem container)
    {
        if (ReferenceEquals(_highlighted, container))
        {
            container.IsDraggingItemOver = true;
            return;
        }

        if (_highlighted != null)
            _highlighted.IsDraggingItemOver = false;

        _highlighted = container;
        container.IsDraggingItemOver = true;
    }

    public void ClearHighlight(WinoNavigationViewItem container)
    {
        container.IsDraggingItemOver = false;

        if (ReferenceEquals(_highlighted, container))
            _highlighted = null;
    }

    /// <summary>Called on every drag event over a row, whether or not the row takes the drop.</summary>
    public void Hover(WinoNavigationViewItem container, DragEventArgs args)
    {
        _lastHoverTick = Environment.TickCount64;

        TrackExpansion(container);
        TrackScrolling(container, args);
    }

    public void Leave(WinoNavigationViewItem container)
    {
        ClearHighlight(container);

        if (ReferenceEquals(_expandCandidate, container))
        {
            _expandCandidate = null;
            _expandTimer?.Stop();
        }

        _scrollDelta = 0;
    }

    public void End()
    {
        if (_highlighted != null)
            _highlighted.IsDraggingItemOver = false;

        _highlighted = null;
        _expandCandidate = null;
        _expandTimer?.Stop();
        _scrollTimer?.Stop();
        _scrollDelta = 0;
    }

    private void TrackExpansion(WinoNavigationViewItem container)
    {
        if (ReferenceEquals(_expandCandidate, container))
            return;

        _expandTimer?.Stop();
        _expandCandidate = null;

        if (container.IsExpanded || !HasChildren(container.DataContext))
            return;

        _expandCandidate = container;

        if (_expandTimer == null)
        {
            _expandTimer = new DispatcherTimer { Interval = ExpandDelay };
            _expandTimer.Tick += ExpandTimerTick;
        }

        _expandTimer.Start();
    }

    private static bool HasChildren(object? menuItem) => menuItem switch
    {
        AccountMenuItem { IsTreeNode: true } account => account.TreeItems.Count > 0,
        IBaseFolderMenuItem folder => folder.SubMenuItems is { Count: > 0 },
        _ => false
    };

    private void ExpandTimerTick(object? sender, object e)
    {
        _expandTimer?.Stop();

        var candidate = _expandCandidate;
        _expandCandidate = null;

        if (candidate != null && !candidate.IsExpanded)
            candidate.IsExpanded = true;
    }

    private void TrackScrolling(WinoNavigationViewItem container, DragEventArgs args)
    {
        _scrollViewer ??= FindScrollViewer(container);

        if (_scrollViewer == null || _scrollViewer.ScrollableHeight <= 0)
        {
            _scrollDelta = 0;
            return;
        }

        var y = args.GetPosition(_scrollViewer).Y;

        _scrollDelta = y < ScrollEdge ? -ScrollStep
            : y > _scrollViewer.ActualHeight - ScrollEdge ? ScrollStep
            : 0;

        if (_scrollDelta == 0)
            return;

        if (_scrollTimer == null)
        {
            _scrollTimer = new DispatcherTimer { Interval = ScrollInterval };
            _scrollTimer.Tick += ScrollTimerTick;
        }

        _scrollTimer.Start();
    }

    private void ScrollTimerTick(object? sender, object e)
    {
        var scrollViewer = _scrollViewer;

        if (scrollViewer == null || _scrollDelta == 0 || Environment.TickCount64 - _lastHoverTick > ScrollIdleLimit.TotalMilliseconds)
        {
            _scrollTimer?.Stop();
            return;
        }

        var offset = Math.Clamp(scrollViewer.VerticalOffset + _scrollDelta, 0, scrollViewer.ScrollableHeight);

        if (offset == scrollViewer.VerticalOffset)
        {
            _scrollTimer?.Stop();
            return;
        }

        scrollViewer.ChangeView(null, offset, null, true);
    }

    [DynamicWindowsRuntimeCast(typeof(ScrollViewer))]
    private static ScrollViewer? FindScrollViewer(DependencyObject element)
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollViewer scrollViewer)
                return scrollViewer;
        }

        return null;
    }
}
