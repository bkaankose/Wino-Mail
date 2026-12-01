using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.Android.Views.Settings.CalendarContactsToDo;

/// <summary>
/// People preferences: new contact destination, name display, sort order and suggested recipients (Windows
/// ContactsPreferenceSettingsPage, iOS ContactsPreferenceSettingsPageViewController). The pop-ups sit under the card
/// text on phone width; the specific address book pop-up follows the behaviour pop-up when the behaviour asks for one.
/// </summary>
public sealed class ContactsPreferenceSettingsPageFragment : SettingsPageFragment<ContactsPreferenceSettingsPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var behavior = Bind.PopUp<ContactsPreferenceSettingsPageViewModel, DestinationBehaviorOption>(vm, s => s.DestinationBehaviors.ToList(), o => o.DisplayText,
            nameof(vm.SelectedDestinationBehavior), s => s.SelectedDestinationBehavior, (s, v) => s.SelectedDestinationBehavior = v);
        var destination = Bind.PopUp<ContactsPreferenceSettingsPageViewModel, ContactDestinationPreferenceOption>(vm, s => s.Destinations.ToList(), o => o.DisplayText,
            nameof(vm.SelectedDestination), s => s.SelectedDestination, (s, v) => s.SelectedDestination = v, itemsCollection: vm.Destinations);
        var destinationCard = StackedCard(Translator.Mobile_People_AddressBook, null, WinoIconGlyph.None, destination);
        Bind.Visible(destinationCard, vm, nameof(vm.ShouldShowSpecificDestination), s => s.ShouldShowSpecificDestination);

        AddGroup(null,
            StackedCard(Translator.Mobile_People_SaveNewContacts, null, WinoIconGlyph.Add, behavior),
            destinationCard);

        AddGroup(null,
            StackedCard(Translator.Mobile_People_NameOrder, null, WinoIconGlyph.Person,
                Bind.PopUp<ContactsPreferenceSettingsPageViewModel, ContactNameDisplayOption>(vm, s => s.NameDisplayOptions.ToList(), o => o.DisplayText,
                    nameof(vm.SelectedNameDisplay), s => s.SelectedNameDisplay, (s, v) => s.SelectedNameDisplay = v)),
            StackedCard(Translator.Mobile_People_SortBy, null, WinoIconGlyph.ArrowSort,
                Bind.PopUp<ContactsPreferenceSettingsPageViewModel, ContactSortOption>(vm, s => s.SortOptions.ToList(), o => o.DisplayText,
                    nameof(vm.SelectedSort), s => s.SelectedSort, (s, v) => s.SelectedSort = v)));

        var suggested = AddGroup(null, ActionCard(Translator.Mobile_People_ClearSuggested, vm.ClearSuggestedRecipientsCommand));
        suggested.Footer = Translator.Mobile_People_Footer;
    }
}
