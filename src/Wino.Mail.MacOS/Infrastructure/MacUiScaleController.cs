using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Applies the Interface scale preference (<see cref="IPreferencesService.UiScalePercent"/>) to every app window and popover.
/// The window's content moves into a <see cref="UiScaleHostView"/> whose bounds are its frame divided by the factor, so the
/// page lays out at the smaller or larger logical size and AppKit draws it scaled, text and images at full resolution.
/// </summary>
/// <remarks>
/// Scaling the content view's own bounds does not work: Auto Layout sizes the content view's subviews from its frame and
/// ignores the bounds scale. The host owns the page view's frame instead, so the page's constraints see the logical size.
/// Menus, alerts, tool tips and the status item stay at the system scale.
/// </remarks>
internal static class MacUiScaleController
{
    private static IPreferencesService? _preferences;
    private static nfloat _factor = 1;
    private static readonly List<NSObject> Observers = [];

    public static void Start(IPreferencesService preferences)
    {
        if (_preferences is not null) return;
        _preferences = preferences;
        _factor = preferences.UiScalePercent / (nfloat)100;
        preferences.PropertyChanged += PreferenceChanged;

        var center = NSNotificationCenter.DefaultCenter;
        // DidUpdate reaches every visible window after each event, so new windows and sheets and a replaced content
        // controller are wrapped before the user works with them.
        Observers.Add(center.AddObserver(NSWindow.DidUpdateNotification, OnWindowNotification));
        Observers.Add(center.AddObserver(NSWindow.DidBecomeKeyNotification, OnWindowNotification));
        Observers.Add(center.AddObserver(NSPopover.WillShowNotification, OnPopoverWillShow));
        ApplyAll();
#if DEBUG
        MacDebugBridge.Register("uiscale", _ => Task.FromResult(Describe()));
#endif
    }

    /// <summary>The window's page controller, looking through the scale host.</summary>
    public static NSViewController? PageController(NSWindow window)
        => window.ContentViewController is UiScaleHostViewController host ? host.Inner : window.ContentViewController;

    private static void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(IPreferencesService.UiScalePercent) || _preferences is not { } preferences) return;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            var factor = preferences.UiScalePercent / (nfloat)100;
            if (factor == _factor) return;
            _factor = factor;
            ApplyAll();
        });
    }

    private static void ApplyAll()
    {
        foreach (var window in NSApplication.SharedApplication.DangerousWindows) Apply(window);
    }

    private static void OnWindowNotification(NSNotification notification)
    {
        if (notification.Object is NSWindow window) Apply(window);
    }

    private static void Apply(NSWindow window)
    {
        if (!IsScalable(window) || window.ContentView is not { } content) return;
        if (content is UiScaleHostView host)
        {
            Rescale(window, host);
            return;
        }
        // A window that was never scaled keeps its own content view at 100%.
        if (_factor == 1 || content.Frame.Width <= 0 || content.Frame.Height <= 0) return;

        if (window.ContentViewController is { } page)
        {
            var frame = window.Frame;
            var wrapper = new UiScaleHostViewController(page, content.Frame.Size);
            window.ContentViewController = wrapper;
            window.SetFrame(frame, false);
            host = wrapper.HostView;
        }
        else
        {
            host = new UiScaleHostView(content.Frame);
            window.ContentView = host;
            host.Adopt(content);
        }
        Rescale(window, host);
    }

    private static void Rescale(NSWindow window, UiScaleHostView host)
    {
        if (host.Factor == _factor) return;
        // Sheets and fixed-size windows were sized for their content at the old scale, so they grow or shrink with it.
        if (window.IsSheet || !window.StyleMask.HasFlag(NSWindowStyle.Resizable))
        {
            var ratio = _factor / host.Factor;
            var content = host.Frame.Size;
            var outer = window.Frame;
            var width = outer.Width + content.Width * (ratio - 1);
            var height = outer.Height + content.Height * (ratio - 1);
            window.SetFrame(new CGRect(outer.GetMidX() - width / 2, outer.GetMaxY() - height, width, height), true);
        }
        host.Factor = _factor;
    }

    private static void OnPopoverWillShow(NSNotification notification)
    {
        if (notification.Object is not NSPopover popover || popover.ContentViewController is not { } page) return;
        // The popover has already taken the page's view when this arrives, so the host goes in place around it.
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() => ScalePopover(popover, page));
    }

    private static void ScalePopover(NSPopover popover, NSViewController page)
    {
        var view = page.View;
        if (view.Superview is UiScaleHostView existing)
        {
            if (existing.Factor == _factor) return;
            var logical = existing.Bounds.Size;
            existing.Factor = _factor;
            popover.ContentSize = new CGSize(logical.Width * _factor, logical.Height * _factor);
            return;
        }
        if (_factor == 1 || view.Superview is not { } frameView) return;
        var size = view.Frame.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var host = new UiScaleHostView(new CGRect(CGPoint.Empty, size)) { AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable };
        frameView.AddSubview(host, NSWindowOrderingMode.Above, view);
        host.Adopt(view);
        host.Frame = frameView.Bounds;
        host.Factor = _factor;
        popover.ContentSize = new CGSize(size.Width * _factor, size.Height * _factor);
    }

    /// <summary>System-owned windows (menus, alerts, tool tips, the status item, popover chrome) keep the system scale.</summary>
    private static bool IsScalable(NSWindow window)
    {
        var name = window.Class.Name;
        name = name[(name.LastIndexOf('.') + 1)..];
        return !(name.StartsWith('_') || name.StartsWith("NSMenu", StringComparison.Ordinal) || name.StartsWith("NSPopupMenu", StringComparison.Ordinal)
            || name.StartsWith("NSToolTip", StringComparison.Ordinal) || name.StartsWith("NSStatusBar", StringComparison.Ordinal)
            || name.Contains("Carbon", StringComparison.Ordinal));
    }

#if DEBUG
    private static string Describe()
    {
        var builder = new System.Text.StringBuilder($"factor={_factor}");
        foreach (var window in NSApplication.SharedApplication.DangerousWindows)
        {
            if (!window.IsVisible || window.ContentView is not { } content) continue;
            builder.Append($" || {window.Class.Name} '{window.Title}' frame={window.Frame} content={content.GetType().Name} {content.Frame} bounds={content.Bounds}");
            if (content is UiScaleHostView { Subviews: [var page, ..] })
                builder.Append($" page={page.GetType().Name} {page.Frame} safe={page.SafeAreaInsets.Top}");
        }
        return builder.ToString();
    }
#endif
}

/// <summary>Hosts a page controller inside a <see cref="UiScaleHostView"/>; the window shows this controller instead.</summary>
internal sealed class UiScaleHostViewController : NSViewController
{
    public UiScaleHostViewController(NSViewController inner, CGSize size)
    {
        Inner = inner;
        HostView = new UiScaleHostView(new CGRect(CGPoint.Empty, size));
        View = HostView;
        AddChildViewController(inner);
        HostView.Adopt(inner.View);
    }

    public NSViewController Inner { get; }

    public UiScaleHostView HostView { get; }
}

/// <summary>
/// The window's content view while the interface is scaled: its bounds are its frame divided by <see cref="Factor"/> and
/// its only subview, the page, always fills those bounds.
/// </summary>
/// <remarks>
/// Overlays that code adds to <c>window.ContentView</c> (info bars, popover anchors) land here: they move into the page, and
/// their constraints to this view or its guides are re-created against the page, because Auto Layout would otherwise place
/// them in unscaled points.
/// </remarks>
internal sealed class UiScaleHostView : NSView
{
    private nfloat _factor = 1;
    private NSView? _page;

    public UiScaleHostView(CGRect frame) : base(frame)
    {
        AutoresizesSubviews = false;
    }

    public nfloat Factor
    {
        get => _factor;
        set
        {
            _factor = value <= 0 ? 1 : value;
            Rescale();
        }
    }

    public void Adopt(NSView page)
    {
        page.RemoveFromSuperview();
        page.TranslatesAutoresizingMaskIntoConstraints = true;
        page.AutoresizingMask = NSViewResizingMask.NotSizable;
        _page = page;
        AddSubview(page);
        Rescale();
    }

    public override void DidAddSubview(NSView subview)
    {
        base.DidAddSubview(subview);
        if (_page is not { } page || subview == page) return;
        subview.RemoveFromSuperview();
        page.AddSubview(subview, NSWindowOrderingMode.Above, null);
        NeedsLayout = true;
    }

    public override void Layout()
    {
        RetargetConstraints();
        base.Layout();
    }

    public override void SetFrameSize(CGSize newSize)
    {
        base.SetFrameSize(newSize);
        Rescale();
    }

    public override void ViewDidMoveToWindow()
    {
        base.ViewDidMoveToWindow();
        Rescale();
    }

    private void RetargetConstraints()
    {
        if (_page is not { } page) return;
        List<NSLayoutConstraint>? stale = null;
        List<NSLayoutConstraint>? replacements = null;
        foreach (var constraint in Constraints)
        {
            if (constraint.Class.Name == "NSAutoresizingMaskLayoutConstraint") continue;
            var first = Retarget(constraint.FirstItem, page);
            var second = Retarget(constraint.SecondItem, page);
            if (first == constraint.FirstItem && second == constraint.SecondItem) continue;
            if (first is null) continue;
            (stale ??= []).Add(constraint);
            var copy = NSLayoutConstraint.Create(first, constraint.FirstAttribute, constraint.Relation, second, constraint.SecondAttribute,
                constraint.Multiplier, constraint.Constant);
            copy.Priority = constraint.Priority;
            (replacements ??= []).Add(copy);
        }
        if (stale is null || replacements is null) return;
        NSLayoutConstraint.DeactivateConstraints([.. stale]);
        NSLayoutConstraint.ActivateConstraints([.. replacements]);
    }

    private NSObject? Retarget(NSObject? item, NSView page)
    {
        if (item == this) return page;
        if (item == SafeAreaLayoutGuide) return page.SafeAreaLayoutGuide;
        if (item == LayoutMarginsGuide) return page.LayoutMarginsGuide;
        return item;
    }

    private void Rescale()
    {
        var size = Frame.Size;
        var logical = new CGSize(size.Width / _factor, size.Height / _factor);
        if (Bounds.Size != logical) SetBoundsSize(logical);
        if (_page is { } page)
        {
            if (page.Frame != Bounds) page.Frame = Bounds;
            // AppKit hands the page the title bar inset in screen points; in logical points it is that inset divided by the factor.
            var titleBar = Window is { } window ? (nfloat)Math.Max(0, Frame.GetMaxY() - window.ContentLayoutRect.GetMaxY()) : 0;
            var top = titleBar / _factor - titleBar;
            if (page.AdditionalSafeAreaInsets.Top != top) page.AdditionalSafeAreaInsets = new NSEdgeInsets(top, 0, 0, 0);
        }
        NeedsDisplay = true;
    }
}
