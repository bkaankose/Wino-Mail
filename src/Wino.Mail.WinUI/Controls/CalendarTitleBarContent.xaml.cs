using System;
using System.Numerics;
using System.Windows.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;
using Wino.Core.Domain.Enums;
using Wino.Mail.WinUI.Controls.Calendar;

namespace Wino.Mail.WinUI.Controls;

public sealed partial class CalendarTitleBarContent : UserControl
{
    /// <summary>
    /// The month rail runs vertically, so its arrows point up and down: a quarter turn clockwise
    /// takes the left arrow to up and the right arrow to down.
    /// </summary>
    private const float MonthArrowRotationDegrees = 90f;
    private static readonly TimeSpan ArrowRotationDuration = TimeSpan.FromMilliseconds(260);

    // The rail renames the title for every period it passes while it moves, so the range is announced once it
    // has been still for a moment. A command that leaves the range unchanged stops waiting after the window.
    private static readonly TimeSpan RangeAnnouncementSettleDelay = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan RangeAnnouncementWindow = TimeSpan.FromSeconds(3);

    private readonly UISettings _uiSettings = new();
    private bool _hasPresentedArrows;
    private string? _rangeBeforeToolbarCommand;
    private DateTime _rangeAnnouncementDeadlineUtc;
    private DispatcherQueueTimer? _rangeAnnouncementTimer;

    public event EventHandler? PreviousDateRequested;
    public event EventHandler? NextDateRequested;

    public CalendarTitleBarContent()
    {
        InitializeComponent();

        // A dependency property callback has no XAML form; the arrows follow the selected type.
        CalendarTypeSelector.RegisterPropertyChangedCallback(WinoCalendarTypeSelectorControl.SelectedTypeProperty, SelectedTypeChangedForArrows);
    }

    private void ControlLoaded(object sender, RoutedEventArgs e)
    {
        // The first presentation takes the resting pose without a turn.
        ApplyArrowRotation(animate: false);
        _hasPresentedArrows = true;
    }

    private void SelectedTypeChangedForArrows(DependencyObject sender, DependencyProperty dp)
        => ApplyArrowRotation(animate: _hasPresentedArrows && _uiSettings.AnimationsEnabled);

    private void ApplyArrowRotation(bool animate)
    {
        var angle = SelectedType is CalendarDisplayType.Month or CalendarDisplayType.Year ? MonthArrowRotationDegrees : 0f;

        RotateArrow(PreviousArrow, angle, animate);
        RotateArrow(NextArrow, angle, animate);
    }

    private static void RotateArrow(FrameworkElement arrow, float angle, bool animate)
    {
        var visual = ElementCompositionPreview.GetElementVisual(arrow);

        visual.CenterPoint = new Vector3((float)(arrow.ActualWidth * 0.5), (float)(arrow.ActualHeight * 0.5), 0f);
        visual.StopAnimation(nameof(visual.RotationAngleInDegrees));

        if (!animate)
        {
            visual.RotationAngleInDegrees = angle;
            return;
        }

        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
        var rotation = compositor.CreateScalarKeyFrameAnimation();

        rotation.InsertKeyFrame(1f, angle, easing);
        rotation.Duration = ArrowRotationDuration;

        visual.StartAnimation(nameof(visual.RotationAngleInDegrees), rotation);
    }

    public string VisibleDateRangeText
    {
        get => VisibleDateRangeTextBlock.Text;
        set
        {
            VisibleDateRangeTextBlock.Text = value;
            ScheduleRangeAnnouncement();
        }
    }

    public string VisibleWeekNumberText
    {
        get => VisibleWeekNumberTextBlock.Text;
        set
        {
            VisibleWeekNumberTextBlock.Text = value;
            VisibleWeekNumberTextBlock.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public ICommand? TodayClickedCommand
    {
        get => CalendarTypeSelector.TodayClickedCommand;
        set => CalendarTypeSelector.TodayClickedCommand = value;
    }

    public ICommand? PrintClickedCommand
    {
        get => CalendarTypeSelector.PrintClickedCommand;
        set => CalendarTypeSelector.PrintClickedCommand = value;
    }

    public int DisplayDayCount
    {
        get => CalendarTypeSelector.DisplayDayCount;
        set => CalendarTypeSelector.DisplayDayCount = value;
    }

    public CalendarDisplayType SelectedType
    {
        get => CalendarTypeSelector.SelectedType;
        set => CalendarTypeSelector.SelectedType = value;
    }

    public CalendarDisplayType WeekViewType
    {
        get => CalendarTypeSelector.WeekViewType;
        set => CalendarTypeSelector.WeekViewType = value;
    }

    public long RegisterWeekViewTypeChanged(DependencyPropertyChangedCallback callback)
        => CalendarTypeSelector.RegisterPropertyChangedCallback(WinoCalendarTypeSelectorControl.WeekViewTypeProperty, callback);

    public void UnregisterWeekViewTypeChanged(long token)
        => CalendarTypeSelector.UnregisterPropertyChangedCallback(WinoCalendarTypeSelectorControl.WeekViewTypeProperty, token);

    public long RegisterSelectedTypeChanged(DependencyPropertyChangedCallback callback)
        => CalendarTypeSelector.RegisterPropertyChangedCallback(WinoCalendarTypeSelectorControl.SelectedTypeProperty, callback);

    public void UnregisterSelectedTypeChanged(long token)
        => CalendarTypeSelector.UnregisterPropertyChangedCallback(WinoCalendarTypeSelectorControl.SelectedTypeProperty, token);

    private void PreviousDateClicked(object sender, RoutedEventArgs e)
    {
        ExpectRangeChangeFromToolbar();
        PreviousDateRequested?.Invoke(this, EventArgs.Empty);
    }

    private void NextDateClicked(object sender, RoutedEventArgs e)
    {
        ExpectRangeChangeFromToolbar();
        NextDateRequested?.Invoke(this, EventArgs.Empty);
    }

    private void CalendarTypeSelectorTodayRequested(object? sender, EventArgs e) => ExpectRangeChangeFromToolbar();

    private void ExpectRangeChangeFromToolbar()
    {
        _rangeBeforeToolbarCommand = VisibleDateRangeTextBlock.Text;
        _rangeAnnouncementDeadlineUtc = DateTime.UtcNow + RangeAnnouncementWindow;
    }

    private void ScheduleRangeAnnouncement()
    {
        if (_rangeBeforeToolbarCommand is null)
            return;

        if (DateTime.UtcNow > _rangeAnnouncementDeadlineUtc)
        {
            _rangeBeforeToolbarCommand = null;
            return;
        }

        if (_rangeAnnouncementTimer is null)
        {
            _rangeAnnouncementTimer = DispatcherQueue.CreateTimer();
            _rangeAnnouncementTimer.IsRepeating = false;
            _rangeAnnouncementTimer.Interval = RangeAnnouncementSettleDelay;
            _rangeAnnouncementTimer.Tick += RangeAnnouncementTimerTick;
        }

        _rangeAnnouncementTimer.Stop();
        _rangeAnnouncementTimer.Start();
    }

    private void RangeAnnouncementTimerTick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();

        var rangeBefore = _rangeBeforeToolbarCommand;
        _rangeBeforeToolbarCommand = null;

        var range = VisibleDateRangeTextBlock.Text;
        if (rangeBefore is null || string.IsNullOrEmpty(range) || range == rangeBefore)
            return;

        DateRangeAnnouncementTextBlock.Text = range;
        FrameworkElementAutomationPeer.CreatePeerForElement(DateRangeAnnouncementTextBlock)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
