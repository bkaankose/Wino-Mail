using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// People preferences (design/pages.js "people-prefs"): where new contacts go, the name order and sort, and clearing the
/// suggested recipients. The address book row shows only for a specific location.
/// </summary>
public sealed class ContactsPreferenceSettingsPageViewController(ContactsPreferenceSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<ContactsPreferenceSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        var destination = Bind.ChoiceRow<ContactsPreferenceSettingsPageViewModel, ContactDestinationPreferenceOption>(vm, Translator.Mobile_People_AddressBook,
            s => s.Destinations.ToList(), option => option.DisplayText,
            nameof(vm.SelectedDestination), s => s.SelectedDestination, (s, v) => s.SelectedDestination = v, itemsProperty: nameof(vm.Destinations));
        Bind.Visible(destination, vm, nameof(vm.ShouldShowSpecificDestination), s => s.ShouldShowSpecificDestination);

        AddSection(null, null,
            Bind.ChoiceRow<ContactsPreferenceSettingsPageViewModel, DestinationBehaviorOption>(vm, Translator.Mobile_People_SaveNewContacts,
                s => s.DestinationBehaviors.ToList(), option => option.DisplayText,
                nameof(vm.SelectedDestinationBehavior), s => s.SelectedDestinationBehavior, (s, v) => s.SelectedDestinationBehavior = v),
            destination);
        AddSection(null, null,
            Bind.ChoiceRow<ContactsPreferenceSettingsPageViewModel, ContactNameDisplayOption>(vm, Translator.Mobile_People_NameOrder,
                s => s.NameDisplayOptions.ToList(), option => option.DisplayText,
                nameof(vm.SelectedNameDisplay), s => s.SelectedNameDisplay, (s, v) => s.SelectedNameDisplay = v),
            Bind.ChoiceRow<ContactsPreferenceSettingsPageViewModel, ContactSortOption>(vm, Translator.Mobile_People_SortBy,
                s => s.SortOptions.ToList(), option => option.DisplayText,
                nameof(vm.SelectedSort), s => s.SelectedSort, (s, v) => s.SelectedSort = v));

        AddSection(null, Translator.Mobile_People_Footer, CommandRow(Translator.Mobile_People_ClearSuggested, vm.ClearSuggestedRecipientsCommand));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);
}
