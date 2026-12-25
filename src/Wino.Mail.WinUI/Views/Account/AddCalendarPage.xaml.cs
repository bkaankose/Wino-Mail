using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Account;

public sealed partial class AddCalendarPage : AddCalendarPageAbstract
{
    public AddCalendarPage()
    {
        InitializeComponent();
    }

    private void CountryActionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HolidayCountryItemViewModel country })
            ViewModel.ToggleCountryCommand.Execute(country);
    }
}
