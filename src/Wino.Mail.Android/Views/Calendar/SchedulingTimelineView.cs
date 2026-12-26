using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;
using AndroidX.Core.View;
using AndroidX.Core.View.Accessibility;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.Android;
using Color = Android.Graphics.Color;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>
/// The busy times of one day for the event editor's "Find a time" section: the names stay in a fixed column and the
/// hours scroll sideways under the thumb, with the chosen time as a band over every row. A tap moves the event there;
/// TalkBack sees a seek bar whose value is the chosen time.
/// </summary>
internal sealed class SchedulingTimelineView : LinearLayout
{
    private readonly LinearLayout _names;
    private readonly HorizontalScrollView _scroll;
    private readonly TrackView _track;
    private readonly int _headerHeight;
    private readonly int _rowHeight;
    private double _lastStart = -1;

    public SchedulingTimelineView(Context context) : base(context)
    {
        Orientation = Orientation.Horizontal;
        _headerHeight = WinoTokens.Px(context, Resource.Dimension.wino_scheduling_header_height);
        _rowHeight = WinoTokens.Px(context, Resource.Dimension.wino_scheduling_row_height);
        _names = new LinearLayout(context) { Orientation = Orientation.Vertical };
        _names.SetPadding(0, _headerHeight, WinoTokens.Px(context, Resource.Dimension.wino_space_s), 0);
        AddView(_names, new LayoutParams(WinoTokens.Px(context, Resource.Dimension.wino_scheduling_name_width), ViewGroup.LayoutParams.WrapContent));
        _scroll = new HorizontalScrollView(context) { HorizontalScrollBarEnabled = true, FillViewport = true };
        _track = new TrackView(context, _headerHeight, _rowHeight);
        _scroll.AddView(_track, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        AddView(_scroll, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
    }

    public Action<double>? Moved { get => _track.Moved; set => _track.Moved = value; }

    public Action<int>? Stepped { get => _track.Stepped; set => _track.Stepped = value; }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int width = MeasureSpec.GetSize(widthMeasureSpec);
        int nameWidth = WinoTokens.Px(Context!, width >= WinoTokens.Px(Context!, Resource.Dimension.wino_calendar_editor_max_width) * 3 / 4
            ? Resource.Dimension.wino_scheduling_name_width_wide
            : Resource.Dimension.wino_scheduling_name_width);
        // Large text widens the names, up to half again, so "Everyone" and first names stay readable.
        nameWidth = (int)(nameWidth * Math.Clamp(Context!.Resources?.Configuration?.FontScale ?? 1f, 1f, 1.5f));
        if (_names.LayoutParameters is { } parameters && parameters.Width != nameWidth) parameters.Width = nameWidth;
        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
    }

    public void SetHours(List<SchedulingHour> hours) => _track.SetHours(hours);

    public void SetRows(List<SchedulingRowViewModel> rows)
    {
        _names.RemoveAllViews();
        foreach (var row in rows) _names.AddView(NameCell(row), new LayoutParams(ViewGroup.LayoutParams.MatchParent, _rowHeight));
        _track.SetRows(rows);
    }

    public void SetSelection(double start, double length, string text, bool hasConflict)
    {
        _track.SetSelection(start, length, text, hasConflict);
        if (Math.Abs(start - _lastStart) < 0.0001) return;
        _lastStart = start;
        // Keeps the chosen time in view after a suggestion, a date change or a tap near the edge.
        _scroll.Post(() =>
        {
            int trackWidth = _track.Width;
            int viewport = _scroll.Width;
            if (trackWidth <= viewport || viewport <= 0) return;
            int left = (int)(start * trackWidth);
            int right = (int)((start + length) * trackWidth);
            int scrollX = _scroll.ScrollX;
            if (left >= scrollX && right <= scrollX + viewport) return;
            _scroll.SmoothScrollTo(Math.Max(0, left - viewport / 4), 0);
        });
    }

    private View NameCell(SchedulingRowViewModel row)
    {
        var context = Context!;
        var cell = new LinearLayout(context) { Orientation = Orientation.Vertical, ContentDescription = row.AutomationName, Focusable = true };
        cell.SetGravity(GravityFlags.CenterVertical);
        var name = WinoTokens.Style(new TextView(context) { Text = row.Name, ImportantForAccessibility = ImportantForAccessibility.No }, WinoTextStyle.Body);
        name.SetSingleLine(true);
        name.Ellipsize = TextUtils.TruncateAt.End;
        cell.AddView(name);
        if (row.HasDetail)
        {
            var detail = WinoTokens.Style(new TextView(context) { Text = row.Detail, ImportantForAccessibility = ImportantForAccessibility.No }, WinoTextStyle.Caption);
            detail.SetTextColor(WinoColors.SecondaryText(context));
            detail.SetSingleLine(true);
            detail.Ellipsize = TextUtils.TruncateAt.End;
            cell.AddView(detail);
        }
        return cell;
    }

    private sealed class TrackView : View
    {
        private readonly int _headerHeight;
        private readonly int _rowHeight;
        private readonly GestureDetector _gestures;
        private readonly Paint _fill = new(PaintFlags.AntiAlias);
        private readonly Paint _stroke = new(PaintFlags.AntiAlias) { StrokeWidth = 1 };
        private readonly TextPaint _hourText = new(PaintFlags.AntiAlias);
        private readonly TextPaint _blockText = new(PaintFlags.AntiAlias);
        private readonly TextPaint _noticeText = new(PaintFlags.AntiAlias);
        private List<SchedulingHour> _hours = [];
        private List<SchedulingRowViewModel> _rows = [];
        private double _start;
        private double _length;
        private bool _hasConflict;
        private string _text = string.Empty;

        public TrackView(Context context, int headerHeight, int rowHeight) : base(context)
        {
            _headerHeight = headerHeight;
            _rowHeight = rowHeight;
            _gestures = new GestureDetector(context, new TapListener(this));
            _hourText.TextSize = WinoTokens.PxF(context, Resource.Dimension.wino_calendar_hour_label_text);
            _blockText.TextSize = WinoTokens.PxF(context, Resource.Dimension.wino_calendar_hour_label_text);
            _noticeText.TextSize = WinoTokens.PxF(context, Resource.Dimension.wino_calendar_hour_label_text);
            Focusable = true;
            Clickable = true;
            ContentDescription = Translator.SchedulingAssistant_Timeline;
            ViewCompat.SetAccessibilityDelegate(this, new SeekDelegate(this));
        }

        public Action<double>? Moved { get; set; }
        public Action<int>? Stepped { get; set; }

        public void SetHours(List<SchedulingHour> hours)
        {
            _hours = hours;
            RequestLayout();
            Invalidate();
        }

        public void SetRows(List<SchedulingRowViewModel> rows)
        {
            _rows = rows;
            RequestLayout();
            Invalidate();
        }

        public void SetSelection(double start, double length, string text, bool hasConflict)
        {
            _start = start;
            _length = length;
            _hasConflict = hasConflict;
            if (_text != text)
            {
                _text = text;
                StateDescriptionCompat(text);
                SendAccessibilityEvent(EventTypes.ViewSelected);
            }
            Invalidate();
        }

        private void StateDescriptionCompat(string text)
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R) StateDescription = text;
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            int hourWidth = WinoTokens.Px(Context!, Resource.Dimension.wino_scheduling_hour_width);
            // Hours sit at fractions of the width; the spacing of the first two gives the shown span in hours.
            double span = _hours.Count > 1 && _hours[1].Position > _hours[0].Position ? 1 / (_hours[1].Position - _hours[0].Position) : Math.Max(1, _hours.Count);
            int wanted = (int)Math.Ceiling(span * hourWidth);
            int available = MeasureSpec.GetMode(widthMeasureSpec) == MeasureSpecMode.Unspecified ? 0 : MeasureSpec.GetSize(widthMeasureSpec);
            SetMeasuredDimension(Math.Max(wanted, available), _headerHeight + _rows.Count * _rowHeight);
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e is not null) _gestures.OnTouchEvent(e);
            return true;
        }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
        {
            switch (keyCode)
            {
                case Keycode.DpadLeft: Stepped?.Invoke(LayoutDirection == global::Android.Views.LayoutDirection.Rtl ? 1 : -1); return true;
                case Keycode.DpadRight: Stepped?.Invoke(LayoutDirection == global::Android.Views.LayoutDirection.Rtl ? -1 : 1); return true;
                default: return base.OnKeyDown(keyCode, e);
            }
        }

        private void Tap(float x)
        {
            if (Width <= 0) return;
            Moved?.Invoke(x / Width);
        }

        protected override void OnDraw(Canvas canvas)
        {
            var context = Context!;
            DrawHours(canvas, context);
            for (int index = 0; index < _rows.Count; index++) DrawRow(canvas, context, index);
            DrawSelection(canvas, context);
        }

        private void DrawHours(Canvas canvas, Context context)
        {
            _hourText.Color = WinoColors.SecondaryText(context);
            _stroke.Color = WinoTokens.Color(context, Resource.Color.wino_calendar_grid_line);
            _stroke.SetStyle(Paint.Style.Fill);
            float gap = WinoTokens.PxF(context, Resource.Dimension.wino_space_s);
            float widest = _hours.Count == 0 ? 0 : _hours.Max(hour => _hourText.MeasureText(hour.Text)) + gap;
            float spacing = _hours.Count > 1 ? (float)((_hours[1].Position - _hours[0].Position) * Width) : Width;
            int step = spacing <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(widest / spacing));
            float baseline = (_headerHeight - _hourText.Descent() - _hourText.Ascent()) / 2;

            for (int index = 0; index < _hours.Count; index++)
            {
                float x = (float)Math.Round(_hours[index].Position * Width);
                canvas.DrawRect(x, _headerHeight, x + 1, Height, _stroke);
                if (index % step != 0) continue;
                float width = _hourText.MeasureText(_hours[index].Text);
                canvas.DrawText(_hours[index].Text, Math.Clamp(x - width / 2, 0, Math.Max(0, Width - width)), baseline, _hourText);
            }
        }

        private void DrawRow(Canvas canvas, Context context, int index)
        {
            var row = _rows[index];
            float top = _headerHeight + index * _rowHeight;
            canvas.DrawRect(0, top, Width, top + 1, _stroke);

            if (row.HasNoAvailability)
            {
                _noticeText.Color = WinoColors.SecondaryText(context);
                float pad = WinoTokens.PxF(context, Resource.Dimension.wino_space_s);
                DrawText(canvas, Translator.SchedulingAssistant_NoAvailability, _noticeText, new RectF(pad, top, Width - pad, top + _rowHeight));
                return;
            }

            float radius = WinoTokens.PxF(context, Resource.Dimension.wino_calendar_tile_radius);
            foreach (var block in row.Blocks)
            {
                var rect = BlockRect(context, index, block);
                if (block.IsFree)
                {
                    _fill.Color = WinoTokens.Color(context, Resource.Color.wino_scheduling_free);
                    float pill = Math.Min(rect.Height() / 2, rect.Width() / 2);
                    canvas.DrawRoundRect(rect, pill, pill, _fill);
                    continue;
                }

                var busy = WinoTokens.Color(context, Resource.Color.wino_scheduling_busy);
                _fill.Color = block.IsTentative ? WinoTokens.Color(context, Resource.Color.wino_scheduling_tentative) : busy;
                float corner = Math.Min(radius, rect.Width() / 2);
                canvas.DrawRoundRect(rect, corner, corner, _fill);
                if (block.IsTentative) DrawHatch(canvas, rect, corner, busy);
                _blockText.Color = WinoColors.PrimaryText(context);
                float inset = WinoTokens.PxF(context, Resource.Dimension.wino_calendar_tile_padding);
                DrawText(canvas, block.Title, _blockText, new RectF(rect.Left + inset, rect.Top, rect.Right - inset, rect.Bottom));
            }
        }

        private void DrawHatch(Canvas canvas, RectF rect, float corner, Color color)
        {
            var hatch = new Paint(PaintFlags.AntiAlias) { Color = color, StrokeWidth = WinoTokens.PxF(Context!, Resource.Dimension.wino_calendar_grid_stroke) * 1.5f };
            hatch.SetStyle(Paint.Style.Stroke);
            canvas.Save();
            using (var clip = new global::Android.Graphics.Path())
            {
                clip.AddRoundRect(rect, corner, corner, global::Android.Graphics.Path.Direction.Cw!);
                canvas.ClipPath(clip);
            }
            float step = WinoTokens.PxF(Context!, Resource.Dimension.wino_space_s);
            for (float x = rect.Left - rect.Height(); x < rect.Right; x += step)
                canvas.DrawLine(x, rect.Bottom, x + rect.Height(), rect.Top, hatch);
            canvas.Restore();
            canvas.DrawRoundRect(rect, corner, corner, hatch);
            hatch.Dispose();
        }

        private void DrawSelection(Canvas canvas, Context context)
        {
            if (_length <= 0 || _rows.Count == 0) return;
            var color = _hasConflict ? WinoColors.Critical(context) : WinoColors.Accent(context);
            float stroke = WinoTokens.PxF(context, Resource.Dimension.wino_scheduling_selection_stroke);
            float left = (float)(Math.Clamp(_start, 0, 1) * Width);
            float width = (float)Math.Max(stroke * 2, Math.Min(_length * Width, Width - left));
            var rect = new RectF(left + stroke / 2, _headerHeight + stroke / 2, left + width - stroke / 2, Height - stroke / 2);
            float radius = WinoTokens.PxF(context, Resource.Dimension.wino_calendar_tile_radius);
            _fill.Color = WinoColors.WithAlpha(color, 0.14);
            _fill.SetStyle(Paint.Style.Fill);
            canvas.DrawRoundRect(rect, radius, radius, _fill);
            var outline = new Paint(PaintFlags.AntiAlias) { Color = color, StrokeWidth = stroke };
            outline.SetStyle(Paint.Style.Stroke);
            canvas.DrawRoundRect(rect, radius, radius, outline);
            outline.Dispose();
        }

        private RectF BlockRect(Context context, int row, SchedulingBlock block)
        {
            float height = block.IsFree
                ? WinoTokens.PxF(context, Resource.Dimension.wino_scheduling_free_height)
                : _rowHeight - 2 * WinoTokens.PxF(context, Resource.Dimension.wino_scheduling_block_inset);
            float top = _headerHeight + row * _rowHeight + (_rowHeight - height) / 2;
            float left = (float)(block.Start * Width);
            return new RectF(left, top, left + Math.Max(2, (float)(block.Length * Width) - 1), top + height);
        }

        private static void DrawText(Canvas canvas, string text, TextPaint paint, RectF rect)
        {
            if (rect.Width() < paint.TextSize || string.IsNullOrEmpty(text)) return;
            var shown = TextUtils.EllipsizeFormatted(new Java.Lang.String(text), paint, rect.Width(), TextUtils.TruncateAt.End!)?.ToString() ?? string.Empty;
            float baseline = rect.CenterY() - (paint.Descent() + paint.Ascent()) / 2;
            canvas.DrawText(shown, rect.Left, baseline, paint);
        }

        private sealed class TapListener(TrackView owner) : GestureDetector.SimpleOnGestureListener
        {
            public override bool OnDown(MotionEvent e) => true;

            public override bool OnSingleTapUp(MotionEvent e)
            {
                owner.RequestFocus();
                owner.Tap(e.GetX());
                return true;
            }
        }

        private sealed class SeekDelegate(TrackView owner) : AccessibilityDelegateCompat
        {
            public override void OnInitializeAccessibilityNodeInfo(View host, AccessibilityNodeInfoCompat info)
            {
                base.OnInitializeAccessibilityNodeInfo(host, info);
                info.ClassName = "android.widget.SeekBar";
                info.StateDescription = owner._text;
                info.AddAction(AccessibilityNodeInfoCompat.AccessibilityActionCompat.ActionScrollForward);
                info.AddAction(AccessibilityNodeInfoCompat.AccessibilityActionCompat.ActionScrollBackward);
            }

            public override bool PerformAccessibilityAction(View host, int action, Bundle? args)
            {
                if (action == AccessibilityNodeInfoCompat.ActionScrollForward) { owner.Stepped?.Invoke(1); return true; }
                if (action == AccessibilityNodeInfoCompat.ActionScrollBackward) { owner.Stepped?.Invoke(-1); return true; }
                return base.PerformAccessibilityAction(host, action, args);
            }
        }
    }
}
