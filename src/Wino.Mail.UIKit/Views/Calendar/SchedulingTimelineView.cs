using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Calendar;

/// <summary>
/// The busy times of one day (Mac SchedulingTimelineView): a name column that stays put and one track per person or
/// calendar that scrolls sideways, with the chosen time as a band over all tracks. A tap moves the event there.
/// The hours get a fixed width so a phone scrolls the day instead of squeezing it; VoiceOver sees an adjustable element.
/// </summary>
internal sealed class SchedulingTimelineView : UIView
{
    private const double HeaderHeight = 24;
    private const double RowHeight = 48;
    private const double NameWidth = 132;
    private const double NarrowNameWidth = 104;
    private const double NarrowBelowWidth = 440;
    private const double HourWidth = 64;

    private readonly UIScrollView _scroll = new() { ShowsHorizontalScrollIndicator = true, ShowsVerticalScrollIndicator = false, AlwaysBounceHorizontal = true, DirectionalLockEnabled = true };
    private readonly TrackView _track = new();
    private readonly UIView _names = new() { ClipsToBounds = true };
    private readonly UIView _divider = new() { BackgroundColor = WinoStyle.Separator };
    private readonly List<UIView> _nameCells = [];
    private readonly NSLayoutConstraint _height;
    private bool _revealPending;

    public SchedulingTimelineView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        _scroll.AddSubview(_track);
        AddSubview(_scroll);
        AddSubview(_names);
        AddSubview(_divider);
        _height = HeightAnchor.ConstraintEqualTo((nfloat)HeaderHeight);
        _height.Active = true;
        _track.Tapped = x => Moved?.Invoke(_track.Bounds.Width <= 0 ? 0 : x / _track.Bounds.Width);
        _track.Stepped = steps => Stepped?.Invoke(steps);
        _scroll.Scrolled += (_, _) => _track.VisibleLeft = _scroll.ContentOffset.X;
    }

    /// <summary>A tap, as a fraction of the shown hours.</summary>
    public Action<double>? Moved { get; set; }

    /// <summary>A VoiceOver increment or decrement.</summary>
    public Action<int>? Stepped { get; set; }

    internal UIScrollView Scroll => _scroll;

    public void SetHours(List<SchedulingHour> hours)
    {
        _track.Hours = hours;
        SetNeedsLayout();
        _track.SetNeedsDisplay();
    }

    public void SetRows(List<SchedulingRowViewModel> rows)
    {
        foreach (var cell in _nameCells) cell.RemoveFromSuperview();
        _nameCells.Clear();
        foreach (var row in rows)
        {
            var cell = NameCell(row);
            _nameCells.Add(cell);
            _names.AddSubview(cell);
        }
        _track.Rows = rows;
        _track.SetNeedsDisplay();
        _height.Constant = (nfloat)(rows.Count == 0 ? 0 : HeaderHeight + rows.Count * RowHeight);
        Hidden = rows.Count == 0;
        _revealPending = true;
        SetNeedsLayout();
    }

    public void SetSelection(double start, double length, string text, bool hasConflict)
    {
        bool moved = _track.SetSelection(start, length, text, hasConflict);
        if (moved) RevealSelection(animated: Window is not null && !UIAccessibility.IsReduceMotionEnabled);
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        var bounds = Bounds;
        double nameWidth = bounds.Width < NarrowBelowWidth ? NarrowNameWidth : NameWidth;
        _names.Frame = new CGRect(0, 0, nameWidth, bounds.Height);
        _divider.Frame = new CGRect(nameWidth, HeaderHeight, 1 / UIScreen.MainScreen.Scale, Math.Max(0, bounds.Height - HeaderHeight));
        for (int index = 0; index < _nameCells.Count; index++)
            _nameCells[index].Frame = new CGRect(0, HeaderHeight + index * RowHeight, nameWidth - 8, RowHeight);

        var scrollFrame = new CGRect(nameWidth, 0, Math.Max(0, bounds.Width - nameWidth), bounds.Height);
        if (_scroll.Frame != scrollFrame) _scroll.Frame = scrollFrame;
        double hours = Math.Max(1, _track.Hours.Count - 1);
        double width = Math.Max(scrollFrame.Width, hours * HourWidth + 16);
        var trackFrame = new CGRect(0, 0, width, bounds.Height);
        if (_track.Frame != trackFrame)
        {
            _track.Frame = trackFrame;
            _track.SetNeedsDisplay();
            _revealPending = true;
        }
        _scroll.ContentSize = trackFrame.Size;
        if (_revealPending && scrollFrame.Width > 0)
        {
            _revealPending = false;
            RevealSelection(animated: false);
        }
    }

    /// <summary>Scrolls the chosen time into view, with some of the hour before it, when it is off screen.</summary>
    private void RevealSelection(bool animated)
    {
        var band = _track.SelectionRect;
        if (band.Width <= 0 || _scroll.Bounds.Width <= 0) return;
        var visible = new CGRect(_scroll.ContentOffset.X, 0, _scroll.Bounds.Width, 1);
        if (band.X >= visible.X && band.Right <= visible.Right) return;
        double maximum = Math.Max(0, _scroll.ContentSize.Width - _scroll.Bounds.Width);
        double x = Math.Clamp(band.X - HourWidth / 2, 0, maximum);
        _scroll.SetContentOffset(new CGPoint(x, 0), animated);
    }

    private static UIView NameCell(SchedulingRowViewModel row)
    {
        var cell = new UIView { IsAccessibilityElement = true, AccessibilityLabel = row.AutomationName, AccessibilityTraits = UIAccessibilityTrait.StaticText };
        var name = WinoStyle.Label(row.Name, WinoStyle.Subheadline);
        name.LineBreakMode = UILineBreakMode.TailTruncation;
        var text = WinoLayout.VStack(1, name);
        text.Alignment = UIStackViewAlignment.Fill;
        if (row.HasDetail)
        {
            var detail = WinoStyle.Label(row.Detail, WinoStyle.Caption, WinoStyle.SecondaryText);
            detail.LineBreakMode = UILineBreakMode.TailTruncation;
            text.AddArrangedSubview(detail);
        }
        foreach (var label in text.ArrangedSubviews)
            label.SetContentCompressionResistancePriority(1, UILayoutConstraintAxis.Horizontal);
        text.UserInteractionEnabled = false;
        cell.AddSubview(text);
        NSLayoutConstraint.ActivateConstraints(
        [
            text.LeadingAnchor.ConstraintEqualTo(cell.LeadingAnchor),
            text.TrailingAnchor.ConstraintLessThanOrEqualTo(cell.TrailingAnchor),
            text.CenterYAnchor.ConstraintEqualTo(cell.CenterYAnchor)
        ]);
        return cell;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Moved = null;
            Stepped = null;
            _track.Tapped = null;
            _track.Stepped = null;
        }
        base.Dispose(disposing);
    }

    private sealed class TrackView : UIView
    {
        private const double BlockInset = 7;
        private const double FreeHeight = 12;

        // Opaque, so two events at the same time do not add up to another grey.
        private static readonly UIColor BusyFill = WinoStyle.Dynamic(WinoStyle.Hex(0xC9CED6), WinoStyle.Hex(0x565B62));
        private static readonly UIColor TentativeFill = WinoStyle.Dynamic(WinoStyle.Hex(0xF1F3F5), WinoStyle.Hex(0x34373B));
        private static readonly UIColor FreeFill = UIColor.SystemGreen.ColorWithAlpha((nfloat)0.4);

        private double _start;
        private double _length;
        private bool _hasConflict;
        private string _text = string.Empty;

        public TrackView()
        {
            BackgroundColor = UIColor.Clear;
            ContentMode = UIViewContentMode.Redraw;
            IsAccessibilityElement = true;
            AccessibilityTraits = UIAccessibilityTrait.Adjustable;
            AccessibilityLabel = Translator.SchedulingAssistant_Timeline;
            AddGestureRecognizer(new UITapGestureRecognizer(recognizer => Tapped?.Invoke(recognizer.LocationInView(this).X)));
            WinoStyle.AccentWatchers.Add(this, static view => view.SetNeedsDisplay());
            RegisterForTraitChanges(WinoTraits.Appearance, (IUITraitEnvironment environment, UITraitCollection _) => ((UIView)environment).SetNeedsDisplay());
        }

        public List<SchedulingHour> Hours { get; set; } = [];

        /// <summary>The scrolled offset, so a row's "no availability" text stays readable.</summary>
        public double VisibleLeft
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                if (Rows.Any(row => row.HasNoAvailability)) SetNeedsDisplay();
            }
        }

        public List<SchedulingRowViewModel> Rows { get; set; } = [];
        public Action<double>? Tapped { get; set; }
        public Action<int>? Stepped { get; set; }

        public CGRect SelectionRect
        {
            get
            {
                if (_length <= 0 || Rows.Count == 0) return CGRect.Empty;
                double width = Bounds.Width;
                double left = Math.Clamp(_start, 0, 1) * width;
                double length = Math.Max(4, Math.Min(_length * width, width - left));
                return new CGRect(left + 1, HeaderHeight + 1, Math.Max(2, length - 2), Math.Max(0, Bounds.Height - HeaderHeight - 2));
            }
        }

        /// <summary>Returns true when the chosen time moved.</summary>
        public bool SetSelection(double start, double length, string text, bool hasConflict)
        {
            bool moved = start != _start || length != _length;
            _start = start;
            _length = length;
            _hasConflict = hasConflict;
            if (_text != text)
            {
                _text = text;
                AccessibilityValue = text;
            }
            SetNeedsDisplay();
            return moved;
        }

        public override void AccessibilityIncrement() => Stepped?.Invoke(1);
        public override void AccessibilityDecrement() => Stepped?.Invoke(-1);

        public override void Draw(CGRect rect)
        {
            DrawHours();
            for (int row = 0; row < Rows.Count; row++) DrawRow(row);
            DrawSelection();
        }

        private void DrawHours()
        {
            var attributes = new UIStringAttributes { Font = UIFont.MonospacedDigitSystemFontOfSize(12, UIFontWeight.Regular), ForegroundColor = WinoStyle.SecondaryText };
            var labels = Hours.Select(hour => new NSAttributedString(hour.Text, attributes)).ToList();
            double widest = labels.Count == 0 ? 0 : labels.Max(label => (double)label.Size.Width) + 8;
            double spacing = Hours.Count > 1 ? (Hours[1].Position - Hours[0].Position) * Bounds.Width : Bounds.Width;
            int step = spacing <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(widest / spacing));
            double hairline = 1 / UIScreen.MainScreen.Scale;

            for (int index = 0; index < Hours.Count; index++)
            {
                double x = Math.Round(Hours[index].Position * Bounds.Width);
                WinoStyle.Separator.SetFill();
                UIGraphics.RectFill(new CGRect(x, HeaderHeight, hairline, Math.Max(0, Bounds.Height - HeaderHeight)));
                if (index % step != 0) continue;
                double width = labels[index].Size.Width;
                labels[index].DrawString(new CGPoint(Math.Clamp(x - width / 2, 2, Math.Max(2, Bounds.Width - width - 2)), 4));
            }
        }

        private void DrawRow(int index)
        {
            var row = Rows[index];
            double top = HeaderHeight + index * RowHeight;
            WinoStyle.Separator.SetFill();
            UIGraphics.RectFill(new CGRect(0, top, Bounds.Width, 1 / UIScreen.MainScreen.Scale));

            if (row.HasNoAvailability)
            {
                DrawText(Translator.SchedulingAssistant_NoAvailability, WinoStyle.Caption, WinoStyle.SecondaryText, new CGRect(Math.Max(0, VisibleLeft) + 8, top, Math.Max(0, Superview?.Bounds.Width ?? Bounds.Width) - 16, RowHeight));
                return;
            }

            foreach (var block in row.Blocks)
            {
                var rect = BlockRect(index, block);
                double radius = Math.Min(block.IsFree ? rect.Height / 2 : 5, rect.Width / 2);
                var path = UIBezierPath.FromRoundedRect(rect, (nfloat)radius);

                if (block.IsFree)
                {
                    FreeFill.SetFill();
                    path.Fill();
                    continue;
                }

                (block.IsTentative ? TentativeFill : BusyFill).SetFill();
                path.Fill();
                if (block.IsTentative) DrawHatch(path, rect);
                DrawText(block.Title, WinoStyle.Fixed(12), WinoStyle.PrimaryText, rect.Inset(6, 0));
            }
        }

        private static void DrawHatch(UIBezierPath path, CGRect rect)
        {
            var context = UIGraphics.GetCurrentContext();
            context.SaveState();
            path.AddClip();
            BusyFill.SetStroke();
            var lines = new UIBezierPath { LineWidth = 1.5f };
            for (double x = rect.Left - rect.Height; x < rect.Right; x += 7)
            {
                lines.MoveTo(new CGPoint(x, rect.Bottom));
                lines.AddLineTo(new CGPoint(x + rect.Height, rect.Top));
            }
            lines.Stroke();
            context.RestoreState();
            BusyFill.SetStroke();
            path.LineWidth = 1;
            path.Stroke();
        }

        private void DrawSelection()
        {
            var rect = SelectionRect;
            if (rect.Width <= 0) return;
            var color = _hasConflict ? WinoStyle.Critical : WinoStyle.Accent;
            var path = UIBezierPath.FromRoundedRect(rect, 5);
            color.ColorWithAlpha((nfloat)0.14).SetFill();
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

        private static void DrawText(string text, UIFont font, UIColor color, CGRect rect)
        {
            if (rect.Width < 8 || string.IsNullOrEmpty(text)) return;
            var value = new NSAttributedString(text, new UIStringAttributes
            {
                Font = font,
                ForegroundColor = color,
                ParagraphStyle = new NSMutableParagraphStyle { LineBreakMode = UILineBreakMode.TailTruncation }
            });
            double height = font.LineHeight;
            value.DrawString(new CGRect(rect.X, rect.GetMidY() - height / 2, rect.Width, height));
        }
    }
}
