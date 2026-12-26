using AppKit;
using CoreGraphics;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Wino Intelligence branding: the Windows WinoIntelligenceBrandIconBrush gradient (0,0 to 1,1)
/// for glyphs, the flat brand colour for small shapes, and the promotion illustration.
/// </summary>
public static class WinoIntelligenceBrand
{
    private static readonly nfloat[] Locations = [0, 0.42f, 0.66f, 1];

    /// <summary>Flat brand colour (WinoIllustrationBrandSolidBrush).</summary>
    public static NSColor Solid => WinoStyle.Dynamic(WinoStyle.Hex(0x3B84E8), WinoStyle.Hex(0x7FBAFF));

    public static CGGradient Gradient(bool dark)
    {
        var colors = dark
            ? new[] { WinoStyle.Hex(0x5FA8FF), WinoStyle.Hex(0x72D1FF), WinoStyle.Hex(0xB59BFF), WinoStyle.Hex(0x3298F4) }
            : new[] { WinoStyle.Hex(0x075FCC), WinoStyle.Hex(0x58BFFF), WinoStyle.Hex(0x7C5CFC), WinoStyle.Hex(0x1685EA) };
        return new CGGradient(CGColorSpace.CreateSrgb(), colors.Select(color => color.CGColor).ToArray(), Locations);
    }

    /// <summary>Fills the current clip/mask with the brand gradient running from the top-left to the bottom-right of <paramref name="rect"/>.</summary>
    public static void FillGradient(CGContext context, CGRect rect, bool dark, bool flipped)
    {
        var start = flipped ? new CGPoint(rect.Left, rect.Top) : new CGPoint(rect.Left, rect.Bottom);
        var end = flipped ? new CGPoint(rect.Right, rect.Bottom) : new CGPoint(rect.Right, rect.Top);
        context.DrawLinearGradient(Gradient(dark), start, end, CGGradientDrawingOptions.DrawsBeforeStartLocation | CGGradientDrawingOptions.DrawsAfterEndLocation);
    }
}

/// <summary>A Wino glyph filled with the brand gradient instead of a flat tint.</summary>
public sealed class BrandIconView : NSView
{
    private string _glyph;
    private readonly double _size;

    public BrandIconView(WinoIconGlyph glyph, double size)
    {
        _glyph = WinoIcons.Glyph(glyph);
        _size = size;
        TranslatesAutoresizingMaskIntoConstraints = false;
        WinoLayout.Size(this, size, size);
        SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
    }

    public WinoIconGlyph Icon { set { _glyph = WinoIcons.Glyph(value); NeedsDisplay = true; } }

    public override CGSize IntrinsicContentSize => new(_size, _size);

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        NeedsDisplay = true;
    }

    public override void DrawRect(CGRect dirtyRect)
    {
        if (NSGraphicsContext.CurrentContext?.CGContext is not { } context) return;
        var size = Math.Min(_size, Math.Min(Bounds.Width, Bounds.Height));
        var rect = new CGRect(Bounds.GetMidX() - size / 2, Bounds.GetMidY() - size / 2, size, size);
        context.BeginTransparencyLayer();
        WinoIcons.Draw(_glyph, rect, NSColor.Black, EffectiveAppearance, false);
        context.SetBlendMode(CGBlendMode.SourceIn);
        WinoIntelligenceBrand.FillGradient(context, rect, WinoIcons.IsDark(EffectiveAppearance), IsFlipped);
        context.EndTransparencyLayer();
    }
}
