using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Settings;

/// <summary>The settings page illustrations: push, shield, moon, badge and empty (design/bundle.js <c>ART</c>).</summary>
public enum WinoSettingsIllustration
{
    Push,
    Shield,
    Moon,
    Badge,
    Empty,
}

/// <summary>
/// A flat illustration drawn in code in the accent colour over the group surface, scaled into a 240 × 120 canvas. The
/// shapes follow the design's composition; the colours are the accent and the group fill, so it follows the theme and dark mode.
/// </summary>
public sealed class WinoSettingsIllustrationView : UIView
{
    private const double CanvasWidth = 240;
    private const double CanvasHeight = 120;

    private readonly WinoSettingsIllustration _kind;

    public WinoSettingsIllustrationView(WinoSettingsIllustration kind)
    {
        _kind = kind;
        TranslatesAutoresizingMaskIntoConstraints = false;
        BackgroundColor = UIColor.Clear;
        IsAccessibilityElement = false;
        ContentMode = UIViewContentMode.Redraw;
        WinoTraits.OnAppearanceChanged(this, static view => view.SetNeedsDisplay());
        var ratio = HeightAnchor.ConstraintEqualTo(WidthAnchor, (nfloat)(CanvasHeight / CanvasWidth));
        ratio.Priority = 999;
        ratio.Active = true;
    }

    public override CGSize IntrinsicContentSize => new(220, 110);

    public override void Draw(CGRect rect)
    {
        var context = UIGraphics.GetCurrentContext();
        if (context is null) return;

        var scale = Math.Min(rect.Width / CanvasWidth, rect.Height / CanvasHeight);
        var offset = new CGPoint((rect.Width - CanvasWidth * scale) / 2, (rect.Height - CanvasHeight * scale) / 2);
        context.SaveState();
        context.TranslateCTM(rect.X + offset.X, rect.Y + offset.Y);
        context.ScaleCTM((nfloat)scale, (nfloat)scale);

        var accent = WinoSettingsStyle.Accent;
        var card = WinoSettingsStyle.GroupFill;
        switch (_kind)
        {
            case WinoSettingsIllustration.Push:
                DrawPush(accent, card);
                break;
            case WinoSettingsIllustration.Shield:
                DrawShield(accent, card);
                break;
            case WinoSettingsIllustration.Moon:
                DrawMoon(accent, card);
                break;
            case WinoSettingsIllustration.Badge:
                DrawBadge(accent, card);
                break;
            case WinoSettingsIllustration.Empty:
                DrawEmpty(accent, card);
                break;
        }

        context.RestoreState();
    }

    private static void Fill(UIColor color, UIBezierPath path, double alpha = 1)
    {
        color.ColorWithAlpha((nfloat)alpha).SetFill();
        path.Fill();
    }

    private static UIBezierPath Rounded(double x, double y, double width, double height, double radius)
        => UIBezierPath.FromRoundedRect(new CGRect(x, y, width, height), (nfloat)radius);

    private static UIBezierPath Circle(double cx, double cy, double radius)
        => UIBezierPath.FromOval(new CGRect(cx - radius, cy - radius, radius * 2, radius * 2));

    private static void DrawPush(UIColor accent, UIColor card)
    {
        var phone = Rounded(84, 8, 72, 112, 14);
        card.SetFill();
        phone.Fill();
        accent.SetStroke();
        phone.LineWidth = 2.5f;
        phone.Stroke();
        Fill(accent, Rounded(60, 30, 120, 26, 13));
        Fill(card, Circle(74, 43, 6));
        Fill(card, Rounded(88, 39, 56, 8, 4));
        Fill(accent, Rounded(72, 64, 96, 22, 11), 0.45f);
        Fill(accent, Rounded(82, 94, 76, 16, 8), 0.2f);
    }

    private static void DrawShield(UIColor accent, UIColor card)
    {
        var shield = new UIBezierPath();
        shield.MoveTo(new CGPoint(120, 8));
        shield.AddLineTo(new CGPoint(164, 23));
        shield.AddLineTo(new CGPoint(164, 55));
        shield.AddCurveToPoint(new CGPoint(120, 109), new CGPoint(164, 83), new CGPoint(145, 101));
        shield.AddCurveToPoint(new CGPoint(76, 55), new CGPoint(95, 101), new CGPoint(76, 83));
        shield.AddLineTo(new CGPoint(76, 23));
        shield.ClosePath();
        Fill(accent, shield);

        var check = new UIBezierPath();
        check.MoveTo(new CGPoint(100, 58));
        check.AddLineTo(new CGPoint(114, 72));
        check.AddLineTo(new CGPoint(142, 42));
        card.SetStroke();
        check.LineWidth = 9;
        check.LineCapStyle = CGLineCap.Round;
        check.LineJoinStyle = CGLineJoin.Round;
        check.Stroke();

        Fill(accent, Circle(46, 40, 7), 0.3f);
        Fill(accent, Circle(196, 34, 5), 0.3f);
        Fill(accent, Circle(204, 84, 9), 0.3f);
        Fill(accent, Circle(38, 88, 5), 0.3f);
    }

    private static void DrawMoon(UIColor accent, UIColor card)
    {
        Fill(accent, Circle(108, 60, 44));
        Fill(card, Circle(140, 40, 36));
        Fill(accent, Rounded(150, 22, 52, 14, 7), 0.3f);
        Fill(accent, Rounded(166, 46, 36, 14, 7), 0.3f);
        Fill(accent, Circle(46, 30, 5), 0.3f);
        Fill(accent, Circle(60, 98, 7), 0.3f);
    }

    private static void DrawBadge(UIColor accent, UIColor card)
    {
        Fill(accent, Rounded(76, 24, 84, 84, 22), 0.25f);
        Fill(accent, Rounded(96, 50, 44, 32, 6));

        var flap = new UIBezierPath();
        flap.MoveTo(new CGPoint(96, 54));
        flap.AddLineTo(new CGPoint(118, 69));
        flap.AddLineTo(new CGPoint(140, 54));
        card.SetStroke();
        flap.LineWidth = 3;
        flap.Stroke();

        Fill(WinoSettingsStyle.TileColor("red"), Circle(160, 28, 20));
        Fill(WinoSettingsStyle.OnTile, Rounded(150, 24, 20, 8, 4));
    }

    private static void DrawEmpty(UIColor accent, UIColor card)
    {
        Fill(accent, Rounded(70, 18, 100, 92, 12), 0.18f);
        Fill(accent, Rounded(86, 36, 68, 8, 4));
        Fill(accent, Rounded(86, 54, 50, 8, 4), 0.5f);
        Fill(accent, Rounded(86, 72, 60, 8, 4), 0.5f);
        Fill(accent, Circle(170, 100, 18));

        var plus = new UIBezierPath();
        plus.MoveTo(new CGPoint(162, 100));
        plus.AddLineTo(new CGPoint(178, 100));
        plus.MoveTo(new CGPoint(170, 92));
        plus.AddLineTo(new CGPoint(170, 108));
        card.SetStroke();
        plus.LineWidth = 4;
        plus.LineCapStyle = CGLineCap.Round;
        plus.Stroke();
    }
}
