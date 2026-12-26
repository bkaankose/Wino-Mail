using System.Linq;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings.AccountPages;

/// <summary>
/// Add additional calendar (Windows AddCalendarPage): import a calendar file through the open panel, or add and remove
/// a country's public holidays from the searchable list. All rules are in <see cref="AddCalendarPageViewModel"/>.
/// </summary>
public sealed class AddCalendarPageViewController(AddCalendarPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AddCalendarPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _countries = new();
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var importing = Spinner();
        Bind.Bind(vm, nameof(vm.IsImporting), s => s.IsImporting, busy => SetSpinning(importing, busy));
        var choose = Bind.Button(Translator.AdditionalCalendars_ChooseFile, vm.ImportFileCommand);
        // The Windows description names "this PC", so the card has none.
        AddGroup(Translator.AdditionalCalendars_FileHeader,
            Card(Translator.AdditionalCalendars_ImportTitle, null, WinoIconGlyph.DocumentAdd, Row(importing, choose)));

        var failed = InfoBar(WinoInfoBarSeverity.Error, Translator.AdditionalCalendars_ListFailed, null);
        failed.IsClosable = false;
        failed.ActionTitle = Translator.AdditionalCalendars_TryAgain;
        failed.ActionInvoked += (_, _) => { if (vm.LoadCountriesCommand.CanExecute(null)) vm.LoadCountriesCommand.Execute(null); };
        Bind.Visible(failed, vm, nameof(vm.HasCountryListError), s => s.HasCountryListError);

        var loading = Spinner();
        WinoAccessibility.Label(loading, Translator.AdditionalCalendars_HolidaysHeader);
        Bind.Bind(vm, nameof(vm.IsLoadingCountries), s => s.IsLoadingCountries, busy => SetSpinning(loading, busy));

        var search = new NSSearchField { PlaceholderString = Translator.AdditionalCalendars_SearchCountry, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(search, Translator.AdditionalCalendars_SearchCountry);
        EventHandler searchChanged = (_, _) => vm.SearchText = search.StringValue;
        search.Changed += searchChanged;
        Bindings.Own(new SettingsDisposable(() => search.Changed -= searchChanged));
        Bind.Visible(search, vm, nameof(vm.HasCountries), s => s.HasCountries);

        var noCountry = Caption(Translator.AdditionalCalendars_NoCountry);
        Bind.Visible(noCountry, vm, nameof(vm.IsNoCountryFound), s => s.IsNoCountryFound);

        AddGroup(Translator.AdditionalCalendars_HolidaysHeader);
        Add(failed);
        Add(loading);
        Add(search);
        Add(noCountry);
        Add(_countries);
        Bind.Collection(vm.Countries, RebuildCountries);
    }

    private void RebuildCountries()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _countries.Clear();
        foreach (var country in ViewModel.Countries.ToList()) _countries.Add(CountryRow(country, rows));
        _countries.Hidden = _countries.RowCount == 0;
    }

    /// <summary>A country with Add, Remove or Try again, and a spinner while its calendar changes.</summary>
    private WinoSettingsCard CountryRow(HolidayCountryItemViewModel country, SettingsBinder rows)
    {
        var spinner = Spinner();
        var action = rows.Button(country.ActionText, () => ViewModel.ToggleCountryCommand.Execute(country));
        action.WidthAnchor.ConstraintGreaterThanOrEqualTo(96).Active = true;
        var card = Card(country.Name, null, WinoIconGlyph.None, Row(spinner, action));
        rows.Bind(country, nameof(country.ActionText), c => c.ActionText, text => action.Title = text);
        rows.Bind(country, nameof(country.ActionName), c => c.ActionName, name => WinoAccessibility.Label(action, name));
        rows.Bind(country, nameof(country.ErrorText), c => c.ErrorText, text => card.Description = text.Length == 0 ? null : text);
        rows.Bind(country, nameof(country.IsBusy), c => c.IsBusy, busy =>
        {
            action.Enabled = !busy;
            SetSpinning(spinner, busy);
        });
        return card;
    }

    private static NSProgressIndicator Spinner() => new()
    {
        Style = NSProgressIndicatorStyle.Spinning,
        ControlSize = NSControlSize.Small,
        Indeterminate = true,
        Hidden = true,
        TranslatesAutoresizingMaskIntoConstraints = false
    };

    private static void SetSpinning(NSProgressIndicator spinner, bool spinning)
    {
        spinner.Hidden = !spinning;
        if (spinning) spinner.StartAnimation(null); else spinner.StopAnimation(null);
    }
}
