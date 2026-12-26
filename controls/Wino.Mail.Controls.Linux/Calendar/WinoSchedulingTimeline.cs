using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Calendar;

public enum SchedulingBlockKind
{
    Free,
    Busy,
    Tentative
}

/// <summary>An hour label; the position is a fraction of the shown width.</summary>
public sealed record SchedulingTimelineHour(string Text, double Position);

/// <summary>A stretch of a row; start and length are fractions of the shown width.</summary>
public sealed record SchedulingTimelineBlock(double Start, double Length, string Title, string Description, SchedulingBlockKind Kind);

/// <param name="EmptyText">Shown instead of blocks, for a person whose availability is unknown.</param>
public sealed record SchedulingTimelineRow(string Name, string Detail, string AccessibleName, string? EmptyText, IReadOnlyList<SchedulingTimelineBlock> Blocks);

/// <summary>
/// The timeline of the scheduling assistant (#1349): a name column and one self-drawn surface with a row of blocks per
/// person and the chosen time as a band over all rows. The surface is one keyboard stop that assistive technology sees
/// as a slider whose value is the chosen time.
/// </summary>
public sealed class WinoSchedulingTimeline : IDisposable
{
    private const int RowHeight = 36;
    private const int RowSpacing = 2;
    private const int HoursHeight = 18;
    private const double BlockRadius = 5;
    private const double FreeBarHeight = 8;
    private const double MinimumTitleWidth = 24;

    private readonly Gtk.Grid _root = Gtk.Grid.New();
    private readonly Gtk.Box _names = Gtk.Box.New(Gtk.Orientation.Vertical, RowSpacing);
    private readonly Gtk.DrawingArea _hoursArea = Gtk.DrawingArea.New();
    private readonly Gtk.DrawingArea _surface;
    private readonly Gtk.Label _accentProbe = ColorProbe(WinoCssClass.SchedulingChosen);
    private readonly Gtk.Label _errorProbe = ColorProbe("error");
    private readonly Gtk.Label _successProbe = ColorProbe("success");
    private readonly CalendarLayoutCache _layouts;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly SurfaceRef _ref;
    private IReadOnlyList<SchedulingTimelineHour> _hours = [];
    private IReadOnlyList<SchedulingTimelineRow> _rows = [];
    private double _selectionStart;
    private double _selectionLength;
    private bool _conflict;
    private bool _disposed;

    public WinoSchedulingTimeline(string accessibleName)
    {
        WinoLiveObjects.Track(this);
        _ref = new SurfaceRef { Value = this };
        // The role of a widget can only be set at construction.
        using (var role = new GObject.Value(Gtk.AccessibleRole.Slider))
            _surface = (Gtk.DrawingArea)Gtk.DrawingArea.NewWithProperties([new GObject.ConstructArgument("accessible-role", role)]);
        _layouts = new CalendarLayoutCache(_surface);
        WinoA11y.Label(_surface, accessibleName);

        _hoursArea.SetContentHeight(HoursHeight);
        _hoursArea.SetHexpand(true);
        _hoursArea.SetCanTarget(false);
        _surface.SetHexpand(true);
        _surface.SetHasTooltip(true);
        // GTK paints no outline on the drawing area itself.
        var frame = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        frame.AddCssClass(WinoCssClass.SchedulingTimeline);
        frame.Append(_surface);
        _names.SetHomogeneous(true);
        // The labels expand inside the column; the column itself keeps its width.
        _names.SetHexpand(false);
        _root.SetRowSpacing(2);
        _root.Attach(_hoursArea, 1, 0, 1, 1);
        _root.Attach(_names, 0, 1, 1, 1);
        _root.Attach(frame, 1, 1, 1, 1);
        var probes = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        foreach (var probe in (Gtk.Label[])[_accentProbe, _errorProbe, _successProbe]) probes.Append(probe);
        probes.SetVisible(false);
        _root.Attach(probes, 0, 0, 1, 1);

        var self = _ref;
        _hoursArea.SetDrawFunc((_, cr, width, _) => self.Value?.DrawHours(cr, width));
        _surface.SetDrawFunc((_, cr, width, height) => self.Value?.Draw(cr, width, height));

        var click = Gtk.GestureClick.New();
        click.SetButton(1);
        _surface.AddController(click);
        // On release, so a touch drag that scrolls the form does not move the event.
        _subscriptions.Add(GtkSignals.Connect<Gtk.GestureClick, Gtk.GestureClick.ReleasedSignalArgs>(h => click.OnReleased += h, h => click.OnReleased -= h, (_, args) => Click(args.X)));

        var keys = Gtk.EventControllerKey.New();
        _surface.AddController(keys);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h,
            (_, args) => HandleKey(args.Keyval, args.State), false));

        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.Widget, Gtk.Widget.QueryTooltipSignalArgs, bool>(h => _surface.OnQueryTooltip += h, h => _surface.OnQueryTooltip -= h,
            (_, args) =>
            {
                if (args.KeyboardMode || BlockAt(args.X, args.Y) is not { } block) return false;
                args.Tooltip.SetText(block.Description);
                return true;
            }, false));

        var styles = Adw.StyleManager.GetDefault();
        foreach (var property in (string[])["dark", "accent-color-rgba", "high-contrast"])
            _subscriptions.Add(GtkSignals.OnNotify(styles, property, QueueDraw));
        WinoAppearance.Changed.Add(this, static timeline => timeline.QueueDraw());
        _subscriptions.Add(new ActionDisposable(() => WinoAppearance.Changed.Remove(this)));
    }

    public Gtk.Widget Root => _root;

    /// <summary>A click, as a fraction of the shown width.</summary>
    public event Action<double>? PositionInvoked;

    /// <summary>Left (-1) or Right (1) was pressed.</summary>
    public event Action<int>? StepInvoked;

    /// <summary>Whether the chosen time can be moved; the surface takes the focus only then.</summary>
    public bool CanMove
    {
        get => _surface.GetFocusable();
        set => _surface.SetFocusable(value);
    }

    public int NameColumnWidth
    {
        set => _names.SetSizeRequest(value, -1);
    }

    public void SetHours(IReadOnlyList<SchedulingTimelineHour> hours)
    {
        _hours = hours;
        QueueDraw();
    }

    public void SetRows(IReadOnlyList<SchedulingTimelineRow> rows)
    {
        _rows = rows;
        while (_names.GetFirstChild() is { } child) _names.Remove(child);
        foreach (var row in rows) _names.Append(NameCell(row));
        QueueDraw();
    }

    public void SetSelection(double start, double length, string text, bool conflict)
    {
        _selectionStart = start;
        _selectionLength = length;
        _conflict = conflict;
        WinoA11y.ValueText(_surface, text);
        QueueDraw();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ref.Value = null;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _layouts.Dispose();
        PositionInvoked = null;
        StepInvoked = null;
    }

    private static Gtk.Label ColorProbe(string cssClass)
    {
        var probe = Gtk.Label.New(null);
        probe.AddCssClass(cssClass);
        return probe;
    }

    private static Gtk.Widget NameCell(SchedulingTimelineRow row)
    {
        var cell = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        cell.AccessibleRole = Gtk.AccessibleRole.Group;
        cell.SetSizeRequest(-1, RowHeight);
        cell.SetTooltipText(row.Name);
        WinoA11y.Label(cell, row.AccessibleName);
        var name = Line(row.Name, null);
        name.SetVexpand(true);
        cell.Append(name);
        if (row.Detail.Length > 0)
        {
            name.SetValign(Gtk.Align.End);
            var detail = Line(row.Detail, "dim-label");
            detail.SetVexpand(true);
            detail.SetValign(Gtk.Align.Start);
            cell.Append(detail);
        }
        return cell;

        static Gtk.Label Line(string text, string? extraClass)
        {
            var label = Gtk.Label.New(text);
            label.SetXalign(0);
            label.SetEllipsize(Pango.EllipsizeMode.End);
            // The column's width decides, not the longest address.
            label.SetMaxWidthChars(1);
            label.SetHexpand(true);
            label.AddCssClass(extraClass is null ? WinoCssClass.SchedulingName : "caption");
            if (extraClass is not null) label.AddCssClass(extraClass);
            return label;
        }
    }

    private void QueueDraw()
    {
        if (_disposed) return;
        _hoursArea.QueueDraw();
        _surface.QueueDraw();
    }

    private bool IsRightToLeft => _surface.GetDirection() == Gtk.TextDirection.Rtl;

    private void Click(double x)
    {
        if (!CanMove || _surface.GetWidth() <= 0) return;
        _surface.GrabFocus();
        var position = Math.Clamp(x / _surface.GetWidth(), 0, 1);
        PositionInvoked?.Invoke(IsRightToLeft ? 1 - position : position);
    }

    private bool HandleKey(uint keyval, Gdk.ModifierType state)
    {
        if ((state & (Gdk.ModifierType.ControlMask | Gdk.ModifierType.AltMask | Gdk.ModifierType.SuperMask | Gdk.ModifierType.ShiftMask)) != 0) return false;
        var step = keyval switch
        {
            Gdk.Constants.KEY_Left or Gdk.Constants.KEY_KP_Left => -1,
            Gdk.Constants.KEY_Right or Gdk.Constants.KEY_KP_Right => 1,
            _ => 0
        };
        if (step == 0 || !CanMove) return false;
        StepInvoked?.Invoke(IsRightToLeft ? -step : step);
        return true;
    }

    private SchedulingTimelineBlock? BlockAt(double x, double y)
    {
        var width = _surface.GetWidth();
        if (width <= 0 || _rows.Count == 0) return null;
        var row = _rows[Math.Clamp((int)(y / (_surface.GetHeight() + RowSpacing) * _rows.Count), 0, _rows.Count - 1)];
        // Later blocks are drawn over earlier ones.
        for (var index = row.Blocks.Count - 1; index >= 0; index--)
        {
            var (left, length) = Span(row.Blocks[index].Start, row.Blocks[index].Length, width);
            if (x >= left && x < left + length) return row.Blocks[index];
        }
        return null;
    }

    private (double Left, double Width) Span(double start, double length, double width)
    {
        var left = Math.Round((IsRightToLeft ? 1 - start - length : start) * width);
        var right = Math.Round((IsRightToLeft ? 1 - start : start + length) * width);
        return (left, Math.Max(2, right - left));
    }

    private static CalendarColor ColorOf(Gtk.Widget widget)
    {
        widget.GetColor(out var color);
        return new CalendarColor(color.Red, color.Green, color.Blue);
    }

    private void DrawHours(Cairo.Context cr, int width)
    {
        if (_hours.Count == 0) return;
        ColorOf(_hoursArea).WithAlpha(0.6).Use(cr);
        var layouts = _hours.Select(hour => _layouts.Get(hour.Text, CalendarTextStyle.HourLabel)).ToArray();
        var widest = layouts.Max(static layout => layout.Width) + 6;
        var distance = _hours.Count > 1 ? (_hours[1].Position - _hours[0].Position) * width : width;
        var step = Math.Max(1, (int)Math.Ceiling(widest / Math.Max(1, distance)));
        for (var index = 0; index < layouts.Length; index += step)
        {
            var layout = layouts[index];
            var position = _hours[index].Position * width;
            if (position + layout.Width > width) continue;
            cr.MoveTo(IsRightToLeft ? width - position - layout.Width : position, HoursHeight - layout.Height);
            PangoCairo.Functions.ShowLayout(cr, layout.Layout);
        }
    }

    private void Draw(Cairo.Context cr, int width, int height)
    {
        var palette = CalendarPalette.Create(_surface);
        palette.Line.Use(cr);
        foreach (var hour in _hours)
        {
            cr.Rectangle(Math.Min(width - 1, Math.Round((IsRightToLeft ? 1 - hour.Position : hour.Position) * width)), 0, 1, height);
            cr.Fill();
        }
        if (_rows.Count == 0) return;

        var rowHeight = (height + RowSpacing) / (double)_rows.Count - RowSpacing;
        for (var index = 0; index < _rows.Count; index++)
        {
            var top = Math.Round(index * (rowHeight + RowSpacing));
            var blocks = _rows[index].Blocks;
            for (var block = 0; block < blocks.Count; block++)
            {
                // A title ends where a later, overlapping block starts.
                var titleEnd = block + 1 < blocks.Count ? blocks[block + 1].Start : 1;
                DrawBlock(cr, blocks[block], Math.Min(titleEnd, blocks[block].Start + blocks[block].Length), width, top, rowHeight, palette);
            }
            if (_rows[index].EmptyText is { } empty) DrawText(cr, empty, 8, width - 8, top, rowHeight, palette.SecondaryText);
        }

        if (_selectionLength <= 0) return;
        var (left, length) = Span(_selectionStart, _selectionLength, width);
        var color = ColorOf(_conflict ? _errorProbe : _accentProbe);
        WinoCalendarTile.RoundedRect(cr, left + 1, 1, length - 2, height - 2, BlockRadius);
        color.WithAlpha(0.18).Use(cr);
        cr.FillPreserve();
        color.Use(cr);
        cr.LineWidth = 2;
        cr.Stroke();
    }

    private void DrawBlock(Cairo.Context cr, SchedulingTimelineBlock block, double titleEnd, int width, double top, double height, CalendarPalette palette)
    {
        var (left, length) = Span(block.Start, block.Length, width);
        if (block.Kind == SchedulingBlockKind.Free)
        {
            var bar = Math.Min(FreeBarHeight, height);
            ColorOf(_successProbe).Use(cr);
            WinoCalendarTile.RoundedRect(cr, left + 1, Math.Round(top + (height - bar) / 2), Math.Max(1, length - 2), bar, bar / 2);
            cr.Fill();
            return;
        }

        // The fills are translucent, so what is below (an overlapping event, the hour lines) is cleared first; otherwise
        // two overlapping events add up to a darker block.
        cr.Save();
        cr.Operator = Cairo.Operator.Clear;
        WinoCalendarTile.RoundedRect(cr, left, top + 2, length, height - 4, BlockRadius + 1);
        cr.Fill();
        cr.Restore();

        cr.Save();
        WinoCalendarTile.RoundedRect(cr, left + 1, top + 3, Math.Max(1, length - 2), height - 6, BlockRadius);
        cr.ClipPreserve();
        if (block.Kind == SchedulingBlockKind.Tentative || palette.HighContrast)
        {
            if (block.Kind == SchedulingBlockKind.Tentative)
            {
                palette.Text.WithAlpha(0.05).Use(cr);
                cr.FillPreserve();
            }
            palette.Text.WithAlpha(palette.HighContrast ? 1 : 0.45).Use(cr);
            cr.LineWidth = 2;
            cr.Stroke();
        }
        if (block.Kind == SchedulingBlockKind.Tentative)
        {
            palette.Text.WithAlpha(0.13).Use(cr);
            cr.LineWidth = 1.5;
            for (var x = left - height; x < left + length; x += 7)
            {
                cr.MoveTo(x, top + height);
                cr.LineTo(x + height, top);
            }
            cr.Stroke();
        }
        else if (!palette.HighContrast)
        {
            palette.Text.WithAlpha(palette.IsDark ? 0.22 : 0.17).Use(cr);
            cr.Paint();
        }
        var (titleLeft, titleWidth) = Span(block.Start, titleEnd - block.Start, width);
        DrawText(cr, block.Title, titleLeft + 7, titleLeft + titleWidth - 5, top, height, palette.Text);
        cr.Restore();
    }

    private void DrawText(Cairo.Context cr, string text, double left, double right, double top, double height, CalendarColor color)
    {
        if (right - left < MinimumTitleWidth) return;
        var layout = _layouts.Get(text, CalendarTextStyle.TileTitleMonth, (int)(right - left));
        color.Use(cr);
        cr.MoveTo(IsRightToLeft ? right - layout.Width : left, Math.Round(top + (height - layout.Height) / 2));
        PangoCairo.Functions.ShowLayout(cr, layout.Layout);
    }

#if DEBUG
    public void DebugClick(double position) => Click(position * _surface.GetWidth());

    public bool DebugKey(uint keyval) => HandleKey(keyval, 0);

    public string Describe()
        => $"hours={_hours.Count} rows=[{string.Join(" | ", _rows.Select(static row => row.AccessibleName))}] selection={_selectionStart:0.###}+{_selectionLength:0.###} conflict={_conflict} canMove={CanMove} focus={_surface.HasFocus} flags={_surface.GetStateFlags()} surface={_surface.GetWidth()}x{_surface.GetHeight()}";
#endif

    private sealed class SurfaceRef
    {
        public WinoSchedulingTimeline? Value;
    }
}
