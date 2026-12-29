using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.SmartSearch;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>
/// "Which Anna do you mean?" on the answer card. The answer covers everybody with the name until the user picks one;
/// the pick asks the same question again and is remembered, and the card then names the person it is about.
/// </summary>
public partial class MailListPageViewModel
{
    // The pick belongs to the criteria object of the search it started, like the answer.
    private volatile SmartSearchPick _smartPick;

    private sealed record SmartSearchPick(MailSearchCriteria Criteria, SmartSearchPeopleChoice Choice);

    private SmartSearchPeople _smartPeople;

    public ObservableCollection<SmartSearchPersonItem> SmartSearchPeople { get; } = [];

    /// <summary>The rows are on screen: the user has not said whom they mean, or opened the list again.</summary>
    [ObservableProperty]
    public partial bool IsSmartSearchPickerVisible { get; set; }

    [ObservableProperty]
    public partial string SmartSearchPickerTitle { get; set; } = string.Empty;

    /// <summary>"Anna: Anna Kowalska"; empty until the answer is about a choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmartSearchPerson))]
    public partial string SmartSearchPersonText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSmartSearchPersonEverybody { get; set; }

    public bool HasSmartSearchPerson => SmartSearchPersonText.Length > 0;

    [RelayCommand]
    private void ToggleSmartSearchPicker() => IsSmartSearchPickerVisible = SmartSearchPeople.Count > 0 && !IsSmartSearchPickerVisible;

    [RelayCommand]
    private async Task ChooseSmartSearchPersonAsync(SmartSearchPersonItem item)
    {
        if (item == null || _smartPeople is not { } people || !IsSmartSearch)
            return;

        if (item.IsChosen)
        {
            IsSmartSearchPickerVisible = false;
            return;
        }

        var criteria = SearchCriteria with { };
        _smartPick = new SmartSearchPick(criteria, new SmartSearchPeopleChoice(item.Person));
        SetSearchCriteria(criteria, SearchHandlingFolders);
        if (PerformSearchCommand.CanExecute(null))
            PerformSearchCommand.Execute(null);

        if (item.Person is { } person)
            await _smartSearch.RememberPersonAsync(people.Name, person);
    }

    private SmartSearchPeopleChoice GetSmartSearchChoice(MailSearchCriteria criteria)
        => _smartPick is { } pick && ReferenceEquals(pick.Criteria, criteria) ? pick.Choice : null;

    private void ShowSmartSearchPeople(SmartSearchPeople people)
    {
        _smartPeople = people;
        SmartSearchPeople.Clear();
        if (people == null)
        {
            IsSmartSearchPickerVisible = false;
            SmartSearchPickerTitle = string.Empty;
            SmartSearchPersonText = string.Empty;
            return;
        }

        var isPair = people.Options.Count == 2;
        foreach (var person in people.Options)
            SmartSearchPeople.Add(new SmartSearchPersonItem(person, person.Name, string.Join(", ", person.Addresses.Take(2)), ReferenceEquals(person, people.Choice?.Person), ChooseSmartSearchPersonCommand));
        SmartSearchPeople.Add(new SmartSearchPersonItem(
            null,
            isPair ? Translator.SmartSearch_Person_Both : Translator.SmartSearch_Person_All,
            isPair ? Translator.SmartSearch_Person_BothDetail : Translator.SmartSearch_Person_AllDetail,
            people.Choice is { Person: null },
            ChooseSmartSearchPersonCommand));

        SmartSearchPickerTitle = string.Format(CultureInfo.CurrentCulture, Translator.SmartSearch_Person_Question, people.Name);
        IsSmartSearchPersonEverybody = people.Choice is { Person: null };
        SmartSearchPersonText = people.Choice is null
            ? string.Empty
            : string.Format(CultureInfo.CurrentCulture, Translator.SmartSearch_Person_Chosen, people.Name,
                people.Choice.Person?.Name ?? string.Format(CultureInfo.CurrentCulture, Translator.SmartSearch_Person_Count, people.Options.Count));
        IsSmartSearchPickerVisible = people.Choice is null;
    }
}
