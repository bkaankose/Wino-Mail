#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.ViewModels.AccountSettings;

/// <summary>Adds a calendar to one account from a file on the device or from the list of public holidays.</summary>
public partial class AddCalendarPageViewModel : CoreBaseViewModel
{
    private readonly IAdditionalCalendarService _additionalCalendars;
    private readonly IMailDialogService _dialogService;
    private readonly IWinoLogger _logger;
    private readonly List<HolidayCountryItemViewModel> _countries = [];

    private Guid _accountId;
    private CancellationTokenSource? _loadCancellation;

    public AddCalendarPageViewModel(
        IMessenger messenger,
        IAdditionalCalendarService additionalCalendars,
        IMailDialogService dialogService,
        IWinoLogger logger) : base(messenger)
    {
        _additionalCalendars = additionalCalendars;
        _dialogService = dialogService;
        _logger = logger;
    }

    /// <summary>The countries that match <see cref="SearchText"/>.</summary>
    public ObservableCollection<HolidayCountryItemViewModel> Countries { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsImportIdle))]
    [NotifyCanExecuteChangedFor(nameof(ImportFileCommand))]
    public partial bool IsImporting { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingCountries { get; set; }

    [ObservableProperty]
    public partial bool HasCountryListError { get; set; }

    [ObservableProperty]
    public partial bool HasCountries { get; set; }

    [ObservableProperty]
    public partial bool IsNoCountryFound { get; set; }

    public bool IsImportIdle => !IsImporting;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        if (parameters is not Guid accountId)
            return;

        _accountId = accountId;
        await LoadCountriesAsync();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        _loadCancellation?.Cancel();
        base.OnNavigatedFrom(mode, parameters);
    }

    [RelayCommand]
    private async Task LoadCountriesAsync()
    {
        _loadCancellation?.Cancel();
        var cancellation = _loadCancellation = new CancellationTokenSource();

        // The page can be shown again with its old list; only what the server answers now is offered.
        _countries.Clear();
        HasCountries = false;
        ApplySearch();

        HasCountryListError = false;
        IsLoadingCountries = true;

        try
        {
            var countries = await _additionalCalendars.GetHolidayCountriesAsync(cancellation.Token);
            var added = await _additionalCalendars.GetAddedHolidayCalendarsAsync(_accountId);

            await ExecuteUIThread(() =>
            {
                if (cancellation.IsCancellationRequested)
                    return;

                _countries.Clear();
                _countries.AddRange(countries.Select(country => new HolidayCountryItemViewModel(country)
                {
                    CalendarId = added.TryGetValue(country.Code, out var calendarId) ? calendarId : null
                }));

                HasCountries = _countries.Count > 0;
                ApplySearch();
            });
        }
        catch (Exception ex)
        {
            if (cancellation.IsCancellationRequested)
                return;

            Serilog.Log.Information("Could not load the holiday calendar list: {Reason}", ex.Message);
            await ExecuteUIThread(() => HasCountryListError = true);
        }
        finally
        {
            await ExecuteUIThread(() =>
            {
                if (ReferenceEquals(_loadCancellation, cancellation))
                    IsLoadingCountries = false;
            });
        }
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    private void ApplySearch()
    {
        var search = SearchText?.Trim() ?? string.Empty;
        var compare = CultureInfo.CurrentCulture.CompareInfo;

        Countries.Clear();

        foreach (var country in _countries)
        {
            if (search.Length == 0 || compare.IndexOf(country.Name, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                Countries.Add(country);
        }

        IsNoCountryFound = _countries.Count > 0 && Countries.Count == 0;
    }

    /// <summary>Adds the country's calendar, or removes it when the account already has it.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleCountryAsync(HolidayCountryItemViewModel? item)
    {
        if (item == null || item.IsBusy)
            return;

        item.IsBusy = true;
        item.ErrorText = string.Empty;

        var calendarId = item.CalendarId;
        var errorText = string.Empty;

        try
        {
            if (calendarId is { } addedId)
            {
                await _additionalCalendars.RemoveCalendarAsync(addedId);
                calendarId = null;
            }
            else
            {
                calendarId = (await _additionalCalendars.AddHolidayCalendarAsync(_accountId, item.Country)).Id;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Could not change the holiday calendar of {Country}", item.Country.Code);
            errorText = calendarId == null ? Translator.AdditionalCalendars_AddFailed : Translator.AdditionalCalendars_RemoveFailed;
        }

        await ExecuteUIThread(() =>
        {
            item.CalendarId = calendarId;
            item.ErrorText = errorText;
            item.IsBusy = false;
        });
    }

    [RelayCommand(CanExecute = nameof(IsImportIdle))]
    private async Task ImportFileAsync()
    {
        try
        {
            var files = await _dialogService.PickFilesAsync(".ics", ".ical");
            if (files?.FirstOrDefault() is not { } picked)
                return;

            IsImporting = true;
            var file = await _additionalCalendars.ReadCalendarFileAsync(picked.FileName, picked.Data);

            // The dialog replaces the progress ring; the file is stored after it.
            IsImporting = false;
            if (await _dialogService.ShowImportCalendarDialogAsync(file.SuggestedName) is not { } choice)
                return;

            IsImporting = true;
            await _additionalCalendars.ImportCalendarFileAsync(_accountId, file, choice);

            // The account's calendar page lists the new calendar.
            await ExecuteUIThread(() => Messenger.Send(new BackBreadcrumNavigationRequested()));
        }
        catch (CalendarFileException ex)
        {
            Serilog.Log.Information(ex.InnerException, "A calendar file was refused. Empty: {IsEmpty}", ex.IsEmpty);
            ShowImportError(ex.IsEmpty ? Translator.AdditionalCalendars_FileEmpty : Translator.AdditionalCalendars_FileInvalid);
        }
        catch (Exception ex)
        {
            _logger.CaptureException(ex, nameof(AddCalendarPageViewModel));
            ShowImportError(ex.Message);
        }
        finally
        {
            await ExecuteUIThread(() => IsImporting = false);
        }
    }

    private void ShowImportError(string message)
        => _dialogService.InfoBarMessage(Translator.AdditionalCalendars_ImportFailedTitle, message, InfoBarMessageType.Error);
}
