using CoreGraphics;
using UIKit;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Core.Illustrations;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Common;

/// <summary>
/// The UIKit twin of the AppKit <c>WinoIllustrationView</c>: one of the shared flat duotone empty-state illustrations
/// (<see cref="WinoIllustrations"/>) at a given width; the height follows the drawing's aspect ratio. The neutrals are
/// tinted with the theme accent and follow the appearance, the accent and Increase Contrast. Decorative unless the
/// host passes an accessibility label. Hosts pass the Windows width; on iPhone it is capped at a third of the
/// screen's short side (<see cref="MaximumPhoneWidth"/>).
/// </summary>
public sealed class WinoIllustrationView : UIView
{
    private readonly WinoIllustration _illustration;
    private readonly CGPath?[] _paths;

    public WinoIllustrationView(WinoIllustration illustration, double width, string? accessibilityLabel = null)
    {
        _illustration = illustration;
        _paths = illustration.Shapes.Select(CreatePath).ToArray();
        TranslatesAutoresizingMaskIntoConstraints = false;
        Opaque = false;
        BackgroundColor = UIColor.Clear;
        ContentMode = UIViewContentMode.Redraw;
        width = FitWidth(width);
        WinoLayout.Size(this, width, width * illustration.Height / illustration.Width);
        SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
        SetContentHuggingPriority(1000, UILayoutConstraintAxis.Vertical);

        if (string.IsNullOrEmpty(accessibilityLabel))
        {
            IsAccessibilityElement = false;
            AccessibilityElementsHidden = true;
        }
        else
        {
            IsAccessibilityElement = true;
            AccessibilityTraits = UIAccessibilityTrait.Image;
            AccessibilityLabel = accessibilityLabel;
        }

        WinoTraits.OnAppearanceChanged(this, static view => view.SetNeedsDisplay());
        WinoStyle.AccentWatchers.Add(this, static view => view.SetNeedsDisplay());
    }

    /// <summary>A third of the iPhone screen's short side: 125pt on a 375pt wide iPhone, 131pt on a 393pt one.</summary>
    public static double MaximumPhoneWidth
    {
        get
        {
            var bounds = UIScreen.MainScreen.Bounds;
            return Math.Floor(Math.Min(bounds.Width, bounds.Height) / 3);
        }
    }

    private static double FitWidth(double width)
        => UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone ? Math.Min(width, MaximumPhoneWidth) : width;

    public override void Draw(CGRect rect)
    {
        if (UIGraphics.GetCurrentContext() is not { } context) return;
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
        var traits = TraitCollection;
        bool dark = WinoTraits.IsDark(traits);
        var accent = WinoStyle.Accent.GetResolvedColor(traits);
        accent.GetRGBA(out var red, out var green, out var blue, out _);
        var accentColor = new WinoIllustrationColor(ToByte(red), ToByte(green), ToByte(blue));
        var onAccent = ReadableTextColor.PrefersDarkTextByLuminance(accentColor.R, accentColor.G, accentColor.B) ? UIColor.Black : UIColor.White;

        CGColor low, high;
        if (UIAccessibility.DarkerSystemColorsEnabled || traits.AccessibilityContrast == UIAccessibilityContrast.High)
        {
            low = WinoStyle.SecondaryText.GetResolvedColor(traits).CGColor;
            high = WinoStyle.PrimaryText.GetResolvedColor(traits).CGColor;
        }
        else
        {
            low = ToCGColor(WinoIllustrationPalette.Low(accentColor, dark));
            high = ToCGColor(WinoIllustrationPalette.High(accentColor, dark));
        }

        return new Palette(low, high, ToCGColor(accentColor), onAccent.CGColor, ToCGColor(WinoIllustrationPalette.Warm(dark)));
    }

    private static byte ToByte(nfloat component) => (byte)Math.Round(Math.Clamp((double)component, 0, 1) * 255);

    private static CGColor ToCGColor(WinoIllustrationColor color)
        => UIColor.FromRGB(color.R, color.G, color.B).CGColor;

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
