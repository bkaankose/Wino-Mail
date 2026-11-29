using AppKit;
using CoreAnimation;
using Foundation;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Extras;

/// <summary>
/// The surface of the Daily briefing and Agenda panels that slide over the content: the popover material blurring
/// the page underneath (Windows uses in-app acrylic), with the top-left radius and stroke of a zone. Reduce
/// transparency and Increase contrast switch it to the opaque panel fill.
/// </summary>
internal sealed class SidePanelSurfaceView : WinoSurfaceView
{
    private static NSColor OpaqueFill { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0xF6F6F7), WinoStyle.Hex(0x2B2B2E));

    private readonly NSVisualEffectView _material = new()
    {
        Material = NSVisualEffectMaterial.Popover,
        BlendingMode = NSVisualEffectBlendingMode.WithinWindow,
        State = NSVisualEffectState.Active
    };

    private NSObject? _displayOptionsObserver;

    public SidePanelSurfaceView()
    {
        CornerRadius = WinoStyle.ZoneRadius;
        Corners = CACornerMask.MinXMinYCorner;
        Stroke = WinoStyle.ZoneStroke;
        WinoLayout.Fill(_material, this);
        ApplyMaterial();
    }

    internal bool UsesMaterial => !_material.Hidden;

    public override void ViewDidMoveToWindow()
    {
        base.ViewDidMoveToWindow();
        if (Window is not null && _displayOptionsObserver is null)
        {
            _displayOptionsObserver = NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(
                NSWorkspace.DisplayOptionsDidChangeNotification, _ => ApplyMaterial());
            ApplyMaterial();
        }
        else if (Window is null) StopObserving();
    }

    private void ApplyMaterial()
    {
        var workspace = NSWorkspace.SharedWorkspace;
        bool opaque = workspace.AccessibilityDisplayShouldReduceTransparency || workspace.AccessibilityDisplayShouldIncreaseContrast;
        _material.Hidden = opaque;
        Fill = opaque ? OpaqueFill : null;
    }

    private void StopObserving()
    {
        if (_displayOptionsObserver is null) return;
        NSWorkspace.SharedWorkspace.NotificationCenter.RemoveObserver(_displayOptionsObserver);
        _displayOptionsObserver.Dispose();
        _displayOptionsObserver = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) StopObserving();
        base.Dispose(disposing);
    }
}
