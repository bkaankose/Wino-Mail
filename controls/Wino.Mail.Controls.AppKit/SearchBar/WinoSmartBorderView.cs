using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.SearchBar;

/// <summary>
/// The purple outline of the search bar in Smart: it draws itself around the field once, then stays calm.
/// While a question runs, a light runs around it. It never takes clicks.
/// </summary>
internal sealed class WinoSmartBorderView : NSView
{
    private const double StrokeWidth = 1.5;
    private const double GlowOpacity = 0.6;
    private const double RunnerLength = 0.09;
    private const double TailLength = 0.24;
    private static readonly (double Width, double Opacity)[] GlowRings = [(4, 0.30), (8, 0.15), (13, 0.08)];

    private readonly double _cornerRadius;
    private readonly CALayer _smart = new() { Hidden = true };
    private readonly CALayer _glow = new() { Opacity = (float)GlowOpacity };
    private readonly CALayer _runner = new() { Opacity = 0 };
    private readonly CAShapeLayer _border = Shape(StrokeWidth);
    private readonly CAShapeLayer _light = Shape(2);
    private readonly CAShapeLayer _tail = Shape(2);
    private readonly CAShapeLayer[] _rings = GlowRings.Select(static ring => Shape(StrokeWidth + ring.Width)).ToArray();
    private double _perimeter;
    private nfloat _drawStart;
    private bool _isActive;
    private bool _isRunning;

    public WinoSmartBorderView(double cornerRadius)
    {
        _cornerRadius = cornerRadius;
        WantsLayer = true;
        TranslatesAutoresizingMaskIntoConstraints = false;
        foreach (var ring in _rings) _glow.AddSublayer(ring);
        _runner.AddSublayer(_tail);
        _runner.AddSublayer(_light);
        _smart.AddSublayer(_glow);
        _smart.AddSublayer(_border);
        _smart.AddSublayer(_runner);
        Layer!.AddSublayer(_smart);
        Layer.MasksToBounds = false;
        AccessibilityElement = false;
        ApplyColors();
    }

    /// <summary>Where the outline starts to draw: the centre of the Smart pill, from the left edge.</summary>
    public nfloat DrawStart
    {
        get => _drawStart;
        set { if (Math.Abs(_drawStart - value) < 0.5) return; _drawStart = value; Arrange(); }
    }

    public void SetActive(bool active, bool animate)
    {
        if (_isActive == active) return;
        _isActive = active;
        WithoutImplicitAnimations(() => _smart.Hidden = !active);
        if (active && animate && !WinoSmartSearchStyle.ReducesMotion) Draw();
        ApplyRunner();
    }

    public void SetRunning(bool running)
    {
        if (_isRunning == running) return;
        _isRunning = running;
        ApplyRunner();
    }

    public override NSView HitTest(CGPoint aPoint) => null!;

    public override void Layout()
    {
        base.Layout();
        Arrange();
    }

    public override void ViewDidMoveToWindow()
    {
        base.ViewDidMoveToWindow();
        ApplyRunner();
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        ApplyColors();
    }

    public void ApplyColors() => EffectiveAppearance.PerformAsCurrentDrawingAppearance(() => WithoutImplicitAnimations(() =>
    {
        bool contrast = WinoSmartSearchStyle.IncreasesContrast;
        _border.StrokeColor = WinoSmartSearchStyle.Border.CGColor;
        _border.LineWidth = (nfloat)(contrast ? 2.5 : StrokeWidth);
        _glow.Hidden = contrast;
        for (int index = 0; index < _rings.Length; index++)
            _rings[index].StrokeColor = WinoSmartSearchStyle.Border.ColorWithAlphaComponent((nfloat)GlowRings[index].Opacity).CGColor;
        _light.StrokeColor = WinoSmartSearchStyle.Runner.CGColor;
        _tail.StrokeColor = WinoSmartSearchStyle.Runner.ColorWithAlphaComponent((nfloat)0.4).CGColor;
    }));

    private void Arrange()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        const double inset = StrokeWidth / 2;
        var rect = Bounds.Inset((nfloat)inset, (nfloat)inset);
        double radius = _cornerRadius - inset;
        using var path = Outline(rect, (nfloat)radius);
        _perimeter = 2 * (rect.Width - 2 * radius) + 2 * (rect.Height - 2 * radius) + 2 * Math.PI * radius;
        WithoutImplicitAnimations(() =>
        {
            foreach (var layer in new CALayer[] { _smart, _glow, _runner, _border, _light, _tail }.Concat(_rings)) layer.Frame = Bounds;
            foreach (var shape in new[] { _border, _light, _tail }.Concat(_rings)) shape.Path = path;
            _light.LineDashPattern = Dash(RunnerLength);
            _tail.LineDashPattern = Dash(TailLength);
        });
        ApplyRunner();
    }

    /// <summary>A closed clockwise outline that starts on the top edge, above the Smart pill.</summary>
    private CGPath Outline(CGRect rect, nfloat radius)
    {
        var start = (nfloat)Math.Clamp(_drawStart, rect.GetMinX() + radius, rect.GetMaxX() - radius);
        var path = new CGPath();
        path.MoveToPoint(start, rect.GetMaxY());
        path.AddArcToPoint(rect.GetMaxX(), rect.GetMaxY(), rect.GetMaxX(), rect.GetMidY(), radius);
        path.AddArcToPoint(rect.GetMaxX(), rect.GetMinY(), rect.GetMidX(), rect.GetMinY(), radius);
        path.AddArcToPoint(rect.GetMinX(), rect.GetMinY(), rect.GetMinX(), rect.GetMidY(), radius);
        path.AddArcToPoint(rect.GetMinX(), rect.GetMaxY(), start, rect.GetMaxY(), radius);
        path.CloseSubpath();
        return path;
    }

    private NSNumber[] Dash(double share) => [NSNumber.FromDouble(_perimeter * share), NSNumber.FromDouble(_perimeter * (1 - share))];

    private void Draw()
    {
        using var draw = CABasicAnimation.FromKeyPath("strokeEnd");
        draw.From = NSNumber.FromDouble(0);
        draw.To = NSNumber.FromDouble(1);
        draw.Duration = 0.7;
        draw.TimingFunction = CAMediaTimingFunction.FromControlPoints(0.3f, 0, 0.1f, 1);
        foreach (var shape in _rings.Append(_border)) shape.AddAnimation(draw, "draw");

        using var glow = CAKeyFrameAnimation.FromKeyPath("opacity");
        glow.Values = [NSNumber.FromDouble(0), NSNumber.FromDouble(1), NSNumber.FromDouble(GlowOpacity)];
        glow.KeyTimes = [NSNumber.FromDouble(0), NSNumber.FromDouble(0.6), NSNumber.FromDouble(1)];
        glow.Duration = 0.9;
        _glow.AddAnimation(glow, "glow");
    }

    private void ApplyRunner()
    {
        _light.RemoveAnimation("lap");
        _tail.RemoveAnimation("lap");
        bool run = _isActive && _isRunning && Window is not null && _perimeter > 0 && !WinoSmartSearchStyle.ReducesMotion;
        _runner.Opacity = run ? 1 : 0;
        if (!run) return;
        Lap(_light, -(TailLength - RunnerLength) * _perimeter);
        Lap(_tail, 0);
    }

    private void Lap(CAShapeLayer shape, double phase)
    {
        using var lap = CABasicAnimation.FromKeyPath("lineDashPhase");
        lap.From = NSNumber.FromDouble(phase);
        lap.To = NSNumber.FromDouble(phase - _perimeter);
        lap.Duration = 1.6;
        lap.RepeatCount = float.PositiveInfinity;
        shape.AddAnimation(lap, "lap");
    }

    private static CAShapeLayer Shape(double width) => new() { FillColor = null, LineWidth = (nfloat)width };

    private static void WithoutImplicitAnimations(Action change)
    {
        CATransaction.Begin();
        CATransaction.DisableActions = true;
        change();
        CATransaction.Commit();
    }
}
