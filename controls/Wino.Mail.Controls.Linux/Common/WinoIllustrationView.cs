using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Core.Illustrations;
using Wino.Presentation.Linux;

namespace Wino.Mail.Controls.Linux.Common;

/// <summary>
/// One shared flat duotone illustration (<see cref="WinoIllustrations"/>) drawn with Cairo, tinted with the applied
/// accent and following light, dark and high contrast live. The host sets the width; the height follows the drawing.
/// Decorative unless the host gives it an accessible name.
/// </summary>
public sealed class WinoIllustrationView : IDisposable
{
    private readonly Gtk.DrawingArea _area = Gtk.DrawingArea.New();
    private readonly Box _self;
    private readonly IDisposable[] _signals;
    private readonly WinoIllustration _illustration;

    public WinoIllustrationView(WinoIllustration illustration, int width, string? accessibleName = null)
    {
        WinoLiveObjects.Track(this);
        _illustration = illustration;
        _self = new Box(this);
        var self = _self;
        _area.SetContentWidth(width);
        _area.SetContentHeight((int)Math.Round(width * illustration.Height / illustration.Width));
        _area.SetHalign(Gtk.Align.Center);
        _area.SetValign(Gtk.Align.Center);
        _area.SetCanTarget(false);
        _area.SetFocusable(false);
        if (string.IsNullOrEmpty(accessibleName)) _area.AccessibleRole = Gtk.AccessibleRole.Presentation;
        else
        {
            _area.AccessibleRole = Gtk.AccessibleRole.Img;
            WinoA11y.Label(_area, accessibleName);
        }
        _area.SetDrawFunc((_, cr, w, h) => self.Value?.Draw(cr, w, h));

        var styles = Adw.StyleManager.GetDefault();
        _signals =
        [
            GtkSignals.OnNotify(styles, "dark", () => self.Value?._area.QueueDraw()),
            GtkSignals.OnNotify(styles, "high-contrast", () => self.Value?._area.QueueDraw()),
            GtkSignals.OnNotify(styles, "accent-color-rgba", () => self.Value?._area.QueueDraw()),
        ];
        WinoAppearance.Changed.Add(this, static view => view._area.QueueDraw());
    }

    public Gtk.Widget Root => _area;

    public void Dispose()
    {
        if (_self.Value is null) return;
        _self.Value = null;
        foreach (var signal in _signals) signal.Dispose();
        WinoAppearance.Changed.Remove(this);
    }

    private void Draw(Cairo.Context cr, int width, int height)
    {
        var illustration = _illustration;
        if (width <= 0 || height <= 0 || illustration.Width <= 0 || illustration.Height <= 0) return;
        var palette = Palette.Create(_area);
        var scale = Math.Min(width / illustration.Width, height / illustration.Height);
        cr.Save();
        cr.Translate((width - illustration.Width * scale) / 2, (height - illustration.Height * scale) / 2);
        cr.Scale(scale, scale);
        cr.Translate(-illustration.OriginX, -illustration.OriginY);
        foreach (var shape in illustration.Shapes)
        {
            if (shape.Fill is { } fill)
            {
                AddShape(cr, shape);
                palette.Set(cr, fill);
                cr.Fill();
            }
            if (shape.Stroke is { } stroke && shape.StrokeWidth > 0)
            {
                AddShape(cr, shape);
                palette.Set(cr, stroke);
                cr.LineWidth = shape.StrokeWidth;
                cr.LineCap = shape.RoundStroke ? Cairo.LineCap.Round : Cairo.LineCap.Butt;
                cr.LineJoin = shape.RoundStroke ? Cairo.LineJoin.Round : Cairo.LineJoin.Miter;
                cr.Stroke();
            }
        }
        cr.Restore();
    }

    private static void AddShape(Cairo.Context cr, WinoIllustrationShape shape)
    {
        cr.NewPath();
        switch (shape.Kind)
        {
            case WinoIllustrationShapeKind.Rectangle:
                AddRoundedRectangle(cr, shape.X, shape.Y, shape.Width, shape.Height, shape.CornerRadius);
                break;
            case WinoIllustrationShapeKind.Ellipse:
                cr.Save();
                cr.Translate(shape.X + shape.Width / 2, shape.Y + shape.Height / 2);
                cr.Scale(shape.Width / 2, shape.Height / 2);
                cr.Arc(0, 0, 1, 0, 2 * Math.PI);
                cr.Restore();
                cr.ClosePath();
                break;
            case WinoIllustrationShapeKind.Path:
                foreach (var segment in shape.Segments)
                {
                    switch (segment.Kind)
                    {
                        case WinoPathSegmentKind.Move: cr.MoveTo(segment.X, segment.Y); break;
                        case WinoPathSegmentKind.Line: cr.LineTo(segment.X, segment.Y); break;
                        case WinoPathSegmentKind.Cubic: cr.CurveTo(segment.X1, segment.Y1, segment.X2, segment.Y2, segment.X, segment.Y); break;
                        case WinoPathSegmentKind.Close: cr.ClosePath(); break;
                    }
                }
                break;
        }
    }

    private static void AddRoundedRectangle(Cairo.Context cr, double x, double y, double width, double height, double radius)
    {
        radius = Math.Min(radius, Math.Min(width, height) / 2);
        if (radius <= 0)
        {
            cr.Rectangle(x, y, width, height);
            return;
        }
        cr.NewSubPath();
        cr.Arc(x + width - radius, y + radius, radius, -Math.PI / 2, 0);
        cr.Arc(x + width - radius, y + height - radius, radius, 0, Math.PI / 2);
        cr.Arc(x + radius, y + height - radius, radius, Math.PI / 2, Math.PI);
        cr.Arc(x + radius, y + radius, radius, Math.PI, 3 * Math.PI / 2);
        cr.ClosePath();
    }

    private readonly record struct Rgba(double R, double G, double B, double A)
    {
        public static Rgba From(WinoIllustrationColor color) => new(color.R / 255.0, color.G / 255.0, color.B / 255.0, 1);
    }

    private readonly record struct Palette(Rgba Low, Rgba High, Rgba Accent, Rgba OnAccent, Rgba Warm)
    {
        // libadwaita's dim-label opacity stands in for the secondary text colour in high contrast.
        private const double SecondaryTextOpacity = 0.55;

        public static Palette Create(Gtk.Widget widget)
        {
            var styles = Adw.StyleManager.GetDefault();
            var dark = styles.GetDark();
            WinoIllustrationColor accent;
            if (WinoAppearance.Accent is { } wino) accent = new(wino.R, wino.G, wino.B);
            else
            {
                var rgba = styles.GetAccentColorRgba();
                accent = new(Channel(rgba.Red), Channel(rgba.Green), Channel(rgba.Blue));
            }
            var onAccent = ReadableTextColor.PrefersDarkText(accent.R / 255.0, accent.G / 255.0, accent.B / 255.0) ? new Rgba(0, 0, 0, 1) : new Rgba(1, 1, 1, 1);
            Rgba low, high;
            if (styles.GetHighContrast())
            {
                widget.GetColor(out var foreground);
                high = new Rgba(foreground.Red, foreground.Green, foreground.Blue, 1);
                low = high with { A = SecondaryTextOpacity };
            }
            else
            {
                low = Rgba.From(WinoIllustrationPalette.Low(accent, dark));
                high = Rgba.From(WinoIllustrationPalette.High(accent, dark));
            }
            return new Palette(low, high, Rgba.From(accent), onAccent, Rgba.From(WinoIllustrationPalette.Warm(dark)));
        }

        public void Set(Cairo.Context cr, WinoIllustrationTone tone)
        {
            var color = tone switch
            {
                WinoIllustrationTone.Low => Low,
                WinoIllustrationTone.High => High,
                WinoIllustrationTone.Accent => Accent,
                WinoIllustrationTone.OnAccent => OnAccent,
                _ => Warm,
            };
            cr.SetSourceRgba(color.R, color.G, color.B, color.A);
        }

        private static byte Channel(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
    }

    private sealed class Box(WinoIllustrationView value)
    {
        public WinoIllustrationView? Value { get; set; } = value;
    }
}
