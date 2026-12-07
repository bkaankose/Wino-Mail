namespace Wino.Mail.Controls.Linux.VoiceBubble;

/// <summary>
/// The voice bars: 12 bars beside the icon, or 40 when the transcript widens the bubble, drawn with Cairo in the
/// accent colour (the area's CSS <c>color</c>). The wide waveform mirrors the bands around its centre.
/// </summary>
internal sealed class VoiceBubbleBars
{
    private const int CompactCount = 12;
    private const int WideCount = 40;
    private const double CompactSpacing = 2.33;
    private const double WideSpacing = 3.4;
    private const double BarWidth = 3;
    private const double RestHeight = 3;
    private const double Range = 20;
    private const int ViewHeight = 24;

    private readonly Gtk.DrawingArea _area = Gtk.DrawingArea.New();
    private readonly float[] _levels = new float[WideCount];
    private readonly Box _self;
    private int _visibleCount = CompactCount;

    public VoiceBubbleBars()
    {
        _self = new Box(this);
        var self = _self;
        _area.AddCssClass("wino-voice-bubble-bars");
        _area.SetContentHeight(ViewHeight);
        _area.SetValign(Gtk.Align.Center);
        _area.SetDrawFunc((_, cr, width, height) => self.Value?.Draw(cr, height));
        ApplyWidth();
    }

    public Gtk.Widget Root => _area;

    public void SetWide(bool wide)
    {
        var count = wide ? WideCount : CompactCount;
        if (count == _visibleCount) return;
        _visibleCount = count;
        ApplyWidth();
        Reset();
    }

    public void Reset()
    {
        Array.Clear(_levels);
        _area.QueueDraw();
    }

    public void SetBands(ReadOnlySpan<float> bands)
    {
        if (bands.Length == 0) return;
        var wide = _visibleCount > CompactCount;
        var half = (_visibleCount - 1) / 2.0;
        for (var index = 0; index < _visibleCount; index++)
        {
            var position = wide ? Math.Abs(index - half) / half : index / (double)_visibleCount;
            var band = Math.Min(bands.Length - 1, (int)(position * bands.Length));
            _levels[index] = Math.Clamp(bands[band], 0f, 1f);
        }
        _area.QueueDraw();
    }

    public void Detach() => _self.Value = null;

    private void ApplyWidth()
    {
        var spacing = _visibleCount > CompactCount ? WideSpacing : CompactSpacing;
        _area.SetContentWidth((int)Math.Ceiling(_visibleCount * BarWidth + (_visibleCount - 1) * spacing + 2));
    }

    private void Draw(Cairo.Context cr, int height)
    {
        _area.GetColor(out var color);
        var spacing = _visibleCount > CompactCount ? WideSpacing : CompactSpacing;
        var middle = height / 2.0;
        for (var index = 0; index < _visibleCount; index++)
        {
            var level = _levels[index];
            var barHeight = RestHeight + level * Range;
            cr.SetSourceRgba(color.Red, color.Green, color.Blue, color.Alpha * (0.45 + 0.55 * level));
            RoundedBar(cr, 1 + index * (BarWidth + spacing), middle - barHeight / 2, BarWidth, barHeight);
            cr.Fill();
        }
    }

    internal static void RoundedBar(Cairo.Context cr, double x, double y, double width, double height)
    {
        var radius = Math.Min(width, height) / 2;
        cr.NewPath();
        cr.Arc(x + radius, y + radius, radius, Math.PI, 1.5 * Math.PI);
        cr.Arc(x + width - radius, y + radius, radius, 1.5 * Math.PI, 2 * Math.PI);
        cr.Arc(x + width - radius, y + height - radius, radius, 0, 0.5 * Math.PI);
        cr.Arc(x + radius, y + height - radius, radius, 0.5 * Math.PI, Math.PI);
        cr.ClosePath();
    }

    private sealed class Box(VoiceBubbleBars value)
    {
        public VoiceBubbleBars? Value { get; set; } = value;
    }
}

/// <summary>Three dots that rise and brighten in turn while the plan is prepared; the bubble's frame tick sets <see cref="Time"/>.</summary>
internal sealed class VoiceBubbleDots
{
    private const double DotSize = 6;
    private const double Spacing = 5;
    private const double RestOpacity = 0.45;

    private readonly Gtk.DrawingArea _area = Gtk.DrawingArea.New();
    private readonly Box _self;
    private double _time;

    public VoiceBubbleDots()
    {
        _self = new Box(this);
        var self = _self;
        _area.AddCssClass("wino-voice-bubble-bars");
        _area.SetContentWidth((int)(4 + 3 * DotSize + 2 * Spacing + 6));
        _area.SetContentHeight(24);
        _area.SetValign(Gtk.Align.Center);
        _area.SetDrawFunc((_, cr, _, height) => self.Value?.Draw(cr, height));
    }

    public Gtk.Widget Root => _area;

    /// <summary>Seconds since the dots started; negative draws them at rest.</summary>
    public double Time
    {
        get => _time;
        set
        {
            _time = value;
            _area.QueueDraw();
        }
    }

    public void Detach() => _self.Value = null;

    private void Draw(Cairo.Context cr, int height)
    {
        _area.GetColor(out var color);
        for (var index = 0; index < 3; index++)
        {
            var phase = _time < 0 ? 1 : Phase(_time - index * 0.15);
            double rise;
            double glow;
            if (phase < 0.4)
            {
                var t = Ease(phase / 0.4);
                rise = -5 * t;
                glow = RestOpacity + (1 - RestOpacity) * t;
            }
            else if (phase < 0.8)
            {
                var t = Ease((phase - 0.4) / 0.4);
                rise = -5 * (1 - t);
                glow = 1 - (1 - RestOpacity) * t;
            }
            else
            {
                rise = 0;
                glow = RestOpacity;
            }

            cr.SetSourceRgba(color.Red, color.Green, color.Blue, color.Alpha * glow);
            cr.NewPath();
            cr.Arc(4 + DotSize / 2 + index * (DotSize + Spacing), height / 2.0 + rise, DotSize / 2, 0, 2 * Math.PI);
            cr.Fill();
        }
    }

    private static double Phase(double time) => time < 0 ? 1 : time % 1;

    private static double Ease(double t) => t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;

    private sealed class Box(VoiceBubbleDots value)
    {
        public VoiceBubbleDots? Value { get; set; } = value;
    }
}
