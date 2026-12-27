using AppKit;
using CoreGraphics;
using Wino.Core.Domain;

namespace Wino.Mail.MacOS.Infrastructure.Mcp;

/// <summary>
/// The small window for requests of AI apps. It floats above other apps and on every space, and never activates Wino:
/// it gets the keyboard only when the user clicks in it. Its close button refuses the request.
/// </summary>
internal sealed class McpApprovalPanel : NSPanel
{
    public McpApprovalPanel(NSView content, Action refuse)
        : base(new CGRect(0, 0, 440, 300), NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.NonactivatingPanel | NSWindowStyle.FullSizeContentView, NSBackingStore.Buffered, false)
    {
        Title = Translator.McpApproval_WindowName;
        TitleVisibility = NSWindowTitleVisibility.Hidden;
        TitlebarAppearsTransparent = true;
        MovableByWindowBackground = true;
        FloatingPanel = true;
        Level = NSWindowLevel.Floating;
        CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary;
        HidesOnDeactivate = false;
        BecomesKeyOnlyIfNeeded = false;
        WorksWhenModal = true;
        AnimationBehavior = NSWindowAnimationBehavior.UtilityWindow;
        ReleaseWhenClosed(false);
        // The window itself goes when the queue has no request left.
        WindowShouldClose = _ =>
        {
            refuse();
            return false;
        };
        if (StandardWindowButton(NSWindowButton.MiniaturizeButton) is { } minimize) minimize.Hidden = true;
        if (StandardWindowButton(NSWindowButton.ZoomButton) is { } zoom) zoom.Hidden = true;

        var root = new NSView(new CGRect(0, 0, 440, 300));
        root.AddSubview(content);
        content.TopAnchor.ConstraintEqualTo(root.TopAnchor).Active = true;
        content.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor).Active = true;
        content.WidthAnchor.ConstraintEqualTo((nfloat)Views.Mcp.McpApprovalView.ContentWidth).Active = true;
        ContentView = root;
    }

    public override bool CanBecomeKeyWindow => true;

    public override bool CanBecomeMainWindow => false;
}
