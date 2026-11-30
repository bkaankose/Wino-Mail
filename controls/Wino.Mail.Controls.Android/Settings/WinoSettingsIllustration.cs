using Android.Content;
using Android.Graphics;
using Android.Views;
using Wino.Presentation.Android;
using Color = Android.Graphics.Color;

namespace Wino.Mail.Controls.Android.Settings;

/// <summary>The five settings illustrations of the mobile design (design bundle ART).</summary>
public enum WinoSettingsArt
{
    Push,
    Shield,
    Moon,
    Badge,
    Empty
}

/// <summary>
/// A settings page illustration drawn on a 240 by 120 unit canvas and centred in the view (design PageIntro): flat shapes in
/// the accent colour and the card colour, so it follows the theme and dark mode. It is decorative; the sentence beside it
/// carries the meaning.
/// </summary>
public sealed class WinoSettingsIllustration : View
{
    private readonly WinoSettingsArt _art;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias);

    public WinoSettingsIllustration(Context context, WinoSettingsArt art) : base(context)
    {
        _art = art;
        ImportantForAccessibility = ImportantForAccessibility.No;
        _fill.SetStyle(Paint.Style.Fill);
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeCap = Paint.Cap.Round;
        _stroke.StrokeJoin = Paint.Join.Round;
    }

    protected override void OnDraw(Canvas? canvas)
    {
        base.OnDraw(canvas);
        if (canvas is null) return;
        var context = this.RequireContext();
        var accent = WinoColors.Accent(context);
        var card = WinoTokens.Color(context, Resource.Color.md_group);
        float scale = Math.Min(Width / 240f, Height / 120f);
        if (scale <= 0) return;
        canvas.Translate((Width - 240f * scale) / 2f, (Height - 120f * scale) / 2f);
        canvas.Scale(scale, scale);
        switch (_art)
        {
            case WinoSettingsArt.Push: DrawPush(canvas, accent, card); break;
            case WinoSettingsArt.Shield: DrawShield(canvas, accent, card); break;
            case WinoSettingsArt.Moon: DrawMoon(canvas, accent); break;
            case WinoSettingsArt.Badge: DrawBadge(canvas, accent, card, WinoTokens.Color(context, Resource.Color.wino_settings_tile_red)); break;
            default: DrawEmpty(canvas, accent, card); break;
        }
    }

    private void Fill(Color color, float alpha)
    {
        _fill.Color = color;
        _fill.Alpha = (int)(alpha * 255);
    }

    private void Rect(Canvas canvas, float x, float y, float w, float h, float r, Color color, float alpha = 1f)
    {
        Fill(color, alpha);
        canvas.DrawRoundRect(new RectF(x, y, x + w, y + h), r, r, _fill);
    }

    private void Circle(Canvas canvas, float cx, float cy, float r, Color color, float alpha = 1f)
    {
        Fill(color, alpha);
        canvas.DrawCircle(cx, cy, r, _fill);
    }

    private void Stroke(Canvas canvas, float width, Color color, float[] lines)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = width;
        canvas.DrawLines(lines, _stroke);
    }

    private void DrawPush(Canvas canvas, Color accent, Color card)
    {
        Rect(canvas, 84, 8, 72, 112, 14, card);
        _stroke.Color = accent;
        _stroke.StrokeWidth = 2.5f;
        canvas.DrawRoundRect(new RectF(85.25f, 9.25f, 154.75f, 118.75f), 13, 13, _stroke);
        Rect(canvas, 60, 30, 120, 26, 13, accent);
        Circle(canvas, 74, 43, 6, card);
        Rect(canvas, 88, 39, 56, 8, 4, card);
        Rect(canvas, 72, 64, 96, 22, 11, accent, 0.45f);
        Rect(canvas, 82, 94, 76, 16, 8, accent, 0.2f);
    }

    private void DrawShield(Canvas canvas, Color accent, Color card)
    {
        var shield = new global::Android.Graphics.Path();
        shield.MoveTo(120, 8);
        shield.LineTo(164, 23);
        shield.LineTo(164, 55);
        shield.CubicTo(164, 83, 145, 101, 120, 109);
        shield.CubicTo(95, 101, 76, 83, 76, 55);
        shield.LineTo(76, 23);
        shield.Close();
        Fill(accent, 1f);
        canvas.DrawPath(shield, _fill);
        Stroke(canvas, 9, card, [100, 58, 114, 72, 114, 72, 142, 42]);
        Circle(canvas, 46, 40, 7, accent, 0.3f);
        Circle(canvas, 196, 34, 5, accent, 0.3f);
        Circle(canvas, 204, 84, 9, accent, 0.3f);
        Circle(canvas, 38, 88, 5, accent, 0.3f);
    }

    private void DrawMoon(Canvas canvas, Color accent)
    {
        int layer = canvas.SaveLayer(0, 0, 240, 120, null);
        Circle(canvas, 110, 76, 44, accent);
        _fill.SetXfermode(new PorterDuffXfermode(PorterDuff.Mode.Clear));
        canvas.DrawCircle(138, 52, 36, _fill);
        _fill.SetXfermode(null);
        canvas.RestoreToCount(layer);
        Rect(canvas, 150, 22, 52, 14, 7, accent, 0.3f);
        Rect(canvas, 166, 46, 36, 14, 7, accent, 0.3f);
        Circle(canvas, 46, 30, 5, accent, 0.3f);
        Circle(canvas, 60, 98, 7, accent, 0.3f);
    }

    private void DrawBadge(Canvas canvas, Color accent, Color card, Color red)
    {
        Rect(canvas, 76, 24, 84, 84, 22, accent, 0.25f);
        Rect(canvas, 96, 50, 44, 32, 6, accent);
        Stroke(canvas, 3, card, [96, 54, 118, 69, 118, 69, 140, 54]);
        Circle(canvas, 160, 28, 20, red);
        Rect(canvas, 150, 24, 20, 8, 4, card);
    }

    private void DrawEmpty(Canvas canvas, Color accent, Color card)
    {
        Rect(canvas, 70, 18, 100, 92, 12, accent, 0.18f);
        Rect(canvas, 86, 36, 68, 8, 4, accent);
        Rect(canvas, 86, 54, 50, 8, 4, accent, 0.5f);
        Rect(canvas, 86, 72, 60, 8, 4, accent, 0.5f);
        Circle(canvas, 170, 100, 18, accent);
        Stroke(canvas, 4, card, [162, 100, 178, 100, 170, 92, 170, 108]);
    }
}
