using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Add additional calendar (Windows AddCalendarPage): import a calendar file through the document picker, or add and
/// remove a country's public holidays from the searchable list. All rules are in <see cref="AddCalendarPageViewModel"/>.
/// </summary>
public sealed class AddCalendarPageViewController(AddCalendarPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AddCalendarPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _countries = new();
    private BindingScope? _countryScope;
    private bool _countriesPending;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var import = CommandRow(Translator.AdditionalCalendars_ImportTitle, vm.ImportFileCommand);
        var importSpinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true, TranslatesAutoresizingMaskIntoConstraints = false };
        import.Trailing = importSpinner;
        Bind.Bind(vm, nameof(vm.IsImporting), s => s.IsImporting, busy => { if (busy) importSpinner.StartAnimating(); else importSpinner.StopAnimating(); });
        AddSection(Translator.AdditionalCalendars_FileHeader, null, import);

        var search = new UISearchBar
        {
            SearchBarStyle = UISearchBarStyle.Minimal,
            Placeholder = Translator.AdditionalCalendars_SearchCountry,
            AccessibilityLabel = Translator.AdditionalCalendars_SearchCountry,
            AutocorrectionType = UITextAutocorrectionType.No,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        EventHandler<UISearchBarTextChangedEventArgs> changed = (_, args) => vm.SearchText = args.SearchText ?? string.Empty;
        search.TextChanged += changed;
        search.SearchButtonClicked += (_, _) => search.ResignFirstResponder();
        Bindings.Own(new ActionDisposable(() => search.TextChanged -= changed));

        var loading = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { TranslatesAutoresizingMaskIntoConstraints = false };
        loading.StartAnimating();
        var loadingRow = new WinoSettingsRow(Translator.AdditionalCalendars_HolidaysHeader) { Trailing = loading };
        var failed = new WinoSettingsRow(Translator.AdditionalCalendars_ListFailed);
        var retry = CommandRow(Translator.AdditionalCalendars_TryAgain, vm.LoadCountriesCommand);
        var state = AddSection(Translator.AdditionalCalendars_HolidaysHeader, null, loadingRow, failed, retry);
        void ApplyState()
        {
            loadingRow.Hidden = !vm.IsLoadingCountries;
            failed.Hidden = retry.Hidden = vm.IsLoadingCountries || !vm.HasCountryListError;
            state.Hidden = loadingRow.Hidden && failed.Hidden;
            search.Hidden = !vm.HasCountries;
            _countries.Hidden = !vm.HasCountries;
            _countries.Title = state.Hidden ? Translator.AdditionalCalendars_HolidaysHeader : null;
            _countries.Footer = vm.IsNoCountryFound ? Translator.AdditionalCalendars_NoCountry : null;
        }
        Bind.Bind(vm, nameof(vm.IsLoadingCountries), s => s.IsLoadingCountries, _ => ApplyState());
        Bind.Bind(vm, nameof(vm.HasCountryListError), s => s.HasCountryListError, _ => ApplyState());
        Bind.Bind(vm, nameof(vm.HasCountries), s => s.HasCountries, _ => ApplyState());
        Bind.Bind(vm, nameof(vm.IsNoCountryFound), s => s.IsNoCountryFound, _ => ApplyState());

        Add(search);
        Add(_countries);
        // The search refills the list one country at a time; the rows are built once per change of the list.
        System.Collections.Specialized.NotifyCollectionChangedEventHandler changedCountries = (_, _) => ScheduleCountries();
        vm.Countries.CollectionChanged += changedCountries;
        Bindings.Own(new ActionDisposable(() => vm.Countries.CollectionChanged -= changedCountries));
        RebuildCountries();
    }

    private void ScheduleCountries()
    {
        if (_countriesPending) return;
        _countriesPending = true;
        BeginInvokeOnMainThread(() =>
        {
            _countriesPending = false;
            if (!Bindings.IsDisposed) RebuildCountries();
        });
    }

    /// <summary>One row per country: its name and Add, Remove or Try again at the trailing edge, a spinner while it changes.</summary>
    private void RebuildCountries()
    {
        _countryScope?.Dispose();
        _countryScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_countryScope);
        _countries.Clear();

        foreach (var country in ViewModel.Countries.ToList())
        {
            var row = new WinoSettingsRow(country.Name);
            var button = SettingsBinder.CreateButton(country.ActionText);
            button.SetContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
            button.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
            button.PrimaryActionTriggered += (_, _) => ViewModel.ToggleCountryCommand.Execute(country);
            var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true, TranslatesAutoresizingMaskIntoConstraints = false };
            var trailing = WinoLayout.HStack(8, spinner, button);
            trailing.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
            row.Trailing = trailing;
            void Apply()
            {
                var configuration = button.Configuration;
                if (configuration is not null)
                {
                    configuration.Title = country.ActionText;
                    button.Configuration = configuration;
                }
                else
                {
                    button.SetTitle(country.ActionText, UIControlState.Normal);
                }
                button.AccessibilityLabel = country.ActionName;
                button.Enabled = !country.IsBusy;
                if (country.IsBusy) spinner.StartAnimating(); else spinner.StopAnimating();
                row.Subtitle = country.ErrorText.Length == 0 ? null : country.ErrorText;
            }
            rows.Bind(country, nameof(country.ActionText), c => c.ActionText, _ => Apply());
            rows.Bind(country, nameof(country.IsBusy), c => c.IsBusy, _ => Apply());
            _countries.Add(row);
        }
    }
}
