using AppKit;
using CoreGraphics;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Core.Illustrations;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.Common;

/// <summary>
/// Draws one of the shared flat duotone empty-state illustrations (<see cref="WinoIllustrations"/>) at a
/// given width; the height follows the drawing's aspect ratio. The neutrals are tinted with the theme
/// accent and follow the appearance, the accent and Increase Contrast. Decorative unless the host
/// passes an accessibility label.
/// </summary>
public sealed class WinoIllustrationView : NSView
{
    private readonly WinoIllustration _illustration;
    private readonly CGPath?[] _paths;

    public WinoIllustrationView(WinoIllustration illustration, double width, string? accessibilityLabel = null)
    {
        _illustration = illustration;
        _paths = illustration.Shapes.Select(CreatePath).ToArray();
        TranslatesAutoresizingMaskIntoConstraints = false;
        WinoLayout.Size(this, width, width * illustration.Height / illustration.Width);
        SetContentHuggingPriorityForOrientation(1000, NSLayoutConstraintOrientation.Horizontal);
        SetContentHuggingPriorityForOrientation(1000, NSLayoutConstraintOrientation.Vertical);

        if (string.IsNullOrEmpty(accessibilityLabel))
        {
            AccessibilityElement = false;
        }
        else
        {
            AccessibilityElement = true;
            AccessibilityRole = NSAccessibilityRoles.ImageRole;
            AccessibilityLabel = accessibilityLabel;
        }

        WinoStyle.AccentWatchers.Add(this, static view => view.NeedsDisplay = true);
    }

    public override bool IsFlipped => true;

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        NeedsDisplay = true;
    }

    public override void DrawRect(CGRect dirtyRect)
    {
        if (NSGraphicsContext.CurrentContext?.CGContext is not { } context) return;
        var drawing = _illustration;
        var scale = Math.Min(Bounds.Width / drawing.Width, Bounds.Height / drawing.Height);
        if (scale <= 0) return;

        var palette = ResolvePalette();
        context.SaveState();
        context.TranslateCTM((nfloat)((Bounds.Width - drawing.Width * scale) / 2), (nfloat)((Bounds.Height - drawing.Height * scale) / 2));
        context.ScaleCTM((nfloat)scale, (nfloat)scale);
        context.TranslateCTM((nfloat)(-drawing.OriginX), (nfloat)(-drawing.OriginY));

        for (int i = 0; i < drawing.Shapes.Length; i++)
        {
            var shape = drawing.Shapes[i];
            if (_paths[i] is not { } path) continue;

            if (shape.Fill is { } fill)
            {
                context.SetFillColor(palette.Get(fill));
                context.AddPath(path);
                context.FillPath();
            }

            if (shape.Stroke is { } stroke && shape.StrokeWidth > 0)
            {
                context.SetStrokeColor(palette.Get(stroke));
                context.SetLineWidth((nfloat)shape.StrokeWidth);
                context.SetLineCap(shape.RoundStroke ? CGLineCap.Round : CGLineCap.Butt);
                context.SetLineJoin(shape.RoundStroke ? CGLineJoin.Round : CGLineJoin.Miter);
                context.AddPath(path);
                context.StrokePath();
            }
        }

        context.RestoreState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            WinoStyle.AccentWatchers.Remove(this);
            foreach (var path in _paths) path?.Dispose();
        }
        base.Dispose(disposing);
    }

    private Palette ResolvePalette()
    {
        bool dark = WinoIcons.IsDark(EffectiveAppearance);
        var accent = ToSrgb(WinoStyle.Accent);
        var accentColor = new WinoIllustrationColor(ToByte(accent.RedComponent), ToByte(accent.GreenComponent), ToByte(accent.BlueComponent));
        var onAccent = ReadableTextColor.PrefersDarkTextByLuminance(accentColor.R, accentColor.G, accentColor.B) ? NSColor.Black : NSColor.White;

        CGColor low, high;
        if (NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldIncreaseContrast)
        {
            low = ToSrgb(NSColor.SecondaryLabel).CGColor;
            high = ToSrgb(NSColor.Label).CGColor;
        }
        else
        {
            low = ToCGColor(WinoIllustrationPalette.Low(accentColor, dark));
            high = ToCGColor(WinoIllustrationPalette.High(accentColor, dark));
        }

        return new Palette(low, high, accent.CGColor, onAccent.CGColor, ToCGColor(WinoIllustrationPalette.Warm(dark)));
    }

    private static NSColor ToSrgb(NSColor color) => color.UsingColorSpace(NSColorSpace.SRGBColorSpace) ?? color;

    private static byte ToByte(nfloat component) => (byte)Math.Round(Math.Clamp((double)component, 0, 1) * 255);

    private static CGColor ToCGColor(WinoIllustrationColor color)
        => NSColor.FromSrgb((nfloat)(color.R / 255.0), (nfloat)(color.G / 255.0), (nfloat)(color.B / 255.0), 1).CGColor;

    private static CGPath? CreatePath(WinoIllustrationShape shape)
    {
        var rect = new CGRect(shape.X, shape.Y, shape.Width, shape.Height);
        switch (shape.Kind)
        {
            case WinoIllustrationShapeKind.Rectangle:
                var radius = (nfloat)Math.Min(shape.CornerRadius, Math.Min(shape.Width, shape.Height) / 2);
                return CGPath.FromRoundedRect(rect, radius, radius);
            case WinoIllustrationShapeKind.Ellipse:
                return CGPath.EllipseFromRect(rect);
            case WinoIllustrationShapeKind.Path:
                var path = new CGPath();
                foreach (var segment in shape.Segments)
                {
                    switch (segment.Kind)
                    {
                        case WinoPathSegmentKind.Move:
                            path.MoveToPoint((nfloat)segment.X, (nfloat)segment.Y);
                            break;
                        case WinoPathSegmentKind.Line:
                            path.AddLineToPoint((nfloat)segment.X, (nfloat)segment.Y);
                            break;
                        case WinoPathSegmentKind.Cubic:
                            path.AddCurveToPoint((nfloat)segment.X1, (nfloat)segment.Y1, (nfloat)segment.X2, (nfloat)segment.Y2, (nfloat)segment.X, (nfloat)segment.Y);
                            break;
                        case WinoPathSegmentKind.Close:
                            path.CloseSubpath();
                            break;
                    }
                }
                return path;
            default:
                return null;
        }
    }

    private readonly record struct Palette(CGColor Low, CGColor High, CGColor Accent, CGColor OnAccent, CGColor Warm)
    {
        public CGColor Get(WinoIllustrationTone tone) => tone switch
        {
            WinoIllustrationTone.Low => Low,
            WinoIllustrationTone.High => High,
            WinoIllustrationTone.Accent => Accent,
            WinoIllustrationTone.OnAccent => OnAccent,
            _ => Warm,
        };
    }
}
