using System.ComponentModel;
using AppKit;
using CoreAnimation;
using Foundation;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.MacOS.Views.Suggestions;

/// <summary>
/// Shows one <see cref="SmartSuggestionSource"/> for one input (Windows SuggestionPresenter): the Preview line under the
/// input and the review popover, the shared keyboard rules and the VoiceOver announcements. <see cref="Target"/> is the
/// input the details were read from; the popover points at it and focus returns to it when the popover closes.
/// The page puts <see cref="Line"/> under the input and sends the input's key commands to <see cref="HandleCommand"/>.
/// </summary>
internal sealed class SuggestionPresenter : IDisposable
{
    private readonly SmartSuggestionSource _source;
    private SuggestionReviewPopover? _popover;
    private NSObject? _keyMonitor;
    private bool _disposed;

    public SuggestionPresenter(SmartSuggestionSource source, NSView target, bool reserveSpace = false)
    {
        _source = source;
        Target = target;
        Line = new SuggestionPreviewLine(source) { ReserveSpace = reserveSpace };
        _source.PropertyChanged += SourcePropertyChanged;
        _source.AnnouncementRequested += SourceAnnouncementRequested;
        // AppKit does not always turn Command-period into cancelOperation: for a field editor, so the key is read here.
        _keyMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, KeyDown);
    }

    public SmartSuggestionSource Source => _source;

    public SuggestionPreviewLine Line { get; }

    public NSView Target { get; set; }

    public bool ReserveSpace
    {
        get => Line.ReserveSpace;
        set => Line.ReserveSpace = value;
    }

    /// <summary>
    /// A key command of the input's field editor. Esc (<c>cancelOperation:</c>) closes the popover, then takes the
    /// details back, then lets the input's own Esc run; Command-period, which AppKit sends as the same command, opens
    /// the review popover. Tab is never taken. True when handled.
    /// </summary>
    public bool HandleCommand(string selector)
    {
        if (_disposed || selector != "cancelOperation:")
            return false;

        return IsCommandPeriod(NSApplication.SharedApplication.CurrentEvent)
            ? _source.OpenReview()
            : _source.HandleEscape();
    }

    /// <summary>Opens the review popover as if the user pressed Command-period (debug bridge).</summary>
    public bool OpenReview() => _source.OpenReview();

    public bool IsReviewShown => _popover is { Shown: true };

    private NSEvent? KeyDown(NSEvent theEvent)
    {
        if (_disposed || !IsCommandPeriod(theEvent) || !IsEditingTarget(theEvent.Window))
            return theEvent;

        return _source.OpenReview() ? null : theEvent;
    }

    private bool IsEditingTarget(NSWindow? window)
        => window is not null && ReferenceEquals(window, Target.Window)
           && (ReferenceEquals(window.FirstResponder, Target)
               || window.FirstResponder is NSText { WeakDelegate: NSView owner } && ReferenceEquals(owner, Target));

    private static bool IsCommandPeriod(NSEvent? current)
        => current is { Type: NSEventType.KeyDown } key
           && key.ModifierFlags.HasFlag(NSEventModifierMask.CommandKeyMask)
           && key.CharactersIgnoringModifiers == ".";

    private void SourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SmartSuggestionSource.IsReviewOpen))
            UpdateReview();
    }

    private void UpdateReview()
    {
        if (!_source.IsReviewOpen)
        {
            if (_popover is { Shown: true } shown)
                shown.Close();

            return;
        }

        if (_popover is { Shown: true } || _disposed)
            return;

        var anchor = Target.Window is not null ? Target : Line.LineView;
        if (anchor.Window is null)
        {
            _source.CloseReview();
            return;
        }

        _popover?.Dispose();
        var popover = new SuggestionReviewPopover(_source);
        popover.Delegate = new PopoverDelegate(this);
        _popover = popover;

        var below = anchor.IsFlipped ? NSRectEdge.MaxYEdge : NSRectEdge.MinYEdge;
        popover.Show(anchor.Bounds, anchor, below);

        if (_source.IsReviewOpenedByUser)
            popover.FocusRows();
    }

    private void PopoverClosed()
    {
        var wasOpenedByUser = _source.IsReviewOpenedByUser;
        _source.CloseReview();

        // Esc, Return and Done hand focus back to the input; a click elsewhere keeps the focus it moved to.
        if (!wasOpenedByUser || _disposed || Target.Window is not { } window)
            return;

        var responder = window.FirstResponder;
        if (responder is null || ReferenceEquals(responder, window) || ReferenceEquals(responder, Target)
            || (responder is NSText { WeakDelegate: NSView owner } && ReferenceEquals(owner, Target)))
        {
            window.MakeFirstResponder(Target);
            MoveCaretToEnd();
        }
    }

    private void MoveCaretToEnd()
    {
        if (Target is NSTextField field && field.CurrentEditor is NSTextView editor)
            editor.SelectedRange = new NSRange(editor.Value.Length, 0);
    }

    private void SourceAnnouncementRequested(object? sender, string text) => Announce(Target, text);

    /// <summary>
    /// Asks VoiceOver to read <paramref name="text"/> without moving focus. The shared model raises it once per changed
    /// line, after the text was stable, so a newer sentence follows an older one rather than piling up.
    /// </summary>
    public static void Announce(NSView? element, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        NSObject target = element?.Window ?? (NSObject?)element ?? NSApplication.SharedApplication;
        var info = NSDictionary.FromObjectsAndKeys(
            [new NSString(text), NSNumber.FromInt32(50)],
            [NSAccessibilityNotificationUserInfoKeys.AnnouncementKey, NSAccessibilityNotificationUserInfoKeys.PriorityKey]);
        NSAccessibility.PostNotification(target, new NSString("AXAnnouncementRequested"), info);
    }

    /// <summary>Tints a field the details just filled for a moment, so the change is seen where it happened.</summary>
    public static void Flash(NSView? view)
    {
        if (view is null || view.Window is null || NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion)
            return;

        view.WantsLayer = true;
        if (view.Layer is not { } layer) return;

        var tint = new CALayer
        {
            Frame = layer.Bounds.Inset(-4, -4),
            CornerRadius = 6,
            BackgroundColor = NSColor.ControlAccent.ColorWithAlphaComponent(0.18f).CGColor,
            Opacity = 0
        };
        layer.MasksToBounds = false;
        layer.AddSublayer(tint);

        var fade = CAKeyFrameAnimation.FromKeyPath("opacity");
        fade.Values = [NSNumber.FromFloat(1), NSNumber.FromFloat(1), NSNumber.FromFloat(0)];
        fade.KeyTimes = [NSNumber.FromFloat(0), NSNumber.FromFloat(0.3f), NSNumber.FromFloat(1)];
        fade.Duration = 1.5;
        CATransaction.Begin();
        CATransaction.CompletionBlock = tint.RemoveFromSuperLayer;
        tint.AddAnimation(fade, "fill");
        CATransaction.Commit();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _source.PropertyChanged -= SourcePropertyChanged;
        _source.AnnouncementRequested -= SourceAnnouncementRequested;

        if (_keyMonitor is { } monitor)
        {
            _keyMonitor = null;
            NSEvent.RemoveMonitor(monitor);
        }

        if (_popover is { } popover)
        {
            _popover = null;
            if (popover.Shown) popover.Close();
            popover.Dispose();
        }

        if (_source.IsReviewOpen)
            _source.CloseReview();
    }

    private sealed class PopoverDelegate(SuggestionPresenter owner) : NSPopoverDelegate
    {
        public override void DidClose(NSNotification notification) => owner.PopoverClosed();
    }
}
