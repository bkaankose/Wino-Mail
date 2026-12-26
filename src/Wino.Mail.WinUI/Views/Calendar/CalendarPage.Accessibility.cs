using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.WinUI.Controls.Calendar;
using Wino.Mail.WinUI.Helpers;
using WinRT;

namespace Wino.Mail.WinUI.Views.Calendar;

public sealed partial class CalendarPage : IAccessibilityPaneHost, IAccessibilityListHost, IAccessibilityRemovalHost
{
    private const long RemovalFocusWindowMilliseconds = 10000;

    private readonly AccessibilityBehavior _accessibility = App.Current.Services.GetRequiredService<AccessibilityBehavior>();
    private CalendarItemViewModel? _removalTarget;
    private CalendarItemViewModel? _removalNeighbour;
    private long _removalFocusUntil;
    private bool _isRemovalFocusAttached;

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    (AccessibilityPane[])[
        new(AccessibilityPaneKind.List, this, FocusCalendarSurface)
    ];

    private bool FocusCalendarSurface()
    {
        UIElement surface = AccessibilityPanes.IsShown(CalendarYearSurface) ? CalendarYearSurface : CalendarSurface;
        return AccessibilityPanes.FocusFirst(surface) || AccessibilityPanes.FocusFirst(this);
    }

    Task IAccessibilityListHost.FocusListWhenLoadedAsync(bool announceEmpty)
    {
        FocusCalendarSurface();
        return Task.CompletedTask;
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    void IAccessibilityRemovalHost.PrepareKeyboardRemoval(WinoApplicationMode mode, KeyboardShortcutAction action, object? focusedElement)
    {
        _removalTarget = null;
        _removalNeighbour = null;

        if (mode != WinoApplicationMode.Calendar || action != KeyboardShortcutAction.Delete)
            return;

        // Moving focus between events does not select them, so Delete takes the focused event.
        if (_accessibility.KeysActOnFocusedItem &&
            FindItemControl(focusedElement as DependencyObject) is { CalendarItem: { } focusedItem } &&
            !ReferenceEquals(ViewModel.DisplayDetailsCalendarItemViewModel, focusedItem))
        {
            ViewModel.DisplayDetailsCalendarItemViewModel = focusedItem;
        }

        if (!_accessibility.KeepFocusAfterRemoval || ViewModel.DisplayDetailsCalendarItemViewModel is not { } target)
            return;

        var visible = GetVisibleItemControls();
        var index = visible.FindIndex(control => IsSameEvent(control.CalendarItem, target));
        if (index < 0)
            return;

        _removalTarget = target;
        _removalNeighbour = index + 1 < visible.Count
            ? visible[index + 1].CalendarItem
            : index > 0 ? visible[index - 1].CalendarItem : null;
        _removalFocusUntil = Environment.TickCount64 + RemovalFocusWindowMilliseconds;

        if (!_isRemovalFocusAttached)
        {
            _isRemovalFocusAttached = true;
            GettingFocus += CalendarGettingFocusAfterRemoval;
        }
    }

    void IAccessibilityRemovalHost.CompleteKeyboardRemoval()
    {
        if (_removalTarget is not { } target)
            return;

        _ = FocusNeighbourWhenRemovedAsync(target);
    }

    // When the focused event leaves the surface WinUI moves focus to the first event of the rail on its own; that move is
    // turned to the neighbour instead, so the screen reader speaks only the event that took the deleted one's place.
    private void CalendarGettingFocusAfterRemoval(UIElement sender, GettingFocusEventArgs args)
    {
        if (_removalTarget is not { } target ||
            args.InputDevice != FocusInputDeviceKind.None ||
            Environment.TickCount64 > _removalFocusUntil ||
            FindItemControl(target) is not null)
        {
            return;
        }

        var replacement = (_removalNeighbour is { } neighbour ? FindItemControl(neighbour) : null) as DependencyObject
                          ?? GetCalendarSurface();
        ClearRemoval();

        if (!ReferenceEquals(args.NewFocusedElement, replacement))
            args.TrySetNewFocusedElement(replacement);
    }

    // A delete that leaves focus where it was (no fallback move) still ends on the neighbour once the event is gone.
    private async Task FocusNeighbourWhenRemovedAsync(CalendarItemViewModel target)
    {
        while (ReferenceEquals(_removalTarget, target) && Environment.TickCount64 <= _removalFocusUntil)
        {
            if (FindItemControl(target) is null)
            {
                var neighbour = _removalNeighbour;
                ClearRemoval();

                if (neighbour is not null && FindItemControl(neighbour) is { } control && AccessibilityPanes.FocusElement(control))
                    return;

                FocusCalendarSurface();
                return;
            }

            await Task.Delay(100);
        }
    }

    private void ClearRemoval()
    {
        _removalTarget = null;
        _removalNeighbour = null;
    }

    private UIElement GetCalendarSurface()
        => AccessibilityPanes.IsShown(CalendarYearSurface) ? CalendarYearSurface : CalendarSurface;

    private static bool IsSameEvent(CalendarItemViewModel? candidate, CalendarItemViewModel target)
        => candidate is not null &&
           (ReferenceEquals(candidate, target) || candidate.Id == target.Id && candidate.StartDate == target.StartDate);

    private CalendarItemControl? FindItemControl(CalendarItemViewModel target)
        => GetVisibleItemControls().FirstOrDefault(control => IsSameEvent(control.CalendarItem, target));

    [DynamicWindowsRuntimeCast(typeof(CalendarItemControl))]
    private static CalendarItemControl? FindItemControl(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is CalendarItemControl control)
                return control;

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    /// <summary>The events inside the visible part of the surface, by start time and then left to right.</summary>
    private List<CalendarItemControl> GetVisibleItemControls()
    {
        var surface = GetCalendarSurface();
        var controls = new List<(CalendarItemControl Control, double X)>();
        CollectItemControls(surface, surface, controls);

        return controls
            .OrderBy(entry => entry.Control.CalendarItem.StartDate)
            .ThenBy(entry => entry.X)
            .Select(entry => entry.Control)
            .ToList();
    }

    [DynamicWindowsRuntimeCast(typeof(CalendarItemControl))]
    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    private static void CollectItemControls(DependencyObject parent, UIElement surface, List<(CalendarItemControl Control, double X)> controls)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is UIElement { Visibility: Visibility.Collapsed })
                continue;

            if (child is CalendarItemControl { CalendarItem: not null } control)
            {
                if (TryGetVisibleLeft(control, surface, out var left))
                    controls.Add((control, left));

                continue;
            }

            CollectItemControls(child, surface, controls);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static bool TryGetVisibleLeft(FrameworkElement control, UIElement surface, out double left)
    {
        left = 0;
        if (control.ActualWidth <= 0 || control.ActualHeight <= 0 || surface is not FrameworkElement surfaceElement)
            return false;

        try
        {
            var bounds = control.TransformToVisual(surface).TransformBounds(new Windows.Foundation.Rect(0, 0, control.ActualWidth, control.ActualHeight));
            left = bounds.X;
            return bounds.Right > 0 && bounds.Left < surfaceElement.ActualWidth &&
                   bounds.Bottom > 0 && bounds.Top < surfaceElement.ActualHeight;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
