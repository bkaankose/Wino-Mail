using System.ComponentModel;
using Android.Views;
using Android.Widget;
using Google.Android.Material.ProgressIndicator;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// Add additional calendar (Windows AddCalendarPage): import a calendar file through the system file picker, then the
/// public holiday list with a search field and one switch row per country that adds or removes its calendar.
/// </summary>
public sealed class AddCalendarPageFragment : SettingsPageFragment<AddCalendarPageViewModel>, ISettingsPageTitleSource
{
    private WinoSettingsGroup? _countries;
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    public string? PageTitle => Translator.AdditionalCalendars_Title;

    protected override bool ShowsPageDescription => false;

    protected override void BuildPage()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _rowScope?.Dispose()));

        var importing = Spinner();
        var import = CommandCard(Translator.AdditionalCalendars_ImportTitle, null, WinoIconGlyph.DocumentAdd, vm.ImportFileCommand);
        import.Content = importing;
        Bind.Visible(importing, vm, nameof(vm.IsImporting), s => s.IsImporting);
        AddGroup(Translator.AdditionalCalendars_FileHeader, import);

        var error = InfoBar(WinoInfoBarSeverity.Error, Translator.AdditionalCalendars_ListFailed, null);
        error.IsClosable = false;
        error.ActionTitle = Translator.AdditionalCalendars_TryAgain;
        EventHandler retry = (_, _) => vm.LoadCountriesCommand.Execute(null);
        error.ActionInvoked += retry;
        Bindings.Own(new ActionDisposable(() => error.ActionInvoked -= retry));
        Add(error);
        Bind.Bind(vm, nameof(vm.HasCountryListError), s => s.HasCountryListError, open => error.IsOpen = open);

        var loading = new CircularProgressIndicator(Ctx) { Indeterminate = true };
        var loadingHost = new FrameLayout(Ctx);
        int gap = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_2xl);
        loadingHost.SetPadding(0, gap, 0, gap);
        loadingHost.AddView(loading, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        Bind.Visible(Add(loadingHost), vm, nameof(vm.IsLoadingCountries), s => s.IsLoadingCountries);

        // Inline, not a row that opens a page: the list filters while typing.
        var search = Bind.TextField(vm, nameof(vm.SearchText), s => s.SearchText, (s, v) => s.SearchText = v, Translator.AdditionalCalendars_SearchCountry);
        Bind.Visible(Add(search), vm, nameof(vm.HasCountries), s => s.HasCountries);

        var noCountry = Group(null, Card(Translator.AdditionalCalendars_NoCountry, null));
        Bind.Visible(Add(Hosted(noCountry)), vm, nameof(vm.IsNoCountryFound), s => s.IsNoCountryFound);

        _countries = Add(Group(Translator.AdditionalCalendars_HolidaysHeader));
        Bind.Collection(vm.Countries, QueueRebuild);
    }

    private ProgressBar Spinner()
    {
        var spinner = new CircularProgressIndicator(Ctx) { Indeterminate = true, IndicatorSize = WinoTokens.Px(Ctx, Resource.Dimension.wino_glyph_m) };
        spinner.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
        return spinner;
    }

    /// <summary>A plain column that carries a group's visibility; the group hides itself when its rows are hidden.</summary>
    private LinearLayout Hosted(View group)
    {
        var host = new LinearLayout(Ctx) { Orientation = Orientation.Vertical };
        host.AddView(group, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return host;
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        Page.Post(() =>
        {
            _rebuildQueued = false;
            if (!Bindings.IsDisposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        if (_countries is null) return;
        _rowScope?.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        _countries.Clear();
        foreach (var country in VM.Countries.ToList()) _countries.Add(CountryCard(rows, country));
        _countries.Visibility = _countries.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }

    /// <summary>A switch row: on while the account has the country's calendar. A failed change puts the switch back.</summary>
    private WinoSettingsCard CountryCard(SettingsBinder rows, HolidayCountryItemViewModel country)
    {
        var toggle = rows.Switch(country, nameof(country.CalendarId), s => s.CalendarId is not null, (s, on) =>
        {
            if (on != (s.CalendarId is not null)) VM.ToggleCountryCommand.Execute(s);
        }, country.Name);
        var busy = Spinner();
        var trailing = new LinearLayout(Ctx) { Orientation = Orientation.Horizontal };
        trailing.SetGravity(GravityFlags.CenterVertical);
        trailing.AddView(busy, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginEnd = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_m)
        });
        trailing.AddView(toggle);
        var card = Card(country.Name, null, WinoIconGlyph.None, trailing);
        rows.Bind(country, nameof(country.ErrorText), s => s.ErrorText, text => card.Description = string.IsNullOrEmpty(text) ? null : text);
        rows.Bind(country, nameof(country.IsBusy), s => s.IsBusy, isBusy =>
        {
            busy.Visibility = isBusy ? ViewStates.Visible : ViewStates.Gone;
            toggle.Enabled = !isBusy;
            if (!isBusy) toggle.Checked = country.CalendarId is not null;
        });
        return card;
    }
}
