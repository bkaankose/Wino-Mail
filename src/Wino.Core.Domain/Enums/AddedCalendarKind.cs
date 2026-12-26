namespace Wino.Core.Domain.Enums;

/// <summary>Where a calendar the user added to an account by hand came from. Added calendars exist only in Wino.</summary>
public enum AddedCalendarKind
{
    /// <summary>A calendar of the account itself, synchronized or on this device.</summary>
    None = 0,
    ImportedFile = 1,
    PublicHolidays = 2
}
