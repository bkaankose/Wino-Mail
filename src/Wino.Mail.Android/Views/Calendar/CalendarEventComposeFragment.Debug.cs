#if DEBUG
using System.Globalization;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Calendar;

namespace Wino.Mail.Android.Views.Calendar;

public sealed partial class CalendarEventComposeFragment
{
    private static WeakReference<CalendarEventComposeFragment>? _debugCurrent;

    internal static CalendarEventComposeFragment? DebugCurrent => _debugCurrent?.TryGetTarget(out var fragment) == true && fragment.View is not null ? fragment : null;

    public override void OnResume()
    {
        base.OnResume();
        _debugCurrent = new WeakReference<CalendarEventComposeFragment>(this);
    }

    /// <summary>
    /// "sched toggle|pick N|day N|next|prev|move FRACTION|step N|share N|scroll N|state", the Mac cal-sched twin. Runs on
    /// the UI thread and returns the assistant's state.
    /// </summary>
    internal string RunSchedulingCommand(string command)
    {
        if (ViewModel?.Scheduling is not { } assistant) return "no editor";
        var parts = command.Split(' ', 2);
        string value = parts.Length > 1 ? parts[1] : "0";
        int number = int.TryParse(value, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        switch (parts[0])
        {
            case "toggle": assistant.ToggleCommand.Execute(null); break;
            case "pick": if (number < assistant.Suggestions.Count) assistant.PickSuggestionCommand.Execute(assistant.Suggestions[number]); break;
            case "day": if (number < assistant.Days.Count) assistant.PickDayCommand.Execute(assistant.Days[number]); break;
            case "next": assistant.ShowNextWeekCommand.Execute(null); break;
            case "prev": assistant.ShowPreviousWeekCommand.Execute(null); break;
            case "move": assistant.MoveTo(double.Parse(value, CultureInfo.InvariantCulture)); break;
            case "step": assistant.MoveBySteps(number); break;
            case "share": if (number < assistant.SharedCalendars.Count) assistant.SharedCalendars[number].IsShown = !assistant.SharedCalendars[number].IsShown; break;
            case "scroll": View?.FindViewById<AndroidX.Core.Widget.NestedScrollView>(Resource.Id.calendar_form_scroll)?.ScrollTo(0, number); break;
        }
        return $"open={assistant.IsOpen} status='{assistant.StatusText}' notice='{assistant.NoticeText}' conflict={assistant.HasConflict} " +
            $"selection='{assistant.SelectionText}' suggestions=[{string.Join("; ", assistant.Suggestions.Select(item => item.AutomationName))}] " +
            $"rows=[{string.Join(" | ", assistant.Rows.Select(item => item.AutomationName))}] shared=[{string.Join("; ", assistant.SharedCalendars.Select(item => $"{item.Name}={item.IsShown}"))}] " +
            $"title='{ViewModel.Title}' location='{ViewModel.Location}' start={ViewModel.StartDate:yyyy-MM-dd} {ViewModel.StartTime} end={ViewModel.EndDate:yyyy-MM-dd} {ViewModel.EndTime} allDay={ViewModel.IsAllDay}";
    }

    internal static CalendarEventComposeNavigationArgs DebugArgs(bool attendees) => new()
    {
        StartDate = DateTime.Today.AddDays(1).AddHours(10),
        EndDate = DateTime.Today.AddDays(1).AddHours(11),
        UsesDefaultTime = true,
        Attendees = attendees ? [new("Ada Lovelace", "ada@example.com"), new("Grace Hopper", "grace@example.com")] : []
    };
}
#endif
