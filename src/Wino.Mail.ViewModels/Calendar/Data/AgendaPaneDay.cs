#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Wino.Core.Domain;

namespace Wino.Mail.ViewModels.Calendar.Data;

public sealed class AgendaPaneDay
{
    internal AgendaPaneDay(DateOnly date, DateOnly today, List<AgendaPaneItem> events)
    {
        Date = date;
        Events = events;

        var culture = CultureInfo.CurrentCulture;
        var dateTime = date.ToDateTime(TimeOnly.MinValue);
        Title = date == today
            ? Translator.Today
            : date == today.AddDays(1) ? Translator.ToDoPage_DuePresetTomorrow : culture.TextInfo.ToTitleCase(dateTime.ToString("dddd", culture));
        DateText = dateTime.ToString("M", culture);
        Signature = string.Join(';', events.Select(static item => item.Signature).Prepend(date.DayNumber.ToString(CultureInfo.InvariantCulture)));
    }

    public DateOnly Date { get; }

    public string Title { get; }

    public string DateText { get; }

    public List<AgendaPaneItem> Events { get; }

    public bool IsEmpty => Events.Count == 0;

    internal string Signature { get; }
}
