using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings.Accounts;

/// <summary>
/// Add additional calendar (Windows AddCalendarPage): import a calendar file, or add and remove the public holidays of a
/// country from a searchable list. The parameter is the account id.
/// </summary>
internal sealed class AddCalendarPage(AddCalendarPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<AddCalendarPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    // A list of our own, as in RemoteContentRulesPage: a search only takes out and re-inserts rows, and a long list is
    // built a screenful per main-loop turn. The ViewModel reuses the countries across searches.
    private const int RowsPerTurn = 24;
    private const int ActionWidth = 96;

    private readonly Gtk.ListBox _countries = Gtk.ListBox.New();
    private readonly List<HolidayCountryItemViewModel> _shown = [];
    private readonly Dictionary<HolidayCountryItemViewModel, Adw.ActionRow> _rows = new(ReferenceEqualityComparer.Instance);
    private MainLoop.Coalescer? _continue;

    public string? PageTitle => Translator.AdditionalCalendars_Title;

    public string? PageDescription => Translator.AdditionalCalendars_Description;

    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var import = WinoSettingsRows.Action(Translator.AdditionalCalendars_ImportTitle, Translator.AdditionalCalendars_ImportDescription, WinoIconGlyph.DocumentAdd);
        var importing = WinoA11y.Label(Adw.Spinner.New(), Translator.AdditionalCalendars_ImportTitle);
        Settings.Visible(WinoSettingsRows.Suffix(import, importing), vm, nameof(vm.IsImporting), static s => s.IsImporting);
        import.SetActivatableWidget(WinoSettingsRows.Suffix(import, Settings.Button(Translator.AdditionalCalendars_ChooseFile, vm.ImportFileCommand)));
        AddGroup(Translator.AdditionalCalendars_FileHeader, import);

        var holidays = AddGroup(Translator.AdditionalCalendars_HolidaysHeader);
        holidays.HidesWhenEmpty = false;

        var error = new WinoInfoBar(WinoInfoBarSeverity.Error, Translator.AdditionalCalendars_ListFailed)
        {
            IsClosable = false,
            ActionTitle = Translator.AdditionalCalendars_TryAgain
        };
        Settings.Own(error);
        error.ActionInvoked += _ =>
        {
            if (vm.LoadCountriesCommand.CanExecute(null)) vm.LoadCountriesCommand.Execute(null);
        };
        Settings.Bind(vm, nameof(vm.HasCountryListError), static s => s.HasCountryListError, failed => error.IsOpen = failed);
        holidays.Root.Add(error.Root);

        var loading = WinoA11y.Label(Adw.Spinner.New(), Translator.AdditionalCalendars_HolidaysHeader);
        loading.SetSizeRequest(32, 32);
        loading.SetHalign(Gtk.Align.Center);
        loading.SetMarginTop(24);
        loading.SetMarginBottom(24);
        Settings.Visible(loading, vm, nameof(vm.IsLoadingCountries), static s => s.IsLoadingCountries);
        holidays.Root.Add(loading);

        var search = Gtk.SearchEntry.New();
        search.SetPlaceholderText(Translator.AdditionalCalendars_SearchCountry);
        WinoA11y.Label(search, Translator.AdditionalCalendars_SearchCountry);
        search.SetText(vm.SearchText);
        Settings.Own(GtkSignals.OnChanged(search, () => vm.SearchText = search.GetText()));
        Settings.Visible(search, vm, nameof(vm.HasCountries), static s => s.HasCountries);
        holidays.Root.Add(search);

        var noCountry = WinoSettingsRows.Caption(Translator.AdditionalCalendars_NoCountry);
        noCountry.SetMarginTop(12);
        Settings.Visible(noCountry, vm, nameof(vm.IsNoCountryFound), static s => s.IsNoCountryFound);
        holidays.Root.Add(noCountry);

        _countries.AddCssClass("boxed-list");
        _countries.SetSelectionMode(Gtk.SelectionMode.None);
        _countries.SetMarginTop(12);
        _countries.SetVisible(false);
        WinoA11y.Label(_countries, Translator.AdditionalCalendars_HolidaysHeader);
        holidays.Root.Add(_countries);
        _continue = new MainLoop.Coalescer(Rebuild);
        Settings.Own(_continue);
        Settings.Collection(vm.Countries, Rebuild);
    }

    private void Rebuild()
    {
        if (IsReleased) return;
        var target = ViewModel.Countries.ToList();
        var keep = new HashSet<HolidayCountryItemViewModel>(target, ReferenceEqualityComparer.Instance);
        for (var index = _shown.Count - 1; index >= 0; index--)
        {
            if (keep.Contains(_shown[index])) continue;
            _countries.Remove(_rows[_shown[index]]);
            _shown.RemoveAt(index);
        }

        // Every search keeps the order of the full list, so a shown row never has to move.
        var created = 0;
        for (var index = 0; index < target.Count; index++)
        {
            var country = target[index];
            if (index < _shown.Count && ReferenceEquals(_shown[index], country)) continue;
            if (!_rows.TryGetValue(country, out var row))
            {
                if (created == RowsPerTurn)
                {
                    _continue?.Request();
                    break;
                }
                row = _rows[country] = CountryRow(country);
                created++;
            }
            _countries.Insert(row, index);
            _shown.Insert(index, country);
        }

        _countries.SetVisible(_shown.Count > 0);
    }

    private Adw.ActionRow CountryRow(HolidayCountryItemViewModel country)
    {
        var row = WinoSettingsRows.Action(country.Name);
        var busy = WinoA11y.Label(Adw.Spinner.New(), country.Name);
        Settings.Visible(WinoSettingsRows.Suffix(row, busy), country, nameof(country.IsBusy), static s => s.IsBusy);
        // The button stays sensitive while busy, so it keeps the focus; the ViewModel ignores a second press.
        var action = WinoSettingsRows.Suffix(row, Settings.Button(country.ActionText, ViewModel.ToggleCountryCommand, () => country));
        action.SetSizeRequest(ActionWidth, -1);
        Settings.Bind(country, nameof(country.ActionName), static s => s.ActionName, name =>
        {
            action.SetLabel(country.ActionText);
            WinoA11y.Rename(action, name);
        });
        Settings.Bind(country, nameof(country.ErrorText), static s => s.ErrorText, error =>
        {
            row.SetSubtitle(error);
            WinoA11y.Description(action, error);
        });
        return row;
    }
}
