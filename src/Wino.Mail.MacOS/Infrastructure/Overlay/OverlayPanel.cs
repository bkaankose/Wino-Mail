using AppKit;
using CoreGraphics;

namespace Wino.Mail.MacOS.Infrastructure.Overlay;

/// <summary>
/// The borderless floating panel of Wino's overlays (the Wino Assistant bubble and the command palette). It floats
/// above other apps and full-screen spaces and takes the keyboard without activating Wino; its shadow follows the
/// content's rounded shape.
/// </summary>
internal sealed class OverlayPanel : NSPanel
{
    public OverlayPanel(NSView content, CGSize size)
        : base(new CGRect(CGPoint.Empty, size), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
    {
        Level = NSWindowLevel.Floating;
        CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.IgnoresCycle;
        BackgroundColor = NSColor.Clear;
        IsOpaque = false;
        HasShadow = true;
        HidesOnDeactivate = false;
        FloatingPanel = true;
        BecomesKeyOnlyIfNeeded = false;
        WorksWhenModal = true;
        AnimationBehavior = NSWindowAnimationBehavior.None;
        content.Frame = new CGRect(CGPoint.Empty, size);
        content.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
        ContentView = content;
        ReleaseWhenClosed(false);
    }

    /// <summary>The panel stopped being the key window: the user clicked elsewhere or Wino went to the background.</summary>
    public event EventHandler? KeyResigned;

    /// <summary>Sees each key press before the first responder does; returning true consumes it.</summary>
    public Func<NSEvent, bool>? KeyDownFilter { get; set; }

    public override bool CanBecomeKeyWindow => true;

    public override bool CanBecomeMainWindow => false;

    /// <summary>Puts the panel at <paramref name="frame"/> in front of every window and gives it the keyboard.</summary>
    public void Present(CGRect frame)
    {
        SetFrame(frame, false);
        OrderFrontRegardless();
        MakeKeyWindow();
    }

    public override void ResignKeyWindow()
    {
        base.ResignKeyWindow();
        KeyResigned?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Command combinations reach the key window here before the main menu sees them.</summary>
    public override bool PerformKeyEquivalent(NSEvent theEvent)
        => (theEvent.Type == NSEventType.KeyDown && KeyDownFilter is { } filter && filter(theEvent)) || base.PerformKeyEquivalent(theEvent);

    public override void SendEvent(NSEvent theEvent)
    {
        if (theEvent.Type == NSEventType.KeyDown && KeyDownFilter is { } filter && filter(theEvent))
            return;

        base.SendEvent(theEvent);
    }
}
