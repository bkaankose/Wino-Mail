using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.Linux.Intelligence;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Shell;

/// <summary>
/// The purple Smart outline: it draws itself around the field once when Smart is selected and then stays still; a light
/// runs along it only while a question runs. The tick callback lives only during these two.
/// </summary>
public sealed partial class WinoSearchField
{
    private const double SmartStroke = 1.5;
    private const double FieldRadius = 16;
    private const double DrawMicroseconds = 700_000;
    private const double LapMicroseconds = 1_600_000;

    private readonly Gtk.DrawingArea _border = Gtk.DrawingArea.New();
    private readonly Box _self;
    private uint _borderTick;
    private long _drawStartUs;
    private long _lapStartUs;
    private double _drawn = 1;
    private double _lap;
    private bool _drawing;
    private bool _searching;

    /// <summary>A question runs: the light moves around the Smart outline.</summary>
    public bool IsSearching
    {
        get => _searching;
        set
        {
            if (_searching == value) return;
            _searching = value;
            _lapStartUs = 0;
            UpdateSmartTick();
            _border.QueueDraw();
        }
    }

    private bool AnimationsEnabled
        => !WinoStyle.IsHighContrast && (Gtk.Settings.GetForDisplay(_border.GetDisplay()) ?? Gtk.Settings.GetDefault())?.GtkEnableAnimations != false;

    private void BuildSmartBorder()
    {
        var self = _self;
        _border.SetCanTarget(false);
        _border.SetVisible(false);
        _border.SetDrawFunc((_, cr, width, height) => self.Value?.DrawBorder(cr, width, height));
        _root.AddOverlay(_border);
        var border = _border;
        _subscriptions.Add(GtkSignals.Connect<Gtk.Widget>(h => border.OnMap += h, h => border.OnMap -= h, (_, _) => self.Value?.UpdateSmartTick()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.Widget>(h => border.OnUnmap += h, h => border.OnUnmap -= h, (_, _) => self.Value?.EndSmartMotion()));
        var styles = Adw.StyleManager.GetDefault();
        _subscriptions.Add(GtkSignals.OnNotify(styles, "dark", () => self.Value?._border.QueueDraw()));
        _subscriptions.Add(GtkSignals.OnNotify(styles, "high-contrast", () => self.Value?._border.QueueDraw()));
    }

    private void RefreshSmartBorder()
    {
        var smart = _reach == SearchBarReach.Smart;
        if (_border.GetVisible() != smart) _border.SetVisible(smart);
        if (!smart) EndSmartMotion();
    }

    private void DrawSmartBorderOnce()
    {
        if (!AnimationsEnabled || !_border.GetMapped()) return;
        _drawing = true;
        _drawn = 0;
        _drawStartUs = 0;
        UpdateSmartTick();
    }

    private void EndSmartMotion()
    {
        _drawing = false;
        _drawn = 1;
        StopSmartTick();
    }

    private void UpdateSmartTick()
    {
        var runs = (_drawing || _searching) && _reach == SearchBarReach.Smart && _border.GetMapped() && AnimationsEnabled;
        if (!runs)
        {
            StopSmartTick();
            return;
        }
        if (_borderTick != 0) return;
        var self = _self;
        _borderTick = _border.AddTickCallback((_, clock) =>
        {
            if (self.Value is not { } field) return false;
            if (field.AdvanceSmartBorder(clock.GetFrameTime())) return true;
            // The id is cleared before returning false: removing a finished tick callback logs a GLib critical.
            field._borderTick = 0;
            return false;
        });
    }

    private bool AdvanceSmartBorder(long now)
    {
        if (_drawing)
        {
            if (_drawStartUs == 0) _drawStartUs = now;
            var t = Math.Clamp((now - _drawStartUs) / DrawMicroseconds, 0, 1);
            _drawn = 1 - Math.Pow(1 - t, 3);
            _drawing = t < 1;
        }
        if (_searching)
        {
            if (_lapStartUs == 0) _lapStartUs = now;
            _lap = (now - _lapStartUs) % LapMicroseconds / LapMicroseconds;
        }
        _border.QueueDraw();
        return _drawing || _searching;
    }

    private void StopSmartTick()
    {
        if (_borderTick == 0) return;
        _border.RemoveTickCallback(_borderTick);
        _borderTick = 0;
    }

    private void DrawBorder(Cairo.Context cr, int width, int height)
    {
        if (_reach != SearchBarReach.Smart || width < 12 || height < 12) return;
        var length = Outline(cr, width, height);
        cr.LineCap = Cairo.LineCap.Round;
        cr.LineWidth = SmartStroke;
        SetSource(cr, WinoStyle.SmartColor, 1);
        if (_drawn < 1) cr.SetDash([Math.Max(0.01, _drawn * length), 2 * length], 0);
        cr.Stroke();
        cr.SetDash([], 0);
        if (!_searching || _borderTick == 0) return;

        cr.LineWidth = 2;
        Light(cr, width, height, 0.24, 0.4);
        Light(cr, width, height, 0.09, 1);
    }

    /// <summary>One piece of the light. The bright piece and its longer, fainter tail end at the same point.</summary>
    private void Light(Cairo.Context cr, int width, int height, double share, double alpha)
    {
        var length = Outline(cr, width, height);
        SetSource(cr, WinoStyle.SmartLightColor, alpha);
        cr.SetDash([share * length, (1 - share) * length], (share - _lap) * length);
        cr.Stroke();
        cr.SetDash([], 0);
    }

    private static double Outline(Cairo.Context cr, int width, int height)
    {
        const double inset = SmartStroke / 2;
        const double radius = FieldRadius - inset;
        double right = width - inset, bottom = height - inset;
        cr.NewPath();
        cr.MoveTo(inset + radius, inset);
        cr.LineTo(right - radius, inset);
        cr.Arc(right - radius, inset + radius, radius, -Math.PI / 2, 0);
        cr.LineTo(right, bottom - radius);
        cr.Arc(right - radius, bottom - radius, radius, 0, Math.PI / 2);
        cr.LineTo(inset + radius, bottom);
        cr.Arc(inset + radius, bottom - radius, radius, Math.PI / 2, Math.PI);
        cr.LineTo(inset, inset + radius);
        cr.Arc(inset + radius, inset + radius, radius, Math.PI, 3 * Math.PI / 2);
        cr.ClosePath();
        return 2 * (right - inset + bottom - inset) - 8 * radius + 2 * Math.PI * radius;
    }

    private static void SetSource(Cairo.Context cr, uint color, double alpha)
    {
        var (r, g, b) = IntelligencePaint.Rgb(color);
        cr.SetSourceRgba(r, g, b, alpha);
    }
}
