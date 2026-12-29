using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinRT;

namespace Wino.Mail.Controls.SearchBar;

/// <summary>
/// The purple Smart outline. It draws itself once when Smart is selected and then stays still; a light runs along it
/// only while a search is running. Everything runs on the compositor, so a busy UI thread does not stop it.
/// </summary>
public sealed partial class WinoSearchBar
{
    private const float SmartStroke = 1.5f;
    private const float FieldCorner = 16f;
    private const float PillStep = 30f;
    private const float GlowOpacity = 0.6f;

    // The rings that make the glow, as extra stroke width and opacity. A blurred shadow would need a mask surface.
    private static readonly (float Width, float Opacity)[] GlowRings = [(4f, 0.30f), (8f, 0.15f), (13f, 0.08f)];

    private readonly UISettings _uiSettings = new();
    private readonly List<CompositionSpriteShape> _glowShapes = [];
    private FrameworkElement? _smartHost;
    private FrameworkElement? _reachThumb;
    private ShapeVisual? _smartVisual;
    private ShapeVisual? _glowVisual;
    private ShapeVisual? _lightVisual;
    private CompositionRoundedRectangleGeometry? _outline;
    private CompositionRoundedRectangleGeometry? _light;
    private CompositionRoundedRectangleGeometry? _tail;
    private CompositionColorBrush? _outlineBrush;
    private CompositionColorBrush? _lightBrush;
    private CompositionColorBrush? _tailBrush;
    private int _pillIndex = -1;
    private bool _smartShown;
    private bool _lightRunning;

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void AttachSmartBorder()
    {
        _smartHost = GetTemplateChild("PART_SmartBorderHost") as FrameworkElement;
        _reachThumb = GetTemplateChild("PART_ReachThumb") as FrameworkElement;
        _pillIndex = -1;
        if (_reachThumb is not null) ElementCompositionPreview.SetIsTranslationEnabled(_reachThumb, true);
        if (_smartHost is not null) _smartHost.SizeChanged += OnSmartHostSizeChanged;
    }

    private void DetachSmartBorder()
    {
        if (_smartHost is not null)
        {
            _smartHost.SizeChanged -= OnSmartHostSizeChanged;
            ElementCompositionPreview.SetElementChildVisual(_smartHost, null);
        }

        _smartVisual?.Dispose();
        _glowShapes.Clear();
        _smartHost = null;
        _reachThumb = null;
        _smartVisual = _glowVisual = _lightVisual = null;
        _outline = _light = _tail = null;
        _outlineBrush = _lightBrush = _tailBrush = null;
        _smartShown = _lightRunning = false;
    }

    private void MoveReachThumb(int index, bool animate)
    {
        if (_reachThumb is null || index == _pillIndex) return;
        animate &= _pillIndex >= 0 && _uiSettings.AnimationsEnabled;
        _pillIndex = index;

        var visual = ElementCompositionPreview.GetElementVisual(_reachThumb);
        var target = new Vector3(index * PillStep, 0, 0);
        visual.StopAnimation("Translation");
        if (!animate)
        {
            visual.Properties.InsertVector3("Translation", target);
            return;
        }

        var compositor = visual.Compositor;
        using var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(1f, target, compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        slide.Duration = TimeSpan.FromMilliseconds(280);
        visual.StartAnimation("Translation", slide);
    }

    private void RefreshSmartBorder(bool animate)
    {
        var show = IsSmart;
        if (show) CreateSmartVisuals();
        if (_smartVisual is null) return;

        if (show != _smartShown)
        {
            _smartShown = show;
            _smartVisual.IsVisible = show;
            if (show && animate && _uiSettings.AnimationsEnabled) DrawSmartBorder();
        }

        RunLight(show && IsSearching && _uiSettings.AnimationsEnabled);
    }

    private void CreateSmartVisuals()
    {
        if (_smartVisual is not null || _smartHost is null) return;
        var compositor = ElementCompositionPreview.GetElementVisual(_smartHost).Compositor;

        _outlineBrush = compositor.CreateColorBrush();
        _lightBrush = compositor.CreateColorBrush();
        _tailBrush = compositor.CreateColorBrush();
        _outline = compositor.CreateRoundedRectangleGeometry();
        _light = compositor.CreateRoundedRectangleGeometry();
        _tail = compositor.CreateRoundedRectangleGeometry();

        // The light and its longer, fainter tail end at the same point of the outline.
        _light.TrimStart = 0.15f;
        _light.TrimEnd = 0.24f;
        _tail.TrimEnd = 0.24f;

        _smartVisual = compositor.CreateShapeVisual();
        _glowVisual = compositor.CreateShapeVisual();
        _lightVisual = compositor.CreateShapeVisual();
        _lightVisual.Opacity = 0f;
        _glowVisual.Opacity = GlowOpacity;

        foreach (var (width, _) in GlowRings)
        {
            var ring = AddStroke(compositor, _glowVisual, _outline, compositor.CreateColorBrush(), SmartStroke + width);
            _glowShapes.Add(ring);
        }

        AddStroke(compositor, _smartVisual, _outline, _outlineBrush, SmartStroke);
        AddStroke(compositor, _lightVisual, _tail, _tailBrush, 2f);
        AddStroke(compositor, _lightVisual, _light, _lightBrush, 2f);

        _smartVisual.Children.InsertAtBottom(_glowVisual);
        _smartVisual.Children.InsertAtTop(_lightVisual);
        _smartVisual.IsVisible = false;

        ApplySmartBorderColors();
        ArrangeSmartVisuals(_smartHost.ActualWidth, _smartHost.ActualHeight);
        ElementCompositionPreview.SetElementChildVisual(_smartHost, _smartVisual);
    }

    private static CompositionSpriteShape AddStroke(Compositor compositor, ShapeVisual visual, CompositionGeometry geometry, CompositionBrush brush, float width)
    {
        var shape = compositor.CreateSpriteShape(geometry);
        shape.StrokeBrush = brush;
        shape.StrokeThickness = width;
        shape.StrokeStartCap = shape.StrokeEndCap = CompositionStrokeCap.Round;
        visual.Shapes.Add(shape);
        return shape;
    }

    private void OnSmartHostSizeChanged(object sender, SizeChangedEventArgs e) => ArrangeSmartVisuals(e.NewSize.Width, e.NewSize.Height);

    // A shape visual clips to its size, so it is larger than the field by the width of the glow.
    private void ArrangeSmartVisuals(double width, double height)
    {
        if (_smartVisual is null || _glowVisual is null || _lightVisual is null || width <= SmartStroke || height <= SmartStroke) return;
        const float margin = 16f;
        var size = new Vector2((float)width + 2 * margin, (float)height + 2 * margin);
        _smartVisual.Offset = new Vector3(-margin, -margin, 0);
        _smartVisual.Size = _glowVisual.Size = _lightVisual.Size = size;

        foreach (var geometry in new[] { _outline, _light, _tail })
        {
            if (geometry is null) continue;
            geometry.Offset = new Vector2(margin + SmartStroke / 2);
            geometry.Size = new Vector2((float)width - SmartStroke, (float)height - SmartStroke);
            geometry.CornerRadius = new Vector2(FieldCorner - SmartStroke / 2);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(CompositionColorBrush))]
    [DynamicWindowsRuntimeCast(typeof(SolidColorBrush))]
    private void ApplySmartBorderColors()
    {
        if (_outlineBrush is null || _lightBrush is null || _tailBrush is null) return;
        var border = (SmartBorderBrush as SolidColorBrush)?.Color ?? Colors.MediumPurple;
        var light = (SmartLightBrush as SolidColorBrush)?.Color ?? Colors.White;
        _outlineBrush.Color = border;
        _lightBrush.Color = light;
        _tailBrush.Color = WithOpacity(light, 0.4f);
        for (var i = 0; i < _glowShapes.Count; i++)
            if (_glowShapes[i].StrokeBrush is CompositionColorBrush brush) brush.Color = WithOpacity(border, GlowRings[i].Opacity);
    }

    private static Color WithOpacity(Color color, float opacity) => Color.FromArgb((byte)(color.A * opacity), color.R, color.G, color.B);

    private void DrawSmartBorder()
    {
        if (_outline is null || _glowVisual is null) return;
        var compositor = _outline.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.3f, 0f), new Vector2(0.1f, 1f));

        using var draw = compositor.CreateScalarKeyFrameAnimation();
        draw.InsertKeyFrame(0f, 0f);
        draw.InsertKeyFrame(1f, 1f, easing);
        draw.Duration = TimeSpan.FromMilliseconds(700);
        _outline.StartAnimation("TrimEnd", draw);

        using var glow = compositor.CreateScalarKeyFrameAnimation();
        glow.InsertKeyFrame(0f, 0f);
        glow.InsertKeyFrame(0.6f, 1f);
        glow.InsertKeyFrame(1f, GlowOpacity);
        glow.Duration = TimeSpan.FromMilliseconds(900);
        _glowVisual.StartAnimation("Opacity", glow);
        PopSmartIcon();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void PopSmartIcon()
    {
        if (_smartPill?.Content is not FrameworkElement icon) return;
        var visual = ElementCompositionPreview.GetElementVisual(icon);
        var compositor = visual.Compositor;
        visual.CenterPoint = new Vector3((float)icon.ActualWidth / 2, (float)icon.ActualHeight / 2, 0);

        using var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, new Vector3(0.6f, 0.6f, 1f));
        scale.InsertKeyFrame(0.55f, new Vector3(1.25f, 1.25f, 1f));
        scale.InsertKeyFrame(1f, Vector3.One);
        scale.Duration = TimeSpan.FromMilliseconds(500);
        visual.StartAnimation("Scale", scale);

        using var turn = compositor.CreateScalarKeyFrameAnimation();
        turn.InsertKeyFrame(0f, -40f);
        turn.InsertKeyFrame(1f, 0f);
        turn.Duration = TimeSpan.FromMilliseconds(500);
        visual.StartAnimation("RotationAngleInDegrees", turn);
    }

    private void RunLight(bool run)
    {
        if (_light is null || _tail is null || _lightVisual is null || run == _lightRunning) return;
        _lightRunning = run;
        var compositor = _light.Compositor;

        using var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, run ? 1f : 0f);
        fade.Duration = TimeSpan.FromMilliseconds(200);
        _lightVisual.StartAnimation("Opacity", fade);

        if (!run)
        {
            _light.StopAnimation("TrimOffset");
            _tail.StopAnimation("TrimOffset");
            return;
        }

        using var lap = compositor.CreateScalarKeyFrameAnimation();
        lap.InsertKeyFrame(0f, 0f);
        lap.InsertKeyFrame(1f, 1f, compositor.CreateLinearEasingFunction());
        lap.Duration = TimeSpan.FromMilliseconds(1600);
        lap.IterationBehavior = AnimationIterationBehavior.Forever;
        _light.StartAnimation("TrimOffset", lap);
        _tail.StartAnimation("TrimOffset", lap);
    }
}
