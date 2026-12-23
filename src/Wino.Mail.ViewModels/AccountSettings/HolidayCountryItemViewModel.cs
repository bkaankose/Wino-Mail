#nullable enable
using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Mail.ViewModels.AccountSettings;

/// <summary>One country of the public holiday list and whether the account has its calendar.</summary>
public partial class HolidayCountryItemViewModel(HolidayCountry country) : ObservableObject
{
    public HolidayCountry Country { get; } = country;

    public string Name => Country.DisplayName;

    /// <summary>The added calendar, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    [NotifyPropertyChangedFor(nameof(ActionName))]
    public partial Guid? CalendarId { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    [NotifyPropertyChangedFor(nameof(ActionName))]
    public partial string ErrorText { get; set; } = string.Empty;

    public string ActionText => ErrorText.Length > 0
        ? Translator.AdditionalCalendars_TryAgain
        : CalendarId == null ? Translator.Buttons_Add : Translator.Buttons_Remove;

    /// <summary>The action with the country, for a screen reader that reads the button without its row.</summary>
    public string ActionName => $"{ActionText}, {Name}";
}
