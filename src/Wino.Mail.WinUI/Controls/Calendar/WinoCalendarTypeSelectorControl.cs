using System;
using System.Windows.Input;
using CommunityToolkit.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.WinUI.Controls;
using WinRT;

namespace Wino.Mail.WinUI.Controls.Calendar;

public partial class WinoCalendarTypeSelectorControl : Control
{
    private const string PART_TodayButton = nameof(PART_TodayButton);
    private const string PART_DayToggle = nameof(PART_DayToggle);
    private const string PART_WeekSplitToggle = nameof(PART_WeekSplitToggle);
    private const string PART_WeekIcon = nameof(PART_WeekIcon);
    private const string PART_WeekLabel = nameof(PART_WeekLabel);
    private const string PART_MonthToggle = nameof(PART_MonthToggle);
    private const string PART_YearToggle = nameof(PART_YearToggle);
    private const string PART_MoreButton = nameof(PART_MoreButton);

    public static readonly DependencyProperty SelectedTypeProperty = DependencyProperty.Register(
        nameof(SelectedType),
        typeof(CalendarDisplayType),
        typeof(WinoCalendarTypeSelectorControl),
        new PropertyMetadata(CalendarDisplayType.Week, OnSelectedTypeChanged));
    public static readonly DependencyProperty WeekViewTypeProperty = DependencyProperty.Register(
        nameof(WeekViewType),
        typeof(CalendarDisplayType),
        typeof(WinoCalendarTypeSelectorControl),
        new PropertyMetadata(CalendarDisplayType.Week, OnSelectedTypeChanged));
    public static readonly DependencyProperty DisplayDayCountProperty = DependencyProperty.Register(nameof(DisplayDayCount), typeof(int), typeof(WinoCalendarTypeSelectorControl), new PropertyMetadata(0));
    public static readonly DependencyProperty TodayClickedCommandProperty = DependencyProperty.Register(nameof(TodayClickedCommand), typeof(ICommand), typeof(WinoCalendarTypeSelectorControl), new PropertyMetadata(null));

    public static readonly DependencyProperty PrintClickedCommandProperty = DependencyProperty.Register(nameof(PrintClickedCommand), typeof(ICommand), typeof(WinoCalendarTypeSelectorControl), new PropertyMetadata(null, OnPrintClickedCommandChanged));

    /// <summary>Raised when the Today button is clicked, before <see cref="TodayClickedCommand"/> runs.</summary>
    public event EventHandler? TodayRequested;

    public ICommand? PrintClickedCommand
    {
        get { return (ICommand?)GetValue(PrintClickedCommandProperty); }
        set { SetValue(PrintClickedCommandProperty, value); }
    }

    public ICommand? TodayClickedCommand
    {
        get { return (ICommand?)GetValue(TodayClickedCommandProperty); }
        set { SetValue(TodayClickedCommandProperty, value); }
    }

    public CalendarDisplayType SelectedType
    {
        get { return (CalendarDisplayType)GetValue(SelectedTypeProperty); }
        set { SetValue(SelectedTypeProperty, value); }
    }

    /// <summary>The week view the split button opens: Week or WorkWeek.</summary>
    public CalendarDisplayType WeekViewType
    {
        get { return (CalendarDisplayType)GetValue(WeekViewTypeProperty); }
        set { SetValue(WeekViewTypeProperty, value); }
    }

    public int DisplayDayCount
    {
        get { return (int)GetValue(DisplayDayCountProperty); }
        set { SetValue(DisplayDayCountProperty, value); }
    }

    private AppBarButton? _todayButton;
    private AppBarToggleButton? _dayToggle;
    private ToggleSplitButton? _weekSplitToggle;
    private WinoFontIcon? _weekIcon;
    private TextBlock? _weekLabel;
    private RadioMenuFlyoutItem? _weekOption;
    private RadioMenuFlyoutItem? _workWeekOption;
    private AppBarToggleButton? _monthToggle;
    private AppBarToggleButton? _yearToggle;
    private Button? _moreButton;
    private MenuFlyoutItem? _printItem;
    private KeyboardAccelerator? _printAccelerator;

    public WinoCalendarTypeSelectorControl()
    {
        DefaultStyleKey = typeof(WinoCalendarTypeSelectorControl);
    }

    [DynamicWindowsRuntimeCast(typeof(AppBarButton))]
    [DynamicWindowsRuntimeCast(typeof(AppBarToggleButton))]
    [DynamicWindowsRuntimeCast(typeof(ToggleSplitButton))]
    [DynamicWindowsRuntimeCast(typeof(WinoFontIcon))]
    [DynamicWindowsRuntimeCast(typeof(TextBlock))]
    [DynamicWindowsRuntimeCast(typeof(Button))]
    [DynamicWindowsRuntimeCast(typeof(MenuFlyout))]
    [DynamicWindowsRuntimeCast(typeof(RadioMenuFlyoutItem))]
    [DynamicWindowsRuntimeCast(typeof(MenuFlyoutItem))]
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        UnregisterHandlers();

        _todayButton = GetTemplateChild(PART_TodayButton) as AppBarButton;
        _dayToggle = GetTemplateChild(PART_DayToggle) as AppBarToggleButton;
        _weekSplitToggle = GetTemplateChild(PART_WeekSplitToggle) as ToggleSplitButton;
        _weekIcon = GetTemplateChild(PART_WeekIcon) as WinoFontIcon;
        _weekLabel = GetTemplateChild(PART_WeekLabel) as TextBlock;
        _monthToggle = GetTemplateChild(PART_MonthToggle) as AppBarToggleButton;
        _yearToggle = GetTemplateChild(PART_YearToggle) as AppBarToggleButton;
        _moreButton = GetTemplateChild(PART_MoreButton) as Button;

        Guard.IsNotNull(_todayButton, nameof(_todayButton));
        Guard.IsNotNull(_dayToggle, nameof(_dayToggle));
        Guard.IsNotNull(_weekSplitToggle, nameof(_weekSplitToggle));
        Guard.IsNotNull(_monthToggle, nameof(_monthToggle));
        Guard.IsNotNull(_yearToggle, nameof(_yearToggle));
        Guard.IsNotNull(_moreButton, nameof(_moreButton));

        // Items of a flyout are not template children; they are read from the flyout in their declared order.
        if (_weekSplitToggle!.Flyout is MenuFlyout weekFlyout && weekFlyout.Items.Count == 2)
        {
            _weekOption = weekFlyout.Items[0] as RadioMenuFlyoutItem;
            _workWeekOption = weekFlyout.Items[1] as RadioMenuFlyoutItem;
        }

        if (_moreButton!.Flyout is MenuFlyout moreFlyout && moreFlyout.Items.Count > 0)
            _printItem = moreFlyout.Items[0] as MenuFlyoutItem;

        Guard.IsNotNull(_weekOption, nameof(_weekOption));
        Guard.IsNotNull(_workWeekOption, nameof(_workWeekOption));
        Guard.IsNotNull(_printItem, nameof(_printItem));

        _todayButton!.Click += TodayClicked;
        _dayToggle!.Click += DayToggleClicked;
        _weekSplitToggle.IsCheckedChanged += WeekSplitToggleCheckedChanged;
        _weekSplitToggle.Loaded += WeekSplitToggleLoaded;
        _weekOption!.Click += WeekOptionClicked;
        _workWeekOption!.Click += WorkWeekOptionClicked;
        _monthToggle!.Click += MonthToggleClicked;
        _yearToggle!.Click += YearToggleClicked;

        _printAccelerator = _moreButton.KeyboardAccelerators.Count > 0 ? _moreButton.KeyboardAccelerators[0] : null;
        if (_printAccelerator != null)
            _printAccelerator.Invoked += PrintAcceleratorInvoked;

        ApplyLocalizedLabels();
        ApplyPrintCommand();

        UpdateToggleButtonStates();
    }

    private static void OnPrintClickedCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WinoCalendarTypeSelectorControl control)
            control.ApplyPrintCommand();
    }

    private void ApplyPrintCommand()
    {
        if (_printItem == null)
            return;

        _printItem.Command = PrintClickedCommand;
    }

    private void PrintAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;

        if (PrintClickedCommand?.CanExecute(null) == true)
            PrintClickedCommand.Execute(null);
    }

    private void TodayClicked(object? sender, RoutedEventArgs e)
    {
        TodayRequested?.Invoke(this, EventArgs.Empty);
        TodayClickedCommand?.Execute(null);
    }

    private void DayToggleClicked(object sender, RoutedEventArgs e) => SetSelectedType(CalendarDisplayType.Day);

    // Inside a CommandBar the split button takes a compact stock template whose arrow is padded 2 px on
    // the left and 8 px on the right, so it sits off-centre. No theme resource reaches that padding.
    private static readonly Thickness CenteredArrowPadding = new(7, 0, 5, 2);

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void WeekSplitToggleLoaded(object sender, RoutedEventArgs e)
    {
        if (_weekSplitToggle is not null && FindDescendant(_weekSplitToggle, "SecondaryButton") is Button arrowButton)
            arrowButton.Padding = CenteredArrowPadding;
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static FrameworkElement? FindDescendant(DependencyObject parent, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);

        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);

            if (child is FrameworkElement element && element.Name == name)
                return element;

            if (FindDescendant(child, name) is { } match)
                return match;
        }

        return null;
    }

    private void WeekSplitToggleCheckedChanged(ToggleSplitButton sender, ToggleSplitButtonIsCheckedChangedEventArgs args)
    {
        if (sender.IsChecked == IsWeekTypeSelected)
            return;

        if (sender.IsChecked)
            SetSelectedType(DisplayedWeekType);
        else
            UpdateToggleButtonStates();
    }

    private void WeekOptionClicked(object sender, RoutedEventArgs e) => SetWeekViewType(CalendarDisplayType.Week);

    private void WorkWeekOptionClicked(object sender, RoutedEventArgs e) => SetWeekViewType(CalendarDisplayType.WorkWeek);

    private void MonthToggleClicked(object sender, RoutedEventArgs e) => SetSelectedType(CalendarDisplayType.Month);

    private void YearToggleClicked(object sender, RoutedEventArgs e) => SetSelectedType(CalendarDisplayType.Year);

    private bool IsWeekTypeSelected => SelectedType is CalendarDisplayType.Week or CalendarDisplayType.WorkWeek;

    private CalendarDisplayType DisplayedWeekType
        => IsWeekTypeSelected
            ? SelectedType
            : WeekViewType == CalendarDisplayType.WorkWeek ? CalendarDisplayType.WorkWeek : CalendarDisplayType.Week;

    private void SetWeekViewType(CalendarDisplayType type)
    {
        WeekViewType = type;
        SetSelectedType(type);
    }

    private void SetSelectedType(CalendarDisplayType type)
    {
        SelectedType = type;
        UpdateToggleButtonStates();
    }

    private static void OnSelectedTypeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WinoCalendarTypeSelectorControl control)
        {
            control.UpdateToggleButtonStates();
        }
    }

    private void UnregisterHandlers()
    {
        if (_todayButton != null)
        {
            _todayButton.Click -= TodayClicked;
        }

        if (_dayToggle != null)
        {
            _dayToggle.Click -= DayToggleClicked;
        }

        if (_weekSplitToggle != null)
        {
            _weekSplitToggle.IsCheckedChanged -= WeekSplitToggleCheckedChanged;
            _weekSplitToggle.Loaded -= WeekSplitToggleLoaded;
        }

        if (_weekOption != null)
        {
            _weekOption.Click -= WeekOptionClicked;
        }

        if (_workWeekOption != null)
        {
            _workWeekOption.Click -= WorkWeekOptionClicked;
        }

        if (_monthToggle != null)
        {
            _monthToggle.Click -= MonthToggleClicked;
        }

        if (_yearToggle != null)
        {
            _yearToggle.Click -= YearToggleClicked;
        }

        if (_printAccelerator != null)
        {
            _printAccelerator.Invoked -= PrintAcceleratorInvoked;
        }
    }

    private void UpdateToggleButtonStates()
    {
        if (_dayToggle == null || _weekSplitToggle == null || _monthToggle == null || _yearToggle == null)
        {
            return;
        }

        var weekType = DisplayedWeekType;
        var isWorkWeek = weekType == CalendarDisplayType.WorkWeek;
        var weekText = isWorkWeek ? Translator.CalendarTypeSelector_WorkWeek : Translator.CalendarTypeSelector_Week;

        _dayToggle.IsChecked = SelectedType == CalendarDisplayType.Day;
        _weekSplitToggle.IsChecked = IsWeekTypeSelected;
        _monthToggle.IsChecked = SelectedType == CalendarDisplayType.Month;
        _yearToggle.IsChecked = SelectedType == CalendarDisplayType.Year;

        AutomationProperties.SetName(_weekSplitToggle, weekText);

        if (_weekIcon != null)
            _weekIcon.Icon = isWorkWeek ? WinoIconGlyph.CalendarWorkWeek : WinoIconGlyph.CalendarWeek;

        if (_weekLabel != null)
            _weekLabel.Text = weekText;

        if (_weekOption != null)
            _weekOption.IsChecked = !isWorkWeek;

        if (_workWeekOption != null)
            _workWeekOption.IsChecked = isWorkWeek;
    }

    private void ApplyLocalizedLabels()
    {
        if (_todayButton != null)
            _todayButton.Label = Translator.Today;

        if (_dayToggle != null)
            _dayToggle.Label = Translator.CalendarTypeSelector_Day;

        if (_weekOption != null)
            _weekOption.Text = Translator.CalendarTypeSelector_Week;

        if (_workWeekOption != null)
            _workWeekOption.Text = Translator.CalendarTypeSelector_WorkWeek;

        if (_monthToggle != null)
            _monthToggle.Label = Translator.CalendarTypeSelector_Month;

        if (_yearToggle != null)
            _yearToggle.Label = Translator.CalendarTypeSelector_Year;

        if (_printItem != null)
            _printItem.Text = Translator.MailOperation_Print;

        if (_moreButton != null)
        {
            AutomationProperties.SetName(_moreButton, Translator.More);
            ToolTipService.SetToolTip(_moreButton, Translator.More);
        }
    }
}
