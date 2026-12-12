using CoreGraphics;
using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Wino Intelligence branding: the Windows WinoIntelligenceBrandIconBrush gradient (0,0 to 1,1)
/// for glyphs, the flat brand colour for small shapes.
/// </summary>
public static class WinoIntelligenceBrand
{
    private static readonly nfloat[] Locations = [0, 0.42f, 0.66f, 1];

    /// <summary>Flat brand colour (WinoIllustrationBrandSolidBrush).</summary>
    public static UIColor Solid => WinoStyle.Dynamic(WinoStyle.Hex(0x3B84E8), WinoStyle.Hex(0x7FBAFF));

    public static CGGradient Gradient(bool dark)
    {
        var colors = dark
            ? new[] { WinoStyle.Hex(0x5FA8FF), WinoStyle.Hex(0x72D1FF), WinoStyle.Hex(0xB59BFF), WinoStyle.Hex(0x3298F4) }
            : new[] { WinoStyle.Hex(0x075FCC), WinoStyle.Hex(0x58BFFF), WinoStyle.Hex(0x7C5CFC), WinoStyle.Hex(0x1685EA) };
        return new CGGradient(CGColorSpace.CreateSrgb() ?? CGColorSpace.CreateDeviceRGB(), colors.Select(color => color.CGColor).ToArray(), Locations);
    }

    /// <summary>Fills the current clip/mask with the brand gradient from the top-left to the bottom-right of <paramref name="rect"/> (UIKit coordinates).</summary>
    public static void FillGradient(CGContext context, CGRect rect, bool dark)
    {
        using var gradient = Gradient(dark);
        context.DrawLinearGradient(gradient, new CGPoint(rect.Left, rect.Top), new CGPoint(rect.Right, rect.Bottom),
            CGGradientDrawingOptions.DrawsBeforeStartLocation | CGGradientDrawingOptions.DrawsAfterEndLocation);
    }
}

/// <summary>A Wino glyph filled with the brand gradient instead of a flat tint.</summary>
public sealed class BrandIconView : UIView
{
    private string _glyph;
    private readonly double _size;

    public BrandIconView(WinoIconGlyph glyph, double size)
    {
        _glyph = WinoIcons.Glyph(glyph);
        _size = size;
        TranslatesAutoresizingMaskIntoConstraints = false;
        BackgroundColor = UIColor.Clear;
        Opaque = false;
        ContentMode = UIViewContentMode.Redraw;
        IsAccessibilityElement = false;
        WinoLayout.Size(this, size, size);
        SetContentHuggingPriority(750, UILayoutConstraintAxis.Horizontal);
        SetContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
        WinoTraits.OnAppearanceChanged(this, static view => view.SetNeedsDisplay());
        WinoIcons.StyleChanged += StyleChanged;
    }

    public WinoIconGlyph Icon { set { _glyph = WinoIcons.Glyph(value); SetNeedsDisplay(); } }

    public override CGSize IntrinsicContentSize => new(_size, _size);

    private void StyleChanged(object? sender, EventArgs e) => SetNeedsDisplay();

    public override void Draw(CGRect rect)
    {
        if (UIGraphics.GetCurrentContext() is not { } context) return;
        var size = Math.Min(_size, Math.Min(Bounds.Width, Bounds.Height));
        var box = new CGRect(Bounds.GetMidX() - size / 2, Bounds.GetMidY() - size / 2, size, size);
        context.BeginTransparencyLayer();
        WinoIcons.Draw(_glyph, box, UIColor.Black, TraitCollection, false);
        context.SetBlendMode(CGBlendMode.SourceIn);
        WinoIntelligenceBrand.FillGradient(context, box, WinoIcons.IsDark(TraitCollection));
        context.EndTransparencyLayer();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) WinoIcons.StyleChanged -= StyleChanged;
        base.Dispose(disposing);
    }
}
