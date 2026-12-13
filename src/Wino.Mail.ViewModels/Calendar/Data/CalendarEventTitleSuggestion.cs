using Wino.Core.Domain.Models.Calendar;

namespace Wino.Mail.ViewModels.Calendar.Data;

/// <summary>A past event offered under the title box of a new event.</summary>
public sealed class CalendarEventTitleSuggestion
{
    public CalendarEventTitleSuggestion(CalendarEventTitleMatch match, string detailText)
    {
        Match = match;
        DetailText = detailText;
    }

    public CalendarEventTitleMatch Match { get; }
    public string Title => Match.Title;

    /// <summary>Calendar, length and location of the event the suggestion copies.</summary>
    public string DetailText { get; }

    public bool HasDetailText => !string.IsNullOrEmpty(DetailText);

    public override string ToString() => Title;
}
