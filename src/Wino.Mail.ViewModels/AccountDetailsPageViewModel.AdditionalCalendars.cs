using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Mail.ViewModels.AccountSettings;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Calendars the user adds by hand (public holidays, imported files) for heads that show the Calendar app on this page:
/// the page to add one, removing one, and the list following both.
/// </summary>
public partial class AccountDetailsPageViewModel : IRecipient<CalendarListAdded>, IRecipient<CalendarListDeleted>
{
    private readonly IAdditionalCalendarService? _additionalCalendars;
    private bool _isReloadingCalendars;

    public bool CanAddCalendars => _additionalCalendars != null;

    [RelayCommand]
    private void AddCalendar()
    {
        if (Account != null && _additionalCalendars != null)
            Messenger.Send(new BreadcrumbNavigationRequested(Translator.AdditionalCalendars_Title, WinoPage.AddCalendarPage, Account.Id));
    }

    [RelayCommand]
    private async Task RemoveCalendarAsync(AccountCalendarSettingsItemViewModel? item)
    {
        if (_additionalCalendars != null && item != null)
            await AdditionalCalendarRemoval.RemoveAsync(_additionalCalendars, _dialogService, item);
    }

    public void Receive(CalendarListAdded message) => ReloadCalendarsFor(message.AccountCalendar.AccountId);

    public void Receive(CalendarListDeleted message) => ReloadCalendarsFor(message.AccountCalendar.AccountId);

    private void ReloadCalendarsFor(System.Guid accountId)
    {
        if (Account is { } account && account.Id == accountId)
            _ = ReloadCalendarsAsync();
    }

    private async Task ReloadCalendarsAsync()
    {
        // Rebuilding the list selects the primary calendar again, which must not be written back as a user's choice.
        _isReloadingCalendars = true;
        try
        {
            await LoadAccountCalendarsAsync();
        }
        catch (System.Exception ex)
        {
            Serilog.Log.Warning(ex, "Could not reload the calendars of the account page");
        }
        finally
        {
            _isReloadingCalendars = false;
        }
    }
}
