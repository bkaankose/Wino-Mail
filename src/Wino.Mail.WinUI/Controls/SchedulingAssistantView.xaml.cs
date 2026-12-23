using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using WinRT;

namespace Wino.Mail.WinUI.Controls;

public sealed partial class SchedulingAssistantView : UserControl
{
    [GeneratedDependencyProperty]
    public partial SchedulingAssistantViewModel? Assistant { get; set; }

    public SchedulingAssistantView()
    {
        InitializeComponent();
    }

    public static GridLength ToStar(double fraction) => new(fraction > 0 ? fraction : 0, GridUnitType.Star);

    public static GridLength ToRemainingStar(double start, double length) => ToStar(1 - start - length);

    [DynamicWindowsRuntimeCast(typeof(ToggleButton))]
    private void SuggestionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: SchedulingSuggestionViewModel suggestion } button)
            return;

        // Pressing the chosen time again keeps it chosen.
        button.IsChecked = true;
        Assistant?.PickSuggestionCommand.Execute(suggestion);
    }

    [DynamicWindowsRuntimeCast(typeof(ToggleButton))]
    private void DayClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: SchedulingDayViewModel day } button)
            return;

        button.IsChecked = true;
        Assistant?.PickDayCommand.Execute(day);
    }

    private void TimelineTapped(object sender, TappedRoutedEventArgs e)
    {
        var position = e.GetPosition(TimelineSurface);
        if (position.X < 0 || TimelineSurface.ActualWidth <= 0)
            return;

        TimelineSurface.Focus(FocusState.Pointer);
        Assistant?.MoveTo(position.X / TimelineSurface.ActualWidth);
    }

    private void TimelineKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var step = e.Key switch
        {
            VirtualKey.Left => -1,
            VirtualKey.Right => 1,
            _ => 0
        };

        if (step == 0)
            return;

        if (FlowDirection == FlowDirection.RightToLeft)
            step = -step;

        Assistant?.MoveBySteps(step);
        e.Handled = true;
    }
}
