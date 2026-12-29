using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain.Enums;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.SearchBar;

/// <summary>A borderless glyph button of the search bar with a hover fill, used for its pills and commands.</summary>
internal sealed class WinoSearchBarButton : NSButton
{
    private readonly WinoIconView _icon;
    private readonly double _cornerRadius;
    private bool _hovered;

    public WinoSearchBarButton(WinoIconGlyph glyph, double glyphSize, string label, double width, double height, double cornerRadius)
    {
        _cornerRadius = cornerRadius;
        Title = string.Empty;
        Bordered = false;
        ImagePosition = NSCellImagePosition.NoImage;
        TranslatesAutoresizingMaskIntoConstraints = false;
        WantsLayer = true;
        FocusRingType = NSFocusRingType.Exterior;
        SetButtonType(NSButtonType.MomentaryChange);
        Label = label;
        WinoLayout.Size(this, width, height);
        _icon = new WinoIconView(glyph, glyphSize, WinoStyle.SecondaryText) { Colorful = false };
        AddSubview(_icon);
        NSLayoutConstraint.ActivateConstraints(
        [
            _icon.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            _icon.CenterYAnchor.ConstraintEqualTo(CenterYAnchor)
        ]);
        AddTrackingArea(new NSTrackingArea(CGRect.Empty, NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveInKeyWindow | NSTrackingAreaOptions.InVisibleRect, this, null));
    }

    public string Label
    {
        set
        {
            ToolTip = value;
            WinoAccessibility.Label(this, value);
        }
    }

    public NSColor? Tint { set => _icon.Tint = value; }

    /// <summary>False while a thumb is drawn behind the button.</summary>
    public bool ShowsHover { get; set; } = true;

    /// <summary>Moves the focus to the previous or next pill; returns false when there is none.</summary>
    public Func<int, bool>? Step { get; set; }

    public override NSView HitTest(CGPoint aPoint) => base.HitTest(aPoint) is null ? null! : this;

    public override void DrawFocusRingMask() => NSBezierPath.FromRoundedRect(Bounds, (nfloat)_cornerRadius, (nfloat)_cornerRadius).Fill();

    public override CGRect FocusRingMaskBounds => Bounds;

    public override bool WantsUpdateLayer => true;

    public override void UpdateLayer()
    {
        if (Layer is not { } layer) return;
        layer.CornerRadius = (nfloat)_cornerRadius;
        layer.BackgroundColor = _hovered && ShowsHover && Enabled ? NSColor.TertiarySystemFill.CGColor : null;
    }

    public override void MouseEntered(NSEvent theEvent) => SetHovered(true);

    public override void MouseExited(NSEvent theEvent) => SetHovered(false);

    public override void KeyDown(NSEvent theEvent)
    {
        int step = theEvent.KeyCode switch { 123 => -1, 124 => 1, _ => 0 };
        if (step != 0 && UserInterfaceLayoutDirection == NSUserInterfaceLayoutDirection.RightToLeft) step = -step;
        if (step == 0 || Step?.Invoke(step) != true) base.KeyDown(theEvent);
    }

    private void SetHovered(bool hovered)
    {
        _hovered = hovered;
        NeedsDisplay = true;
    }

    /// <summary>The sparkle's small jump when Smart is selected.</summary>
    public void Pop()
    {
        if (WinoSmartSearchStyle.ReducesMotion) return;
        _icon.WantsLayer = true;
        if (_icon.Layer is not { } layer) return;
        var center = new CGPoint(_icon.Bounds.GetMidX(), _icon.Bounds.GetMidY());
        NSValue Frame(double scale, double angle)
            => NSValue.FromCATransform3D(CATransform3D.MakeTranslation(-center.X, -center.Y, 0)
                .Concat(CATransform3D.MakeScale((nfloat)scale, (nfloat)scale, 1))
                .Concat(CATransform3D.MakeRotation((nfloat)(angle * Math.PI / 180), 0, 0, 1))
                .Concat(CATransform3D.MakeTranslation(center.X, center.Y, 0)));

        using var pop = CAKeyFrameAnimation.FromKeyPath("transform");
        pop.Values = [Frame(0.6, 40), Frame(1.25, 10), Frame(1, 0)];
        pop.KeyTimes = [NSNumber.FromDouble(0), NSNumber.FromDouble(0.55), NSNumber.FromDouble(1)];
        pop.Duration = 0.5;
        layer.AddAnimation(pop, "pop");
    }
}
