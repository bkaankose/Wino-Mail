using System.Diagnostics;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// The Windows CalendarTitleBarContent with native AppKit controls, laid out like Apple Calendar:
/// previous/next as a momentary segmented control, the visible range text at 18pt, a Today button and
/// the WinoCalendarTypeSelectorControl as a select-one segmented control (Day / Week / Month / Year), then More with Print.
/// The Week segment opens the remembered week view (Week or Work week) and carries a menu that switches between them.
/// AppKit owns pressing, keyboard focus, selection drawing and accessibility. Margin 4,0,7,8 like Windows.
/// The page wires the arrows to the calendar rail and the rest to the calendar shell commands.
/// The month rail runs vertically, so in the month and year views the arrows turn a quarter clockwise (left to
/// up, right to down) with the Windows CalendarTitleBarContent ease (260 ms, cubic-bezier 0.16, 1, 0.3, 1).
/// </summary>
internal sealed class CalendarToolbarView : NSView
{
    private const int DaySegment = 0;
    private const int WeekSegment = 1;
    private const int MonthSegment = 2;
    private const int YearSegment = 3;

    /// <summary>A quarter turn clockwise takes the left arrow to up and the right arrow to down.</summary>
    private const double MonthArrowRotationDegrees = 90;
    private const double ArrowRotationMilliseconds = 260;
    private const double ArrowFrameSeconds = 1d / 120;

    private readonly NSTextField _rangeText;
    private readonly NSTextField _weekNumberText;
    private readonly NSSegmentedControl _navigation;
    private readonly NSSegmentedControl _displayType;
    private readonly NSMenu _weekMenu;
    private readonly NSMenuItem _weekItem;
    private readonly NSMenuItem _workWeekItem;
    private readonly NSButton _more;
    private readonly NSMenu _moreMenu;
    private readonly NSMenuItem _printItem;
    private CalendarDisplayType _selectedType = CalendarDisplayType.Week;
    private CalendarDisplayType _weekViewType = CalendarDisplayType.Week;
    private readonly NSImage _previousArrow;
    private readonly NSImage _nextArrow;
    private readonly Stopwatch _arrowClock = new();
    private NSTimer? _arrowTimer;
    private double _arrowAngle;
    private double _arrowFromAngle;
    private double _arrowToAngle;
    private bool _hasSelectedType;
    private bool _hasPresentedArrows;

    public CalendarToolbarView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;

        _navigation = new NSSegmentedControl
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            TrackingMode = NSSegmentSwitchTracking.Momentary,
            SegmentCount = 2,
            ControlSize = NSControlSize.Large
        };
        _previousArrow = WinoIcons.Image(WinoIconGlyph.ArrowLeft, 12, null, Translator.Accessibility_PreviousCalendarPeriod);
        _nextArrow = WinoIcons.Image(WinoIconGlyph.ArrowRight, 12, null, Translator.Accessibility_NextCalendarPeriod);
        ApplyArrowImages();
        _navigation.SetToolTip(Translator.Accessibility_PreviousCalendarPeriod, 0);
        _navigation.SetToolTip(Translator.Accessibility_NextCalendarPeriod, 1);
        _navigation.SetWidth(40, 0);
        _navigation.SetWidth(40, 1);
        _navigation.Activated += (_, _) =>
        {
            if (_navigation.SelectedSegment == 0) PreviousRequested?.Invoke(this, EventArgs.Empty);
            else if (_navigation.SelectedSegment == 1) NextRequested?.Invoke(this, EventArgs.Empty);
        };

        _rangeText = WinoStyle.Label(string.Empty, NSFont.SystemFontOfSize(18, NSFontWeight.Semibold));
        _rangeText.SetContentCompressionResistancePriority(260, NSLayoutConstraintOrientation.Horizontal);
        _rangeText.SetContentHuggingPriorityForOrientation(751, NSLayoutConstraintOrientation.Horizontal);
        _weekNumberText = WinoStyle.Label(string.Empty, NSFont.SystemFontOfSize(18), WinoStyle.SecondaryText);
        _weekNumberText.SetContentCompressionResistancePriority(270, NSLayoutConstraintOrientation.Horizontal);
        _weekNumberText.SetContentHuggingPriorityForOrientation(751, NSLayoutConstraintOrientation.Horizontal);
        _weekNumberText.Hidden = true;

        var today = new NSButton
        {
            Title = Translator.Today,
            BezelStyle = NSBezelStyle.Push,
            ControlSize = NSControlSize.Large,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        today.Activated += (_, _) => TodayRequested?.Invoke(this, EventArgs.Empty);

        _displayType = new NSSegmentedControl
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            TrackingMode = NSSegmentSwitchTracking.SelectOne,
            SegmentCount = 4,
            ControlSize = NSControlSize.Large
        };
        _displayType.SetLabel(Translator.CalendarTypeSelector_Day, DaySegment);
        _displayType.SetLabel(Translator.CalendarTypeSelector_Month, MonthSegment);
        _displayType.SetLabel(Translator.CalendarTypeSelector_Year, YearSegment);
        WinoStyle.UseAccentSelection(_displayType);
        _displayType.Activated += (_, _) =>
        {
            if (_displayType.SelectedSegment == WeekSegment && IsWeekTypeSelected)
            {
                ShowWeekMenu();
                return;
            }
            CalendarDisplayType? type = (int)_displayType.SelectedSegment switch
            {
                DaySegment => CalendarDisplayType.Day,
                WeekSegment => DisplayedWeekType,
                MonthSegment => CalendarDisplayType.Month,
                YearSegment => CalendarDisplayType.Year,
                _ => null
            };
            if (type is { } requested) DisplayTypeRequested?.Invoke(this, requested);
        };

        _weekMenu = new NSMenu { AutoEnablesItems = false };
        _weekItem = new NSMenuItem(Translator.CalendarTypeSelector_Week, (_, _) => PickWeekViewType(CalendarDisplayType.Week));
        _workWeekItem = new NSMenuItem(Translator.CalendarTypeSelector_WorkWeek, (_, _) => PickWeekViewType(CalendarDisplayType.WorkWeek));
        _weekMenu.AddItem(_weekItem);
        _weekMenu.AddItem(_workWeekItem);
        _displayType.SetMenu(_weekMenu, WeekSegment);
        _displayType.SetShowsMenuIndicator(true, WeekSegment);

        _moreMenu = new NSMenu { AutoEnablesItems = false };
        _printItem = new NSMenuItem(Translator.MailOperation_Print, (_, _) => PrintRequested?.Invoke(this, EventArgs.Empty))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Print, 16),
            KeyEquivalent = "p",
            KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask
        };
        _moreMenu.AddItem(_printItem);
        _more = new NSButton
        {
            Image = WinoIcons.Image(WinoIconGlyph.More, 15, null, Translator.More),
            ImagePosition = NSCellImagePosition.ImageOnly,
            BezelStyle = NSBezelStyle.Push,
            ControlSize = NSControlSize.Large,
            ToolTip = Translator.More,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(_more, Translator.More);
        _more.Activated += (_, _) => _moreMenu.PopUpMenu(null, new CGPoint(0, _more.Bounds.Height + 4), _more);
        ApplyWeekType();

        _navigation.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        _displayType.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        _more.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        // Today sits beside the period arrows, as in Calendar; the view switcher keeps the trailing edge, with More
        // after it as on the Windows title bar.
        var row = WinoLayout.HStack(16, _navigation, today, _rangeText, _weekNumberText, WinoLayout.Spacer(), _displayType, _more);
        row.SetCustomSpacing(8, _displayType);
        row.SetCustomSpacing(8, _rangeText);
        row.SetCustomSpacing(8, _navigation);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.EdgeInsets = new NSEdgeInsets(0, 4, 0, 7);
        WinoLayout.Fill(row, this);
        // A centred stack keeps its vertical insets only at low priority, so the row's height comes from
        // its tallest control; the calendar page adds the gap below it.
        HeightAnchor.ConstraintEqualTo(_displayType.HeightAnchor, 1, 4).Active = true;
    }

    public event EventHandler? PreviousRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? TodayRequested;
    public event EventHandler<CalendarDisplayType>? DisplayTypeRequested;
    public event EventHandler? PrintRequested;
    public event EventHandler<CalendarDisplayType>? WeekViewTypeRequested;

    /// <summary>Print calendar in More: hidden on a head without a print presenter, disabled while the command cannot run.</summary>
    public void SetPrint(bool visible, bool enabled)
    {
        _printItem.Hidden = !visible;
        _printItem.Enabled = enabled;
        _more.Hidden = _moreMenu.Items.All(static item => item.Hidden);
    }

    /// <summary>The week view the Week segment opens: Week or WorkWeek.</summary>
    public CalendarDisplayType WeekViewType
    {
        get => _weekViewType;
        set
        {
            _weekViewType = value == CalendarDisplayType.WorkWeek ? CalendarDisplayType.WorkWeek : CalendarDisplayType.Week;
            ApplyWeekType();
        }
    }

    private bool IsWeekTypeSelected => _selectedType is CalendarDisplayType.Week or CalendarDisplayType.WorkWeek;

    private CalendarDisplayType DisplayedWeekType => IsWeekTypeSelected ? _selectedType : _weekViewType;

    private void PickWeekViewType(CalendarDisplayType type)
    {
        WeekViewType = type;
        WeekViewTypeRequested?.Invoke(this, _weekViewType);
        DisplayTypeRequested?.Invoke(this, _weekViewType);
    }

    /// <summary>
    /// A click on the Week segment while a week view shows opens its menu under the pointer; AppKit itself opens the
    /// menu only on a press and hold.
    /// </summary>
    private void ShowWeekMenu()
    {
        var x = _displayType.Window is { } window && NSApplication.SharedApplication.CurrentEvent is { } current && current.Window == window
            ? _displayType.ConvertPointFromView(current.LocationInWindow, null).X
            : _displayType.Bounds.Width / 2;
        _weekMenu.PopUpMenu(null, new CGPoint(x, _displayType.IsFlipped ? _displayType.Bounds.Height + 4 : -4), _displayType);
    }

    private void ApplyWeekType()
    {
        bool workWeek = DisplayedWeekType == CalendarDisplayType.WorkWeek;
        _displayType.SetLabel(workWeek ? Translator.CalendarTypeSelector_WorkWeek : Translator.CalendarTypeSelector_Week, WeekSegment);
        _weekItem.State = workWeek ? NSCellStateValue.Off : NSCellStateValue.On;
        _workWeekItem.State = workWeek ? NSCellStateValue.On : NSCellStateValue.Off;
    }

    public string RangeText
    {
        get => _rangeText.StringValue;
        set => _rangeText.StringValue = value ?? string.Empty;
    }

    /// <summary>"CW 49" next to the range when the Week number preference is on; empty hides it.</summary>
    public string WeekNumberText
    {
        get => _weekNumberText.StringValue;
        set
        {
            _weekNumberText.StringValue = value ?? string.Empty;
            _weekNumberText.Hidden = string.IsNullOrEmpty(value);
        }
    }

    /// <summary>The display type the page reports.</summary>
    public CalendarDisplayType SelectedType
    {
        set
        {
            _selectedType = value;
            // The Week segment returns to the week view last shown. Today on a weekend shows Week without changing the
            // saved Work Week choice, which still applies at the next launch.
            if (value is CalendarDisplayType.Week or CalendarDisplayType.WorkWeek)
                _weekViewType = value;
            _displayType.SelectedSegment = value switch
            {
                CalendarDisplayType.Day => DaySegment,
                CalendarDisplayType.Week or CalendarDisplayType.WorkWeek => WeekSegment,
                CalendarDisplayType.Month => MonthSegment,
                CalendarDisplayType.Year => YearSegment,
                _ => -1
            };
            ApplyWeekType();
            // The first presentation takes the resting pose without a turn.
            bool animate = _hasSelectedType && _hasPresentedArrows && Window is not null &&
                           !NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion;
            _hasSelectedType = true;
            RotateArrows(value is CalendarDisplayType.Month or CalendarDisplayType.Year ? MonthArrowRotationDegrees : 0, animate);
        }
    }

    public override void ViewDidMoveToWindow()
    {
        base.ViewDidMoveToWindow();
        if (Window is null)
        {
            // Leaving the window finishes a turn in flight.
            if (_arrowTimer is not null) RotateArrows(_arrowToAngle, animate: false);
            return;
        }
        _hasPresentedArrows = true;
    }

    private void RotateArrows(double angle, bool animate)
    {
        _arrowTimer?.Invalidate();
        _arrowTimer = null;
        _arrowClock.Stop();
        _arrowToAngle = angle;
        if (!animate || Math.Abs(angle - _arrowAngle) < 0.01)
        {
            _arrowAngle = angle;
            ApplyArrowImages();
            return;
        }

        _arrowFromAngle = _arrowAngle;
        _arrowClock.Restart();
        _arrowTimer = NSTimer.CreateRepeatingTimer(ArrowFrameSeconds, _ => ArrowFrame());
        NSRunLoop.Main.AddTimer(_arrowTimer, NSRunLoopMode.Common);
    }

    private void ArrowFrame()
    {
        double progress = _arrowClock.Elapsed.TotalMilliseconds / ArrowRotationMilliseconds;
        if (progress >= 1)
        {
            RotateArrows(_arrowToAngle, animate: false);
            return;
        }
        _arrowAngle = _arrowFromAngle + ((_arrowToAngle - _arrowFromAngle) * ArrowEasing.Evaluate(progress));
        ApplyArrowImages();
    }

    private void ApplyArrowImages()
    {
        _navigation.SetImage(Rotated(_previousArrow, _arrowAngle), 0);
        _navigation.SetImage(Rotated(_nextArrow, _arrowAngle), 1);
    }

    /// <summary>The arrow turned clockwise about its centre; it stays a template so the control tints it.</summary>
    private static NSImage Rotated(NSImage source, double clockwiseDegrees)
    {
        if (Math.Abs(clockwiseDegrees) < 0.01) return source;
        var size = source.Size;
        var image = NSImage.ImageWithSize(size, false, rect =>
        {
            var transform = new NSAffineTransform();
            transform.Translate((nfloat)(size.Width / 2), (nfloat)(size.Height / 2));
            // Unflipped drawing turns counter-clockwise for positive angles.
            transform.RotateByDegrees((nfloat)(-clockwiseDegrees));
            transform.Translate((nfloat)(-size.Width / 2), (nfloat)(-size.Height / 2));
            transform.Concat();
            source.Draw(rect, CGRect.Empty, NSCompositingOperation.SourceOver, 1);
            return true;
        });
        image.Template = source.Template;
        image.AccessibilityDescription = source.AccessibilityDescription;
        return image;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _arrowTimer?.Invalidate();
            _arrowTimer = null;
            WinoMenus.DisposeTree(_weekMenu);
            WinoMenus.DisposeTree(_moreMenu);
        }
        base.Dispose(disposing);
    }

    /// <summary>The CSS cubic-bezier(0.16, 1, 0.3, 1) ease-out of the Windows arrow turn.</summary>
    private static class ArrowEasing
    {
        private const double X1 = 0.16, Y1 = 1, X2 = 0.3, Y2 = 1;

        public static double Evaluate(double progress)
        {
            progress = Math.Clamp(progress, 0, 1);
            return Sample(SolveCurveX(progress), Y1, Y2);
        }

        private static double Sample(double t, double p1, double p2)
        {
            double inverse = 1 - t;
            return (3 * inverse * inverse * t * p1) + (3 * inverse * t * t * p2) + (t * t * t);
        }

        private static double SampleDerivative(double t, double p1, double p2)
        {
            double inverse = 1 - t;
            return (3 * inverse * inverse * p1) + (6 * inverse * t * (p2 - p1)) + (3 * t * t * (1 - p2));
        }

        /// <summary>The curve parameter whose x is <paramref name="x"/>: Newton steps, then bisection.</summary>
        private static double SolveCurveX(double x)
        {
            double t = x;
            for (int step = 0; step < 8; step++)
            {
                double error = Sample(t, X1, X2) - x;
                if (Math.Abs(error) < 1e-6) return t;
                double slope = SampleDerivative(t, X1, X2);
                if (Math.Abs(slope) < 1e-6) break;
                t -= error / slope;
            }
            double low = 0, high = 1;
            t = x;
            while (high - low > 1e-6)
            {
                double value = Sample(t, X1, X2);
                if (Math.Abs(value - x) < 1e-6) return t;
                if (value < x) low = t; else high = t;
                t = (low + high) / 2;
            }
            return t;
        }
    }
}
