using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// The busy times of one day: a name column and one track per person or calendar, with the chosen time as a band over
/// all tracks. The track is one keyboard stop; VoiceOver sees a slider whose value is the chosen time.
/// </summary>
internal sealed class SchedulingTimelineView : NSView
{
    private const double HeaderHeight = 22;
    private const double RowHeight = 36;
    private const double NameWidth = 128;
    private const double NarrowNameWidth = 92;
    private const double NarrowBelowWidth = 400;

    private readonly TrackView _track = new();
    private readonly List<NSView> _names = [];
    private readonly NSLayoutConstraint _height;

    public SchedulingTimelineView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        AddSubview(_track);
        _height = HeightAnchor.ConstraintEqualTo((nfloat)HeaderHeight);
        _height.Active = true;
    }

    /// <summary>A click, as a fraction of the shown hours.</summary>
    public Action<double>? Moved { get => _track.Moved; set => _track.Moved = value; }

    /// <summary>An arrow key or a VoiceOver step.</summary>
    public Action<int>? Stepped { get => _track.Stepped; set => _track.Stepped = value; }

    public override bool IsFlipped => true;

    public void SetHours(List<SchedulingHour> hours)
    {
        _track.Hours = hours;
        _track.NeedsDisplay = true;
    }

    public void SetRows(List<SchedulingRowViewModel> rows)
    {
        foreach (var name in _names) name.RemoveFromSuperview();
        _names.Clear();
        foreach (var row in rows)
        {
            var name = NameCell(row);
            _names.Add(name);
            AddSubview(name);
        }
        _track.Rows = rows;
        _track.NeedsDisplay = true;
        _height.Constant = (nfloat)(HeaderHeight + rows.Count * RowHeight);
        NeedsLayout = true;
    }

    public void SetSelection(double start, double length, string text, bool hasConflict) => _track.SetSelection(start, length, text, hasConflict);

    public override void Layout()
    {
        base.Layout();
        double nameWidth = Bounds.Width < NarrowBelowWidth ? NarrowNameWidth : NameWidth;
        for (int index = 0; index < _names.Count; index++)
            _names[index].Frame = new CGRect(0, HeaderHeight + index * RowHeight, nameWidth - 8, RowHeight);
        var frame = new CGRect(nameWidth, 0, Math.Max(0, Bounds.Width - nameWidth), Bounds.Height);
        if (_track.Frame == frame) return;
        _track.Frame = frame;
        _track.RefreshToolTips();
        _track.NeedsDisplay = true;
    }

    private static NSView NameCell(SchedulingRowViewModel row)
    {
        var cell = new NSView { ToolTip = row.Name, AccessibilityElement = true, AccessibilityRole = NSAccessibilityRoles.StaticTextRole };
        WinoAccessibility.Label(cell, row.AutomationName);
        var name = WinoStyle.Label(row.Name, WinoStyle.Body);
        name.AccessibilityElement = false;
        var text = WinoLayout.VStack(0, name);
        if (row.HasDetail)
        {
            var detail = WinoStyle.Label(row.Detail, WinoStyle.Caption, WinoStyle.SecondaryText);
            detail.AccessibilityElement = false;
            text.AddArrangedSubview(detail);
        }
        foreach (var label in text.ArrangedSubviews)
            label.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);
        cell.AddSubview(text);
        NSLayoutConstraint.ActivateConstraints(
        [
            text.LeadingAnchor.ConstraintEqualTo(cell.LeadingAnchor),
            text.TrailingAnchor.ConstraintLessThanOrEqualTo(cell.TrailingAnchor),
            text.CenterYAnchor.ConstraintEqualTo(cell.CenterYAnchor)
        ]);
        return cell;
    }

    private sealed class TrackView : NSView, INSToolTipOwner
    {
        private const double BlockInset = 5;
        private const double FreeHeight = 12;
        private const double HourGap = 6;

        // Opaque, so two events at the same time do not add up to another grey.
        private static readonly NSColor BusyFill = WinoStyle.Dynamic(WinoStyle.Hex(0xC9CED6), WinoStyle.Hex(0x565B62));
        private static readonly NSColor TentativeFill = WinoStyle.Dynamic(WinoStyle.Hex(0xF1F3F5), WinoStyle.Hex(0x34373B));
        private static readonly NSColor FreeFill = NSColor.SystemGreen.ColorWithAlphaComponent((nfloat)0.4);

        private double _start;
        private double _length;
        private bool _hasConflict;
        private string _text = string.Empty;
        private readonly List<string> _toolTips = [];

        public TrackView()
        {
            AccessibilityElement = true;
            AccessibilityRole = NSAccessibilityRoles.SliderRole;
            WinoAccessibility.Label(this, Translator.SchedulingAssistant_Timeline);
            WinoStyle.AccentWatchers.Add(this, static view => view.NeedsDisplay = true);
        }

        public List<SchedulingHour> Hours { get; set; } = [];

        public List<SchedulingRowViewModel> Rows
        {
            get;
            set
            {
                field = value;
                RefreshToolTips();
            }
        } = [];

        public Action<double>? Moved { get; set; }
        public Action<int>? Stepped { get; set; }

        public override bool IsFlipped => true;
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;
        public override bool AcceptsFirstResponder() => true;
        public override bool CanBecomeKeyView => NSApplication.SharedApplication.FullKeyboardAccessEnabled && !IsHiddenOrHasHiddenAncestor;
        public override CGRect FocusRingMaskBounds => Bounds;
        public override void DrawFocusRingMask() => NSBezierPath.FromRoundedRect(Bounds, 4, 4).Fill();

        public void SetSelection(double start, double length, string text, bool hasConflict)
        {
            _start = start;
            _length = length;
            _hasConflict = hasConflict;
            if (_text != text)
            {
                _text = text;
                AccessibilityValue = new NSString(text);
                NSAccessibility.PostNotification(this, new NSString("AXValueChanged"));
            }
            NeedsDisplay = true;
        }

        public override void MouseDown(NSEvent theEvent)
        {
            var point = ConvertPointFromView(theEvent.LocationInWindow, null);
            if (Bounds.Width <= 0) return;
            Window?.MakeFirstResponder(this);
            Moved?.Invoke(point.X / Bounds.Width);
        }

        public override void KeyDown(NSEvent theEvent)
        {
            switch (theEvent.KeyCode)
            {
                case 123: Stepped?.Invoke(-1); break;
                case 124: Stepped?.Invoke(1); break;
                default: base.KeyDown(theEvent); break;
            }
        }

        public override bool AccessibilityPerformIncrement() { Stepped?.Invoke(1); return true; }
        public override bool AccessibilityPerformDecrement() { Stepped?.Invoke(-1); return true; }

        public void RefreshToolTips()
        {
            RemoveAllToolTips();
            _toolTips.Clear();
            for (int row = 0; row < Rows.Count; row++)
                foreach (var block in Rows[row].Blocks)
                {
                    AddToolTip(BlockRect(row, block), (INSToolTipOwner)this, (IntPtr)_toolTips.Count);
                    _toolTips.Add(block.Description);
                }
        }

        [Export("view:stringForToolTip:point:userData:")]
        public string GetStringForToolTip(NSView view, nint tag, CGPoint point, IntPtr data)
            => (int)data is var index && index >= 0 && index < _toolTips.Count ? _toolTips[index] : string.Empty;

        public override void DrawRect(CGRect dirtyRect)
        {
            DrawHours();
            for (int row = 0; row < Rows.Count; row++) DrawRow(row);
            DrawSelection();
        }

        private void DrawHours()
        {
            var attributes = Attributes(NSFont.MonospacedDigitSystemFontOfSize(11, NSFontWeight.Regular), WinoStyle.SecondaryText);
            var labels = Hours.Select(hour => new NSAttributedString(hour.Text, attributes)).ToList();
            double widest = labels.Count == 0 ? 0 : labels.Max(label => (double)label.Size.Width) + HourGap;
            double spacing = Hours.Count > 1 ? (Hours[1].Position - Hours[0].Position) * Bounds.Width : Bounds.Width;
            int step = spacing <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(widest / spacing));

            for (int index = 0; index < Hours.Count; index++)
            {
                double x = Math.Round(Hours[index].Position * Bounds.Width);
                WinoStyle.Separator.SetFill();
                NSBezierPath.FillRect(new CGRect(x, HeaderHeight, 1, Math.Max(0, Bounds.Height - HeaderHeight)));
                if (index % step != 0) continue;
                double width = labels[index].Size.Width;
                labels[index].DrawAtPoint(new CGPoint(Math.Clamp(x - width / 2, 0, Math.Max(0, Bounds.Width - width)), 2));
            }
        }

        private void DrawRow(int index)
        {
            var row = Rows[index];
            double top = HeaderHeight + index * RowHeight;
            WinoStyle.Separator.SetFill();
            NSBezierPath.FillRect(new CGRect(0, top, Bounds.Width, 1));

            if (row.HasNoAvailability)
            {
                DrawText(Translator.SchedulingAssistant_NoAvailability, WinoStyle.Caption, WinoStyle.SecondaryText, new CGRect(8, top, Math.Max(0, Bounds.Width - 8), RowHeight));
                return;
            }

            foreach (var block in row.Blocks)
            {
                var rect = BlockRect(index, block);
                double radius = block.IsFree ? rect.Height / 2 : 4;
                radius = Math.Min(radius, rect.Width / 2);
                var path = NSBezierPath.FromRoundedRect(rect, (nfloat)radius, (nfloat)radius);

                if (block.IsFree)
                {
                    FreeFill.SetFill();
                    path.Fill();
                    continue;
                }

                (block.IsTentative ? TentativeFill : BusyFill).SetFill();
                path.Fill();
                if (block.IsTentative) DrawHatch(path, rect);
                DrawText(block.Title, WinoStyle.Caption, WinoStyle.PrimaryText, rect.Inset(6, 0));
            }
        }

        private static void DrawHatch(NSBezierPath path, CGRect rect)
        {
            NSGraphicsContext.GlobalSaveGraphicsState();
            path.AddClip();
            BusyFill.SetStroke();
            using var lines = new NSBezierPath { LineWidth = 1.5f };
            for (double x = rect.Left - rect.Height; x < rect.Right; x += 7)
            {
                lines.MoveTo(new CGPoint(x, rect.Bottom));
                lines.LineTo(new CGPoint(x + rect.Height, rect.Top));
            }
            lines.Stroke();
            NSGraphicsContext.GlobalRestoreGraphicsState();
            BusyFill.SetStroke();
            path.LineWidth = 1;
            path.Stroke();
        }

        private void DrawSelection()
        {
            if (_length <= 0 || Rows.Count == 0) return;
            var color = _hasConflict ? WinoStyle.Critical : WinoStyle.Accent;
            double left = Math.Clamp(_start, 0, 1) * Bounds.Width;
            double width = Math.Max(4, Math.Min(_length * Bounds.Width, Bounds.Width - left));
            var rect = new CGRect(left + 1, HeaderHeight + 1, Math.Max(2, width - 2), Bounds.Height - HeaderHeight - 2);
            var path = NSBezierPath.FromRoundedRect(rect, 4, 4);
            color.ColorWithAlphaComponent((nfloat)0.14).SetFill();
            path.Fill();
            color.SetStroke();
            path.LineWidth = 2;
            path.Stroke();
        }

        private CGRect BlockRect(int row, SchedulingBlock block)
        {
            double height = block.IsFree ? FreeHeight : RowHeight - 2 * BlockInset;
            double top = HeaderHeight + row * RowHeight + (RowHeight - height) / 2;
            return new CGRect(block.Start * Bounds.Width, top, Math.Max(2, block.Length * Bounds.Width - 1), height);
        }

        private static void DrawText(string text, NSFont font, NSColor color, CGRect rect)
        {
            if (rect.Width < 8) return;
            using var value = new NSAttributedString(text, Attributes(font, color));
            double height = value.Size.Height;
            value.DrawInRect(new CGRect(rect.X, rect.GetMidY() - height / 2, rect.Width, height));
        }

        private static NSStringAttributes Attributes(NSFont font, NSColor color)
            => new() { Font = font, ForegroundColor = color, ParagraphStyle = new NSMutableParagraphStyle { LineBreakMode = NSLineBreakMode.TruncatingTail } };

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Moved = null;
                Stepped = null;
            }
            base.Dispose(disposing);
        }
    }
}
