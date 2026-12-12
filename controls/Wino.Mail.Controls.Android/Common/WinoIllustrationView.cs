using Android.Content;
using Android.Content.Res;
using Android.Database;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Wino.Mail.Controls.Core.Illustrations;
using Wino.Presentation.Android;
using AndroidPath = Android.Graphics.Path;
using Color = Android.Graphics.Color;

namespace Wino.Mail.Controls.Android.Common;

/// <summary>
/// Draws one of the shared flat duotone empty-state illustrations (<see cref="WinoIllustrations"/>) at a width in dp;
/// the height follows the drawing's aspect ratio, and the width never exceeds a third of the window width. The neutrals
/// are tinted with the theme accent and follow night mode, the accent and high-contrast text. Decorative unless the
/// host passes an accessibility label.
/// </summary>
public sealed class WinoIllustrationView : View
{
    private readonly WinoIllustration _illustration;
    private readonly double _width;
    private readonly AndroidPath?[] _paths;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias);
    private ContrastObserver? _contrastObserver;

    public WinoIllustrationView(Context context, WinoIllustration illustration, double width, string? accessibilityLabel = null) : base(context)
    {
        _illustration = illustration;
        _width = width;
        _paths = illustration.Shapes.Select(CreatePath).ToArray();
        _fill.SetStyle(Paint.Style.Fill);
        _stroke.SetStyle(Paint.Style.Stroke);

        if (string.IsNullOrEmpty(accessibilityLabel))
        {
            ImportantForAccessibility = ImportantForAccessibility.No;
        }
        else
        {
            ImportantForAccessibility = ImportantForAccessibility.Yes;
            ContentDescription = accessibilityLabel;
        }
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var context = this.RequireContext();
        double width = _width;
        int windowWidth = context.Resources?.Configuration?.ScreenWidthDp ?? 0;
        if (windowWidth > 0) width = Math.Min(width, windowWidth / 3.0);
        int widthPx = WinoUnits.Dp(context, width);
        int heightPx = (int)Math.Round(widthPx * _illustration.Height / _illustration.Width);
        SetMeasuredDimension(widthPx, heightPx);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        WinoColors.AccentChanged += AccentChanged;
        if (Context?.ContentResolver is { } resolver && global::Android.Provider.Settings.Secure.GetUriFor(WinoColors.HighTextContrastSetting) is { } uri)
        {
            _contrastObserver = new ContrastObserver(this);
            resolver.RegisterContentObserver(uri, false, _contrastObserver);
        }
        Invalidate();
    }

    protected override void OnDetachedFromWindow()
    {
        WinoColors.AccentChanged -= AccentChanged;
        if (_contrastObserver is not null)
        {
            Context?.ContentResolver?.UnregisterContentObserver(_contrastObserver);
            _contrastObserver.Dispose();
            _contrastObserver = null;
        }
        base.OnDetachedFromWindow();
    }

    protected override void OnConfigurationChanged(Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        RequestLayout();
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var drawing = _illustration;
        var scale = (float)Math.Min(Width / drawing.Width, Height / drawing.Height);
        if (scale <= 0 || Context is not { } context) return;

        var palette = ResolvePalette(context);
        canvas.Save();
        canvas.Translate((float)((Width - drawing.Width * scale) / 2), (float)((Height - drawing.Height * scale) / 2));
        canvas.Scale(scale, scale);
        canvas.Translate((float)-drawing.OriginX, (float)-drawing.OriginY);

        for (int i = 0; i < drawing.Shapes.Length; i++)
        {
            var shape = drawing.Shapes[i];
            if (_paths[i] is not { } path) continue;

            if (shape.Fill is { } fill)
            {
                _fill.Color = palette.Get(fill);
                canvas.DrawPath(path, _fill);
            }

            if (shape.Stroke is { } stroke && shape.StrokeWidth > 0)
            {
                _stroke.Color = palette.Get(stroke);
                _stroke.StrokeWidth = (float)shape.StrokeWidth;
                _stroke.StrokeCap = shape.RoundStroke ? Paint.Cap.Round : Paint.Cap.Butt;
                _stroke.StrokeJoin = shape.RoundStroke ? Paint.Join.Round : Paint.Join.Miter;
                canvas.DrawPath(path, _stroke);
            }
        }

        canvas.Restore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            WinoColors.AccentChanged -= AccentChanged;
            foreach (var path in _paths) path?.Dispose();
            _fill.Dispose();
            _stroke.Dispose();
        }
        base.Dispose(disposing);
    }

    private void AccentChanged(object? sender, EventArgs args) => Invalidate();

    private static Palette ResolvePalette(Context context)
    {
        bool dark = WinoColors.IsDark(context);
        var accent = WinoColors.Accent(context);
        var accentColor = new WinoIllustrationColor(accent.R, accent.G, accent.B);

        Color low, high;
        if (WinoColors.IsHighTextContrastEnabled(context))
        {
            low = WinoColors.SecondaryText(context);
            high = WinoColors.PrimaryText(context);
        }
        else
        {
            low = ToColor(WinoIllustrationPalette.Low(accentColor, dark));
            high = ToColor(WinoIllustrationPalette.High(accentColor, dark));
        }

        return new Palette(low, high, accent, WinoColors.OnAccent(context), ToColor(WinoIllustrationPalette.Warm(dark)));
    }

    private static Color ToColor(WinoIllustrationColor color) => new(color.R, color.G, color.B);

    private static AndroidPath? CreatePath(WinoIllustrationShape shape)
    {
        var path = new AndroidPath();
        var direction = AndroidPath.Direction.Cw ?? throw new InvalidOperationException("Path.Direction.CW is unavailable.");
        switch (shape.Kind)
        {
            case WinoIllustrationShapeKind.Rectangle:
                var radius = (float)Math.Min(shape.CornerRadius, Math.Min(shape.Width, shape.Height) / 2);
                path.AddRoundRect(new RectF((float)shape.X, (float)shape.Y, (float)(shape.X + shape.Width), (float)(shape.Y + shape.Height)), radius, radius, direction);
                return path;
            case WinoIllustrationShapeKind.Ellipse:
                path.AddOval(new RectF((float)shape.X, (float)shape.Y, (float)(shape.X + shape.Width), (float)(shape.Y + shape.Height)), direction);
                return path;
            case WinoIllustrationShapeKind.Path:
                foreach (var segment in shape.Segments)
                {
                    switch (segment.Kind)
                    {
                        case WinoPathSegmentKind.Move:
                            path.MoveTo((float)segment.X, (float)segment.Y);
                            break;
                        case WinoPathSegmentKind.Line:
                            path.LineTo((float)segment.X, (float)segment.Y);
                            break;
                        case WinoPathSegmentKind.Cubic:
                            path.CubicTo((float)segment.X1, (float)segment.Y1, (float)segment.X2, (float)segment.Y2, (float)segment.X, (float)segment.Y);
                            break;
                        case WinoPathSegmentKind.Close:
                            path.Close();
                            break;
                    }
                }
                return path;
            default:
                path.Dispose();
                return null;
        }
    }

    private sealed class ContrastObserver(WinoIllustrationView owner) : ContentObserver(new Handler(Looper.MainLooper ?? throw new InvalidOperationException("No main looper.")))
    {
        public override void OnChange(bool selfChange) => owner.Invalidate();
    }

    private readonly record struct Palette(Color Low, Color High, Color Accent, Color OnAccent, Color Warm)
    {
        public Color Get(WinoIllustrationTone tone) => tone switch
        {
            WinoIllustrationTone.Low => Low,
            WinoIllustrationTone.High => High,
            WinoIllustrationTone.Accent => Accent,
            WinoIllustrationTone.OnAccent => OnAccent,
            _ => Warm,
        };
    }
}
