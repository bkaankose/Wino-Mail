#nullable enable
using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels.Calendar.Data;

/// <summary>What the scheduling assistant needs to know about the event that is written.</summary>
public sealed class SchedulingEventState
{
    public required AccountCalendarViewModel Calendar { get; init; }

    /// <summary>Wall-clock times in <see cref="TimeZone"/>. The end is exclusive.</summary>
    public required DateTime Start { get; init; }

    public required DateTime End { get; init; }
    public bool IsAllDay { get; init; }
    public required TimeZoneInfo TimeZone { get; init; }
    public List<SchedulingAttendee> Attendees { get; init; } = [];

    /// <summary>The event as it was before editing, or null for a new event. It must not conflict with itself.</summary>
    public CalendarItem? EditedItem { get; init; }

    public HashSet<string> EditedItemAttendees { get; init; } = [];
}

public sealed record SchedulingAttendee(string Address, string Name, bool IsOptional);

/// <summary>A time that can be picked.</summary>
public sealed partial class SchedulingSuggestionViewModel : ObservableObject
{
    public required DateTimeOffset Start { get; init; }
    public required DateTimeOffset End { get; init; }
    public required string Label { get; init; }
    public required string TimeText { get; init; }
    public required string DateText { get; init; }
    public string DetailText { get; init; } = string.Empty;
    public bool HasDetailText => DetailText.Length > 0;
    public string AutomationName => HasDetailText
        ? $"{Label}, {TimeText}, {DateText}, {DetailText}"
        : $"{Label}, {TimeText}, {DateText}";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool ShowsSameAs(SchedulingSuggestionViewModel other)
        => Start == other.Start && End == other.End && AutomationName == other.AutomationName;
}

public sealed partial class SchedulingDayViewModel : ObservableObject
{
    public required DateOnly Date { get; init; }
    public required string DayName { get; init; }
    public required string DayNumber { get; init; }
    public required string FullDateText { get; init; }
    public bool IsEnabled { get; init; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>An hour on the timeline. <see cref="Position"/> is a fraction of the shown width.</summary>
public sealed record SchedulingHour(string Text, double Position);

/// <summary>A stretch of a timeline row. Start and length are fractions of the shown width.</summary>
public sealed record SchedulingBlock(double Start, double Length, string Title, string Description, bool IsFree, CalendarItemShowAs ShowAs)
{
    public bool IsBusy => !IsFree && ShowAs != CalendarItemShowAs.Tentative;
    public bool IsTentative => !IsFree && ShowAs == CalendarItemShowAs.Tentative;
}

public sealed class SchedulingRowViewModel
{
    public required string Name { get; init; }
    public string Detail { get; init; } = string.Empty;
    public bool HasDetail => Detail.Length > 0;

    /// <summary>Shown instead of blocks when nobody could tell the availability.</summary>
    public bool HasNoAvailability { get; init; }

    public List<SchedulingBlock> Blocks { get; init; } = [];
    public required string AutomationName { get; init; }
}

/// <summary>A calendar of somebody else that is already in the user's list. The choice is for this event only.</summary>
public sealed partial class SchedulingSharedCalendarViewModel(AccountCalendar calendar, string ownerAddress, Action changed) : ObservableObject
{
    private bool _isApplyingDefault;

    public AccountCalendar Calendar { get; } = calendar;
    public string OwnerAddress { get; } = ownerAddress;
    public string Name => Calendar.Name;
    public string ColorHex => Calendar.BackgroundColorHex;
    public bool HasOwner => OwnerAddress.Length > 0 && !Name.Contains(OwnerAddress, StringComparison.OrdinalIgnoreCase);

    /// <summary>True once the user chose; the default no longer applies then.</summary>
    public bool IsChosen { get; private set; }

    [ObservableProperty]
    public partial bool IsShown { get; set; }

    public void ApplyDefault(bool isShown)
    {
        if (IsChosen)
            return;

        _isApplyingDefault = true;
        IsShown = isShown;
        _isApplyingDefault = false;
    }

    partial void OnIsShownChanged(bool value)
    {
        if (_isApplyingDefault)
            return;

        IsChosen = true;
        changed();
    }
}
