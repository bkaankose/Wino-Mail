namespace Wino.Mail.Controls.Core.Illustrations;

public enum WinoIllustrationTone
{
    Low,
    High,
    Accent,
    OnAccent,
    Warm,
}

public enum WinoIllustrationShapeKind
{
    Rectangle,
    Ellipse,
    Path,
}

/// <summary>
/// One flat shape of an empty-state illustration, in drawing coordinates. Strokes are centred on
/// the outline as in SVG, Core Graphics and Cairo.
/// </summary>
public sealed record WinoIllustrationShape(
    WinoIllustrationShapeKind Kind,
    double X,
    double Y,
    double Width,
    double Height,
    double CornerRadius,
    string? PathData,
    WinoIllustrationTone? Fill,
    WinoIllustrationTone? Stroke,
    double StrokeWidth,
    bool RoundStroke)
{
    public static WinoIllustrationShape Rectangle(double x, double y, double width, double height, double cornerRadius, WinoIllustrationTone? fill, WinoIllustrationTone? stroke, double strokeWidth)
        => new(WinoIllustrationShapeKind.Rectangle, x, y, width, height, cornerRadius, null, fill, stroke, strokeWidth, false);

    public static WinoIllustrationShape Circle(double centerX, double centerY, double radius, WinoIllustrationTone? fill, WinoIllustrationTone? stroke, double strokeWidth)
        => new(WinoIllustrationShapeKind.Ellipse, centerX - radius, centerY - radius, radius * 2, radius * 2, 0, null, fill, stroke, strokeWidth, false);

    public static WinoIllustrationShape Path(string data, WinoIllustrationTone? fill, WinoIllustrationTone? stroke, double strokeWidth, bool roundStroke)
        => new(WinoIllustrationShapeKind.Path, 0, 0, 0, 0, 0, data, fill, stroke, strokeWidth, roundStroke);

    public WinoPathSegment[] Segments { get; } = PathData == null ? [] : WinoIllustrationPath.Parse(PathData);
}

/// <summary>
/// A flat duotone illustration. The canvas is <see cref="Width"/> by <see cref="Height"/>; a renderer
/// translates the shapes by minus <see cref="OriginX"/> and <see cref="OriginY"/> and scales the
/// canvas uniformly into its frame.
/// </summary>
public sealed record WinoIllustration(double Width, double Height, double OriginX, double OriginY, WinoIllustrationShape[] Shapes);
