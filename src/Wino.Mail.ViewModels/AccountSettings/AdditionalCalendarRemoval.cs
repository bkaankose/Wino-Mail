#nullable enable
using System;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels.AccountSettings;

/// <summary>Removes a calendar the user added by hand, for every page that lists an account's calendars.</summary>
public static class AdditionalCalendarRemoval
{
    /// <summary>Returns true when the calendar was removed.</summary>
    public static async Task<bool> RemoveAsync(IAdditionalCalendarService additionalCalendars, IMailDialogService dialogService, AccountCalendarSettingsItemViewModel? item)
    {
        if (item is not { IsAdded: true })
            return false;

        // Holidays can be added again; the events of an imported file may exist nowhere else.
        if (item.Calendar.AddedKind == AddedCalendarKind.ImportedFile &&
            !await dialogService.ShowConfirmationDialogAsync(
                string.Format(Translator.AdditionalCalendars_RemoveConfirmation, item.Name),
                Translator.AdditionalCalendars_RemoveTitle,
                Translator.Buttons_Remove))
        {
            return false;
        }

        try
        {
            await additionalCalendars.RemoveCalendarAsync(item.Calendar.Id);
            return true;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Could not remove added calendar {CalendarId}", item.Calendar.Id);
            dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.AdditionalCalendars_RemoveFailed, InfoBarMessageType.Error);
            return false;
        }
    }
}
