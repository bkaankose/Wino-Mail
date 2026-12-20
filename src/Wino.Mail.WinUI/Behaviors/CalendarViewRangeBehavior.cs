#nullable enable

using System;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Mail.WinUI.Helpers;
using WinRT;

namespace Wino.Mail.WinUI.Behaviors;

/// <summary>
/// Two-way binds a <see cref="CalendarView"/> to the calendar mode's visible range: the
/// range drives the selected dates, and picking a date navigates the calendar.
/// </summary>
/// <remarks>
/// The picker lives inside the navigation pane's virtualizing item host, so it unloads and
/// reloads as the pane scrolls, collapses or switches modes. Subscriptions are therefore
/// re-established on every load rather than once when the client is assigned: the attached
/// property only changes value the first time, so a load-time hook is the only thing that
/// survives recycling.
/// </remarks>
public static class CalendarViewRangeBehavior
{
    public static readonly DependencyProperty ClientProperty =
        DependencyProperty.RegisterAttached(
            "Client",
            typeof(ICalendarShellClient),
            typeof(CalendarViewRangeBehavior),
            new PropertyMetadata(null, OnClientChanged));

    public static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached(
            "State",
            typeof(object),
            typeof(CalendarViewRangeBehavior),
            new PropertyMetadata(null));

    public static ICalendarShellClient? GetClient(DependencyObject element)
        => (ICalendarShellClient?)element.GetValue(ClientProperty);

    public static void SetClient(DependencyObject element, ICalendarShellClient? value)
        => element.SetValue(ClientProperty, value);

    [DynamicWindowsRuntimeCast(typeof(CalendarView))]
    private static void OnClientChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not CalendarView calendarView)
            return;

        var state = GetOrCreateState(calendarView);

        state.Detach();
        state.Client = args.NewValue as ICalendarShellClient;

        // The element is usually already loaded by the time the binding resolves, so attach
        // right away instead of waiting for a Loaded that has already been raised.
        if (calendarView.IsLoaded)
        {
            state.Attach();
        }
    }

    private static CalendarViewRangeState GetOrCreateState(CalendarView calendarView)
    {
        if (calendarView.GetValue(StateProperty) is CalendarViewRangeState existing)
            return existing;

        var state = new CalendarViewRangeState(calendarView);
        calendarView.SetValue(StateProperty, state);

        calendarView.Loaded += (_, _) => state.Attach();
        calendarView.Unloaded += (_, _) => state.Detach();

        return state;
    }

    /// <summary>
    /// Per calendar view subscription bookkeeping. Holding the handlers here keeps subscribe
    /// and unsubscribe paired no matter how often the element is recycled.
    /// </summary>
    private sealed class CalendarViewRangeState(CalendarView calendarView)
    {
        private bool _isAttached;
        private bool _isSynchronizing;

        public ICalendarShellClient? Client { get; set; }

        public void Attach()
        {
            if (_isAttached || Client == null)
                return;

            _isAttached = true;
            Client.PropertyChanged += ClientPropertyChanged;
            Client.EventDays.Changed += EventDaysChanged;
            calendarView.SelectedDatesChanged += SelectedDatesChanged;
            calendarView.CalendarViewDayItemChanging += DayItemChanging;

            Synchronize();
            RefreshEventDots();
        }

        public void Detach()
        {
            if (!_isAttached)
                return;

            _isAttached = false;

            if (Client != null)
            {
                Client.PropertyChanged -= ClientPropertyChanged;
                Client.EventDays.Changed -= EventDaysChanged;
            }

            calendarView.SelectedDatesChanged -= SelectedDatesChanged;
            calendarView.CalendarViewDayItemChanging -= DayItemChanging;
        }

        private void EventDaysChanged(object? sender, EventArgs args)
            => calendarView.DispatcherQueue.TryEnqueue(RefreshEventDots);

        private void DayItemChanging(CalendarView sender, CalendarViewDayItemChangingEventArgs args)
        {
            if (!args.InRecycleQueue && args.Item != null)
                ApplyEventDot(args.Item);
        }

        private void RefreshEventDots()
        {
            if (_isAttached)
                ApplyEventDots(calendarView);
        }

        [DynamicWindowsRuntimeCast(typeof(CalendarViewDayItem))]
        private void ApplyEventDots(DependencyObject parent)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is CalendarViewDayItem dayItem)
                    ApplyEventDot(dayItem);
                else
                    ApplyEventDots(child);
            }
        }

        /// <summary>
        /// Shows the dot of the day item template (WinoCalendarViewDayItemStyle) when the day has events.
        /// The day number is drawn by the item itself, so the template holds only the dot.
        /// </summary>
        [DynamicWindowsRuntimeCast(typeof(Panel))]
        [DynamicWindowsRuntimeCast(typeof(UIElement))]
        private void ApplyEventDot(CalendarViewDayItem dayItem)
        {
            if (Client == null)
                return;

            dayItem.ApplyTemplate();

            if (VisualTreeHelper.GetChildrenCount(dayItem) == 0 || VisualTreeHelper.GetChild(dayItem, 0) is not Panel root || root.Children.Count == 0)
                return;

            var hasEvents = Client.EventDays.HasEvents(DateOnly.FromDateTime(dayItem.Date.DateTime));
            var visibility = hasEvents ? Visibility.Visible : Visibility.Collapsed;

            if (root.Children[0] is UIElement dot && dot.Visibility != visibility)
                dot.Visibility = visibility;
        }

        private void ClientPropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName is not (nameof(ICalendarShellClient.CurrentVisibleRange)
                or nameof(ICalendarShellClient.VisibleDateRangeText)))
            {
                return;
            }

            if (calendarView.DispatcherQueue.HasThreadAccess)
            {
                Synchronize();
            }
            else
            {
                calendarView.DispatcherQueue.TryEnqueue(Synchronize);
            }
        }

        private void Synchronize()
        {
            if (Client == null)
                return;

            _isSynchronizing = true;

            try
            {
                calendarView.FirstDayOfWeek = XamlHelpers.ToGlobalizationDayOfWeek(
                    WinoApplication.Current.Services.GetRequiredService<IPreferencesService>().FirstDayOfWeek);

                calendarView.SelectedDates.Clear();

                VisibleDateRange? currentRange = Client.CurrentVisibleRange;

                if (currentRange == null)
                    return;

                foreach (var date in currentRange.Dates)
                {
                    calendarView.SelectedDates.Add(new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue)));
                }

                calendarView.SetDisplayDate(new DateTimeOffset(currentRange.AnchorDate.ToDateTime(TimeOnly.MinValue)));
            }
            finally
            {
                _isSynchronizing = false;
            }
        }

        private void SelectedDatesChanged(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
        {
            if (_isSynchronizing || Client == null)
                return;

            // With a multi-date selection, clicking a day inside the current range deselects
            // it, so a removal is just as much a navigation request as an addition.
            DateTimeOffset? interactedDate = args.AddedDates.Count > 0
                ? args.AddedDates[0]
                : args.RemovedDates.Count > 0 ? args.RemovedDates[0] : null;

            if (interactedDate is null)
                return;

            var clickedArgs = new CalendarViewDayClickedEventArgs(interactedDate.Value.DateTime);

            if (Client.DateClickedCommand.CanExecute(clickedArgs))
            {
                Client.DateClickedCommand.Execute(clickedArgs);
            }
        }
    }
}
