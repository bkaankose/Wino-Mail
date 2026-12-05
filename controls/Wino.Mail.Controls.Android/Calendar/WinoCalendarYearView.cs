using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using AndroidX.Core.View.Accessibility;
using AndroidX.CustomView.Widget;
using Wino.Mail.Controls.Core.Calendar;
using Wino.Presentation.Android;

namespace Wino.Mail.Controls.Android.Calendar;

/// <summary>
/// The year view (Windows CalendarYearControl; Android twin of the UIKit and AppKit <c>WinoCalendarYearView</c>): the
/// twelve months of one year as cards fitted to the view without scrolling, 3 x 4 on a portrait phone and 4 x 3 when wide
/// (shared <see cref="WinoCalendarYearGrid"/>). No events. Each card has the month name (a tap opens that month), the
/// shortest weekday names from the first day of week and the month's own dates (a tap opens that day). Today has the
/// accent fill; the current month's name is in the accent colour. Horizontal flings change the year. The text sizes
/// follow the card size, not the font scale, so the twelve months always fit. TalkBack sees each month name and date as
/// a button. Usable from XML as <c>com.winomail.controls.WinoCalendarYearView</c>.
/// </summary>
[Register("com.winomail.controls.WinoCalendarYearView")]
public sealed class WinoCalendarYearView : View
{
    private const double TitleHeight = 26;
    private const double WeekdayHeight = 16;
    private const double CardBottomInset = 4;
    private const double HeaderHeight = TitleHeight + WeekdayHeight + CardBottomInset;
    private const double SideInset = 4;
    private const double MaximumDaySize = 36;
    private const int IdsPerMonth = WinoCalendarYearGrid.CellCount + 1;

    private readonly Paint _textPaint = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    private readonly Paint _fillPaint = new(PaintFlags.AntiAlias);
    private readonly RectF[] _cards = Enumerable.Range(0, WinoCalendarYearGrid.MonthsPerYear).Select(static _ => new RectF()).ToArray();
    private readonly DateOnly?[][] _cells = new DateOnly?[WinoCalendarYearGrid.MonthsPerYear][];
    private GestureDetector? _gestures;
    private YearAccessibility? _accessibility;
    private int _year;
    private DayOfWeek _firstDayOfWeek = DayOfWeek.Monday;
    private CultureInfo _culture = CultureInfo.CurrentCulture;
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    private int _bottomInset;

    public WinoCalendarYearView(Context context) : base(context) => Initialize(context);
    public WinoCalendarYearView(Context context, IAttributeSet? attrs) : base(context, attrs) => Initialize(context);
    private WinoCalendarYearView(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    /// <summary>A date was tapped: the date, for the Day view.</summary>
    public event EventHandler<DateOnly>? DateClicked;

    /// <summary>A month name was tapped: the first day of that month, for the Month view.</summary>
    public event EventHandler<DateOnly>? MonthClicked;

    public event EventHandler? SwipedNext;
    public event EventHandler? SwipedPrevious;

    private void Initialize(Context context)
    {
        _gestures = new GestureDetector(context, new Gestures(this));
        Clickable = true;
        Focusable = true;
        for (int month = 0; month < _cells.Length; month++) _cells[month] = new DateOnly?[WinoCalendarYearGrid.CellCount];
        _accessibility = new YearAccessibility(this);
        AndroidX.Core.View.ViewCompat.SetAccessibilityDelegate(this, _accessibility);
    }

    public int Year => _year;

    /// <summary>Pixels kept clear at the bottom, for a floating button over the view.</summary>
    public int BottomInset
    {
        get => _bottomInset;
        set
        {
            if (_bottomInset == value) return;
            _bottomInset = value;
            LayoutCards();
            Invalidate();
        }
    }

    /// <summary>Shows <paramref name="year"/>; nothing is redrawn when the year, week start, culture and today are unchanged.</summary>
    public void Update(int year, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
    {
        if (year == _year && firstDayOfWeek == _firstDayOfWeek && Equals(culture, _culture) && today == _today) return;
        _year = year;
        _firstDayOfWeek = firstDayOfWeek;
        _culture = culture;
        _today = today;
        for (int month = 0; month < _cells.Length; month++)
            _cells[month] = WinoCalendarYearGrid.MonthCells(WinoCalendarYearGrid.MonthStart(year, month), firstDayOfWeek);
        ContentDescription = year.ToString(culture);
        Invalidate();
        _accessibility?.InvalidateRoot();
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        LayoutCards();
    }

    private float Dp(double value) => Context is { } context ? WinoUnits.DpF(context, value) : (float)value;

    private void LayoutCards()
    {
        float padding = Dp(12), spacing = Dp(10);
        double width = Math.Max(0, Width - padding * 2);
        double height = Math.Max(0, Height - padding * 2 - _bottomInset);
        int columns = WinoCalendarYearGrid.ChooseColumns(width, height, spacing, Dp(HeaderHeight));
        int rows = WinoCalendarYearGrid.MonthsPerYear / columns;
        float cardWidth = (float)Math.Floor(WinoCalendarYearGrid.CardSize(width, columns, spacing));
        float cardHeight = (float)Math.Floor(WinoCalendarYearGrid.CardSize(height, rows, spacing));
        bool rtl = LayoutDirection == global::Android.Views.LayoutDirection.Rtl;
        for (int month = 0; month < _cards.Length; month++)
        {
            int column = month % columns;
            if (rtl) column = columns - 1 - column;
            int row = month / columns;
            float left = padding + column * (cardWidth + spacing);
            float top = padding + row * (cardHeight + spacing);
            _cards[month].Set(left, top, left + cardWidth, top + cardHeight);
        }
    }

    /// <summary>The geometry of one card: the day cell size, the column and row pitch and the grid's top left corner.</summary>
    private (float DaySize, float ColumnPitch, float RowPitch, float GridLeft, float GridTop) CardGeometry(RectF card)
    {
        float width = card.Width(), height = card.Height();
        float gridWidth = Math.Max(0, width - Dp(SideInset) * 2);
        float columnWidth = gridWidth / WinoCalendarYearGrid.Columns;
        float rowHeight = Math.Max(0, height - Dp(HeaderHeight)) / WinoCalendarYearGrid.Rows;
        float daySize = (float)Math.Floor(Math.Min(Dp(MaximumDaySize), Math.Max(0, Math.Min(columnWidth, rowHeight) - 1)));
        float columnPitch = (float)Math.Floor(columnWidth);
        float rowPitch = (float)Math.Floor(rowHeight);
        float gridLeft = card.Left + (float)Math.Floor(Dp(SideInset) + (gridWidth - columnPitch * WinoCalendarYearGrid.Columns) / 2);
        float gridTop = card.Top + (float)Math.Floor(Dp(TitleHeight + WeekdayHeight) + (rowHeight - rowPitch) * WinoCalendarYearGrid.Rows / 2);
        return (daySize, columnPitch, rowPitch, gridLeft, gridTop);
    }

    private int CellColumn(int cell)
    {
        int column = cell % WinoCalendarYearGrid.Columns;
        return LayoutDirection == global::Android.Views.LayoutDirection.Rtl ? WinoCalendarYearGrid.Columns - 1 - column : column;
    }

    private RectF CellBounds(int month, int cell)
    {
        var card = _cards[month];
        var (daySize, columnPitch, rowPitch, gridLeft, gridTop) = CardGeometry(card);
        float x = gridLeft + CellColumn(cell) * columnPitch + (float)Math.Floor((columnPitch - daySize) / 2);
        float y = gridTop + cell / WinoCalendarYearGrid.Columns * rowPitch + (float)Math.Floor((rowPitch - daySize) / 2);
        return new RectF(x, y, x + daySize, y + daySize);
    }

    private RectF TitleBounds(int month)
    {
        var card = _cards[month];
        return new RectF(card.Left, card.Top, card.Right, card.Top + Dp(TitleHeight));
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Context is not { } context || _year == 0) return;
        var cardFill = WinoColors.SubtleFill(context);
        var primary = WinoColors.PrimaryText(context);
        var secondary = WinoColors.SecondaryText(context);
        var accent = WinoColors.Accent(context);
        var accentText = WinoColors.AccentText(context);
        var onAccent = WinoColors.OnAccent(context);
        var regular = Typeface.Create("sans-serif", TypefaceStyle.Normal);
        var medium = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        float radius = Dp(10);

        for (int month = 0; month < _cards.Length; month++)
        {
            var card = _cards[month];
            if (card.Width() <= 0 || card.Height() <= 0) continue;
            _fillPaint.Color = cardFill;
            canvas.DrawRoundRect(card, radius, radius, _fillPaint);

            var firstOfMonth = WinoCalendarYearGrid.MonthStart(_year, month);
            bool currentMonth = WinoCalendarYearGrid.IsSameMonth(_today, firstOfMonth);
            _textPaint.SetTypeface(medium);
            _textPaint.TextSize = Dp(Math.Clamp(Math.Round(card.Width() / Dp(1) / 9), 12, 17));
            _textPaint.Color = currentMonth ? accentText : primary;
            DrawCentered(canvas, Fit(WinoCalendarYearGrid.MonthTitle(firstOfMonth, _culture), card.Width() - Dp(12)), card.CenterX(), card.Top + Dp(TitleHeight) / 2 + Dp(1));

            var (daySize, columnPitch, _, gridLeft, _) = CardGeometry(card);
            float dayText = Dp(Math.Clamp(Math.Round(daySize / Dp(1) * 0.5 * 2) / 2, 9, 15));
            _textPaint.TextSize = Math.Max(Dp(8), dayText - Dp(2));
            _textPaint.Color = secondary;
            for (int column = 0; column < WinoCalendarYearGrid.Columns; column++)
            {
                int shown = LayoutDirection == global::Android.Views.LayoutDirection.Rtl ? WinoCalendarYearGrid.Columns - 1 - column : column;
                DrawCentered(canvas, WinoCalendarYearGrid.WeekdayName(column, _firstDayOfWeek, _culture),
                    gridLeft + shown * columnPitch + columnPitch / 2, card.Top + Dp(TitleHeight) + Dp(WeekdayHeight) / 2);
            }

            _textPaint.TextSize = dayText;
            var cells = _cells[month];
            for (int cell = 0; cell < cells.Length; cell++)
            {
                if (cells[cell] is not { } date) continue;
                var bounds = CellBounds(month, cell);
                bool today = date == _today;
                if (today)
                {
                    _fillPaint.Color = accent;
                    canvas.DrawCircle(bounds.CenterX(), bounds.CenterY(), bounds.Width() / 2, _fillPaint);
                }
                _textPaint.SetTypeface(today ? medium : regular);
                _textPaint.Color = today ? onAccent : primary;
                DrawCentered(canvas, WinoCalendarYearGrid.DayText(date, _culture), bounds.CenterX(), bounds.CenterY());
            }
        }
    }

    private string Fit(string text, float width)
    {
        if (width <= 0 || _textPaint.MeasureText(text) <= width) return text;
        int count = _textPaint.BreakText(text, true, width, null);
        return count <= 0 ? string.Empty : text[..count];
    }

    private void DrawCentered(Canvas canvas, string text, float x, float centerY)
    {
        var metrics = _textPaint.GetFontMetrics();
        canvas.DrawText(text, x, centerY - ((metrics?.Ascent ?? 0) + (metrics?.Descent ?? 0)) / 2, _textPaint);
    }

    /// <summary>The month name or date under a point: (month, -1) for a month name, (month, cell) for a date.</summary>
    private (int Month, int Cell)? HitTest(float x, float y)
    {
        for (int month = 0; month < _cards.Length; month++)
        {
            var card = _cards[month];
            if (!card.Contains(x, y)) continue;
            if (TitleBounds(month).Contains(x, y)) return (month, -1);
            var (_, columnPitch, rowPitch, gridLeft, gridTop) = CardGeometry(card);
            if (columnPitch <= 0 || rowPitch <= 0 || y < gridTop) return null;
            int column = (int)((x - gridLeft) / columnPitch);
            int row = (int)((y - gridTop) / rowPitch);
            if (column < 0 || column >= WinoCalendarYearGrid.Columns || row < 0 || row >= WinoCalendarYearGrid.Rows) return null;
            if (LayoutDirection == global::Android.Views.LayoutDirection.Rtl) column = WinoCalendarYearGrid.Columns - 1 - column;
            int cell = row * WinoCalendarYearGrid.Columns + column;
            return _cells[month][cell] is null ? null : (month, cell);
        }
        return null;
    }

    private bool Invoke(int month, int cell)
    {
        if (month < 0 || month >= _cards.Length || _year == 0) return false;
        if (cell < 0)
        {
            MonthClicked?.Invoke(this, WinoCalendarYearGrid.MonthStart(_year, month));
            return true;
        }
        if (cell >= WinoCalendarYearGrid.CellCount || _cells[month][cell] is not { } date) return false;
        DateClicked?.Invoke(this, date);
        return true;
    }

#if DEBUG
    /// <summary>Taps <paramref name="date"/> as a finger does; false when the year view does not show it.</summary>
    public bool DebugTapDate(DateOnly date)
        => date.Year == _year && Invoke(date.Month - 1, Array.IndexOf(_cells[date.Month - 1], date));

    /// <summary>Taps the name of <paramref name="month"/> (1 to 12).</summary>
    public bool DebugTapMonth(int month) => Invoke(month - 1, -1);
#endif

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is not null && _gestures?.OnTouchEvent(e) == true) return true;
        return base.OnTouchEvent(e);
    }

    protected override bool DispatchHoverEvent(MotionEvent? e) => e is not null && _accessibility?.DispatchHoverEvent(e) == true || base.DispatchHoverEvent(e);

    private void Tapped(float x, float y)
    {
        if (HitTest(x, y) is not { } hit) return;
        PlaySoundEffect(SoundEffects.Click);
        Invoke(hit.Month, hit.Cell);
    }

    private void Flung(float deltaX)
    {
        if (Math.Abs(deltaX) < Dp(48)) return;
        bool rtl = LayoutDirection == global::Android.Views.LayoutDirection.Rtl;
        if (deltaX < 0 ^ rtl) SwipedNext?.Invoke(this, EventArgs.Empty);
        else SwipedPrevious?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Gestures(WinoCalendarYearView owner) : GestureDetector.SimpleOnGestureListener
    {
        public override bool OnDown(MotionEvent e) => true;

        public override bool OnSingleTapUp(MotionEvent e)
        {
            owner.Tapped(e.GetX(), e.GetY());
            return true;
        }

        public override bool OnFling(MotionEvent? e1, MotionEvent e2, float velocityX, float velocityY)
        {
            if (e1 is null || Math.Abs(velocityX) < Math.Abs(velocityY)) return false;
            owner.Flung(e2.GetX() - e1.GetX());
            return true;
        }
    }

    /// <summary>TalkBack nodes: each month name and each date is a virtual button; activating it acts like a tap.</summary>
    private sealed class YearAccessibility(WinoCalendarYearView owner) : ExploreByTouchHelper(owner)
    {
        private static (int Month, int Cell) Split(int id) => (id / IdsPerMonth, id % IdsPerMonth - 1);

        protected override int GetVirtualViewAt(float x, float y)
            => owner.HitTest(x, y) is { } hit ? hit.Month * IdsPerMonth + hit.Cell + 1 : InvalidId;

        protected override void GetVisibleVirtualViews(IList<Java.Lang.Integer>? virtualViewIds)
        {
            if (virtualViewIds is null || owner._year == 0) return;
            for (int month = 0; month < owner._cells.Length; month++)
            {
                virtualViewIds.Add(Java.Lang.Integer.ValueOf(month * IdsPerMonth));
                for (int cell = 0; cell < WinoCalendarYearGrid.CellCount; cell++)
                    if (owner._cells[month][cell] is not null) virtualViewIds.Add(Java.Lang.Integer.ValueOf(month * IdsPerMonth + cell + 1));
            }
        }

        protected override void OnPopulateNodeForVirtualView(int virtualViewId, AccessibilityNodeInfoCompat node)
        {
            var (month, cell) = Split(virtualViewId);
            var bounds = new Rect();
            if (month < 0 || month >= owner._cards.Length || owner._year == 0
                || (cell >= 0 && (cell >= WinoCalendarYearGrid.CellCount || owner._cells[month][cell] is null)))
            {
                node.ContentDescription = string.Empty;
                SetBounds(node, new Rect(0, 0, 1, 1));
                return;
            }
            if (cell < 0)
            {
                node.ContentDescription = WinoCalendarYearGrid.MonthAccessibilityText(WinoCalendarYearGrid.MonthStart(owner._year, month), owner._culture);
                owner.TitleBounds(month).RoundOut(bounds);
            }
            else if (owner._cells[month][cell] is { } date)
            {
                node.ContentDescription = WinoCalendarYearGrid.DateAccessibilityText(date, owner._culture);
                node.Selected = date == owner._today;
                owner.CellBounds(month, cell).RoundOut(bounds);
            }
            node.ClassName = "android.widget.Button";
            node.Clickable = true;
            node.AddAction(AccessibilityNodeInfoCompat.ActionClick);
            if (bounds.IsEmpty) bounds.Set(0, 0, 1, 1);
            SetBounds(node, bounds);
        }

        private void SetBounds(AccessibilityNodeInfoCompat node, Rect bounds)
        {
            var origin = new int[2];
            owner.GetLocationOnScreen(origin);
            bounds.Offset(origin[0], origin[1]);
            node.SetBoundsInScreen(bounds);
        }

        protected override bool OnPerformActionForVirtualView(int virtualViewId, int action, Bundle? arguments)
        {
            if (action != AccessibilityNodeInfoCompat.ActionClick) return false;
            var (month, cell) = Split(virtualViewId);
            return owner.Invoke(month, cell);
        }
    }
}
