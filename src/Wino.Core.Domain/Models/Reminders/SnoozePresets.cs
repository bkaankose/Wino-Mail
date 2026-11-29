#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Models.Tasks;

namespace Wino.Core.Domain.Models.Reminders;

public enum SnoozePresetKind
{
    LaterToday,
    TomorrowMorning,
    ThisWeekend,
    NextWeek
}

public sealed record SnoozePreset(SnoozePresetKind Kind, string Title, DateTime Local);

/// <summary>The preset times mail snooze and task reminders share, so both name the same moment.</summary>
public static class SnoozePresets
{
    /// <summary>The time a preset stands for in local time; null for "This weekend" on a Saturday or Sunday.</summary>
    public static DateTime? Resolve(SnoozePresetKind kind, DateTime nowLocal)
    {
        var morning = TimeSpan.FromHours(TaskFields.DefaultReminderHour);

        return kind switch
        {
            // The next full hour at least three hours away, as other task apps place "later today".
            SnoozePresetKind.LaterToday => nowLocal.Date.AddHours(nowLocal.Hour + 3 + (nowLocal.Minute > 0 ? 1 : 0)),
            SnoozePresetKind.TomorrowMorning => nowLocal.Date.AddDays(1) + morning,
            SnoozePresetKind.ThisWeekend => nowLocal.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                ? null
                : nowLocal.Date.AddDays(((int)DayOfWeek.Saturday - (int)nowLocal.DayOfWeek + 7) % 7) + morning,
            SnoozePresetKind.NextWeek => nowLocal.Date.AddDays(7) + morning,
            _ => null
        };
    }

    /// <summary>The presets a snooze menu or dialog offers now, in menu order.</summary>
    public static List<SnoozePreset> ForMail(DateTime nowLocal)
    {
        var presets = new List<SnoozePreset>(4);

        Add(SnoozePresetKind.LaterToday, Translator.ToDoPage_ReminderPresetLaterToday);
        Add(SnoozePresetKind.TomorrowMorning, Translator.ToDoPage_ReminderPresetTomorrow);
        Add(SnoozePresetKind.ThisWeekend, Translator.MailSnooze_PresetThisWeekend);
        Add(SnoozePresetKind.NextWeek, Translator.ToDoPage_ReminderPresetNextWeek);

        return presets;

        void Add(SnoozePresetKind kind, string title)
        {
            if (Resolve(kind, nowLocal) is { } local)
                presets.Add(new SnoozePreset(kind, title, local));
        }
    }

    /// <summary>"17:00" for today, "Tue 09:00" within the next six days, otherwise the short date and time.</summary>
    public static string FormatShort(DateTime local, DateTime nowLocal)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var time = local.ToString("t", culture);

        if (local.Date == nowLocal.Date) return time;
        if (local.Date < nowLocal.Date.AddDays(7)) return $"{local.ToString("ddd", culture)} {time}";
        return $"{local.ToString("d", culture)} {time}";
    }
}
