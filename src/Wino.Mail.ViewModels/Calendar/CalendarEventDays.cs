using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Serilog;

namespace Wino.Mail.ViewModels.Calendar;

/// <summary>
/// The days that hold at least one event of the shown calendars, for the dots in the calendar
/// pane's date picker. A month loads the first time a picker asks about one of its days; the
/// months asked for in one burst load together. <see cref="Refresh"/> reloads the loaded months
/// and keeps their old days until the new ones arrive, so the dots do not blink.
/// </summary>
public sealed class CalendarEventDays
{
    private static readonly TimeSpan BurstWindow = TimeSpan.FromMilliseconds(150);

    private readonly Func<DateOnly, DateOnly, Task<HashSet<DateOnly>>> _loadAsync;
    private readonly object _gate = new();
    private readonly Dictionary<DateOnly, HashSet<DateOnly>> _months = [];
    private readonly HashSet<DateOnly> _pending = [];
    private bool _isScheduled;

    /// <param name="loadAsync">Returns the days with events from the start date up to, not including, the end date.</param>
    public CalendarEventDays(Func<DateOnly, DateOnly, Task<HashSet<DateOnly>>> loadAsync)
        => _loadAsync = loadAsync;

    /// <summary>Raised on a background thread after new days arrive. Pickers redraw their dots.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the day has an event. An unknown month answers false and starts to load.</summary>
    public bool HasEvents(DateOnly day)
    {
        var month = new DateOnly(day.Year, day.Month, 1);

        lock (_gate)
        {
            if (_months.TryGetValue(month, out var days))
                return days.Contains(day);

            if (_pending.Add(month))
                ScheduleLoad();

            return false;
        }
    }

    /// <summary>Loads the known months again, after events or the shown calendars change.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            if (_months.Count == 0)
                return;

            _pending.UnionWith(_months.Keys);
            ScheduleLoad();
        }
    }

    private void ScheduleLoad()
    {
        if (_isScheduled)
            return;

        _isScheduled = true;
        _ = LoadPendingAsync();
    }

    private async Task LoadPendingAsync()
    {
        DateOnly[] months;

        try
        {
            await Task.Delay(BurstWindow).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                months = [.. _pending.Order()];
                _pending.Clear();
                _isScheduled = false;
            }
        }

        if (months.Length == 0)
            return;

        try
        {
            var start = months[0];
            var end = months[^1].AddMonths(1);
            var days = await _loadAsync(start, end).ConfigureAwait(false);

            lock (_gate)
            {
                foreach (var month in months)
                {
                    var monthEnd = month.AddMonths(1);
                    _months[month] = [.. days.Where(day => day >= month && day < monthEnd)];
                }
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not load the days with events for the calendar date picker.");
        }
    }

    /// <summary>Adds each day an event covers inside the range. An event that ends at midnight does not cover the next day.</summary>
    public static void AddEventDays(HashSet<DateOnly> days, DateTime localStart, DateTime localEnd, DateOnly rangeStart, DateOnly rangeEnd)
    {
        var first = DateOnly.FromDateTime(localStart);
        var last = localEnd > localStart ? DateOnly.FromDateTime(localEnd.AddTicks(-1)) : first;

        if (first < rangeStart)
            first = rangeStart;

        var lastInRange = rangeEnd.AddDays(-1);
        if (last > lastInRange)
            last = lastInRange;

        for (var day = first; day <= last; day = day.AddDays(1))
            days.Add(day);
    }
}
