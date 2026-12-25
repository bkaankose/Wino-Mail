#if DEBUG
using System.Globalization;
using AppKit;
using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Calendar;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// Debug bridge commands for the open event composer:
/// cal-notes (ready, preserved, the HTML that would be saved), cal-recur custom INTERVAL FREQ [MO,TU…] [until yyyy-mm-dd|never],
/// cal-tz ID (time zone and the local-time hint), cal-invite TEXT (suggestion rows), cal-invite-pick N.
/// </summary>
public sealed partial class CalendarEventComposePageViewController
{
    private void RegisterComposeDebugCommands()
    {
        MacDebugBridge.Register("cal-notes", async _ =>
        {
            var html = await GetNotesHtmlAsync();
            bool preserved = ReferenceEquals(html, _originalNotesHtml) || html == _originalNotesHtml;
            return $"ready={_notesReady} failed={_notesFailed} edited={_notesEdited} preserved={preserved} html='{(html.Length > 200 ? html[..200] : html)}'";
        });
        MacDebugBridge.Register("cal-recur", async args =>
        {
            string result = string.Empty;
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                if (args.Length < 3 || !args[0].Equals("custom", StringComparison.OrdinalIgnoreCase)) { result = "usage: cal-recur custom INTERVAL Daily|Weekly|Monthly|Yearly [MO,TU…] [until yyyy-mm-dd|never]"; return; }
                ViewModel.SelectedRepeatOption = ViewModel.RepeatOptions.First(option => option.Kind == CalendarComposeRepeatKind.Custom);
                ViewModel.SelectedRecurrenceInterval = int.Parse(args[1], CultureInfo.InvariantCulture);
                var frequency = Enum.Parse<CalendarItemRecurrenceFrequency>(args[2], true);
                ViewModel.SelectedRecurrenceFrequencyOption = ViewModel.RecurrenceFrequencyOptions.First(option => option.Frequency == frequency);
                for (int index = 3; index < args.Length; index++)
                {
                    if (args[index].Equals("until", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
                    {
                        var date = DateTime.ParseExact(args[++index], "yyyy-MM-dd", CultureInfo.InvariantCulture);
                        ViewModel.RecurrenceEndDate = new DateTimeOffset(date, TimeZoneInfo.Local.GetUtcOffset(date));
                    }
                    else if (args[index].Equals("never", StringComparison.OrdinalIgnoreCase))
                    {
                        ViewModel.ClearRecurrenceEndDateCommand.Execute(null);
                    }
                    else
                    {
                        var days = args[index].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(day => day.ToUpperInvariant()).ToHashSet();
                        foreach (var option in ViewModel.WeekdayOptions) option.IsSelected = days.Contains(option.RuleValue);
                    }
                }
            });
            await Task.Delay(150);
            await Dispatcher.ExecuteOnUIThread(() => result = string.IsNullOrEmpty(result)
                ? $"summary='{ViewModel.RecurrenceSummary}' card={!_customRecurrence.Hidden} weekdays={!_weekdayRow.Hidden} ends={!_recurrenceEndRow.Hidden} endMode={_recurrenceEndMode.TitleOfSelectedItem} interval={_interval.StringValue} frequency={_frequency.TitleOfSelectedItem}"
                : result);
            return result;
        });
        MacDebugBridge.Register("cal-tz", async args =>
        {
            string result = string.Empty;
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                var option = ViewModel.TimeZoneOptions.FirstOrDefault(zone => args.Length > 0 && zone.Id.Equals(args[0], StringComparison.OrdinalIgnoreCase));
                if (option is null) { result = $"unknown zone; {ViewModel.TimeZoneOptions.Count} options, local={TimeZoneInfo.Local.Id}"; return; }
                ViewModel.SelectedTimeZoneOption = option;
            });
            await Task.Delay(150);
            await Dispatcher.ExecuteOnUIThread(() => result = string.IsNullOrEmpty(result)
                ? $"selected='{_timeZone.TitleOfSelectedItem}' hint='{_localTimeHint.StringValue}' hintVisible={!_localTimeHint.Hidden}"
                : result);
            return result;
        });
        // "cal-sched toggle|pick N|day N|next|prev|move FRACTION|step N|share N|guest ADDRESS|state": the scheduling section.
        // "click FRACTION" and "arrow left|right" send real window events to the timeline.
        MacDebugBridge.Register("cal-sched", async args =>
        {
            var assistant = ViewModel.Scheduling;
            string value = args.Length > 1 ? args[1] : "0";
            int number = int.TryParse(value, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            if (args.Length > 0 && args[0] == "guest") await TryAddAttendeeAsync(value, notifyErrors: false);
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                switch (args.FirstOrDefault())
                {
                    case "toggle": assistant.ToggleCommand.Execute(null); break;
                    case "pick": assistant.PickSuggestionCommand.Execute(assistant.Suggestions[number]); break;
                    case "day": assistant.PickDayCommand.Execute(assistant.Days[number]); break;
                    case "next": assistant.ShowNextWeekCommand.Execute(null); break;
                    case "prev": assistant.ShowPreviousWeekCommand.Execute(null); break;
                    case "move": assistant.MoveTo(double.Parse(value, CultureInfo.InvariantCulture)); break;
                    case "step": assistant.MoveBySteps(number); break;
                    case "click": SendTimelineClick(double.Parse(value, CultureInfo.InvariantCulture)); break;
                    case "arrow": SendTimelineKey(value == "left" ? (ushort)123 : (ushort)124); break;
                    case "share": assistant.SharedCalendars[number].IsShown = !assistant.SharedCalendars[number].IsShown; break;
                }
            });
            await Task.Delay(400);
            await assistant.LoadTask;
            string result = string.Empty;
            await Dispatcher.ExecuteOnUIThread(() => result = $"open={assistant.IsOpen} status='{assistant.StatusText}' notice='{assistant.NoticeText}' conflict={assistant.HasConflict} " +
                $"selection='{assistant.SelectionText}' suggestions=[{string.Join("; ", assistant.Suggestions.Select(item => item.AutomationName))}] " +
                $"rows=[{string.Join(" | ", assistant.Rows.Select(item => item.AutomationName))}] shared=[{string.Join("; ", assistant.SharedCalendars.Select(item => $"{item.Name}={item.IsShown}"))}]");
            return result;
        });
        MacDebugBridge.Register("cal-invite", async args =>
        {
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                View.Window?.MakeFirstResponder(_invite);
                _invite.StringValue = string.Join(' ', args);
                ScheduleInviteSearch();
            });
            await Task.Delay(800);
            return $"visible={_inviteSuggestions?.IsVisible} attendees={ViewModel.Attendees.Count}";
        });
        MacDebugBridge.Register("cal-invite-pick", async args =>
        {
            int steps = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) + 1 : 1;
            string result = string.Empty;
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                for (int step = 0; step < steps; step++) _inviteSuggestions?.Move(1);
                result = $"picked='{_inviteSuggestions?.Highlighted?.Title}' chosen={_inviteSuggestions?.TryChoose()}";
            });
            await Task.Delay(500);
            return $"{result} attendees={string.Join(", ", ViewModel.Attendees.Select(attendee => attendee.Email))}";
        });
    }

    private void SendTimelineClick(double fraction)
    {
        if (View.Window is not { } window || FindTimelineTrack(_schedulingView) is not { } track) return;
        var location = track.ConvertPointToView(new CoreGraphics.CGPoint(track.Bounds.Width * fraction, track.Bounds.Height / 2), null);
        foreach (var type in new[] { NSEventType.LeftMouseDown, NSEventType.LeftMouseUp })
            if (NSEvent.MouseEvent(type, location, 0, Foundation.NSProcessInfo.ProcessInfo.SystemUptime, window.WindowNumber, null, 0, 1, 1) is { } mouse)
                window.SendEvent(mouse);
    }

    private void SendTimelineKey(ushort keyCode)
    {
        if (View.Window is not { } window) return;
        if (NSEvent.KeyEvent(NSEventType.KeyDown, CoreGraphics.CGPoint.Empty, 0, Foundation.NSProcessInfo.ProcessInfo.SystemUptime, window.WindowNumber, null, "", "", false, keyCode) is { } key)
            window.SendEvent(key);
    }

    private static NSView? FindTimelineTrack(NSView view)
        => view.AccessibilityRole == NSAccessibilityRoles.SliderRole ? view : view.Subviews.Select(FindTimelineTrack).FirstOrDefault(found => found is not null);
}
#endif
