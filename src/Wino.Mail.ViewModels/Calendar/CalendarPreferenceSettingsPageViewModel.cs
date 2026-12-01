using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.ViewModels.Calendar;

public partial class CalendarPreferenceSettingsPageViewModel : CalendarSettingsSectionViewModelBase
{
    public CalendarEventDisplayModeOption[] EventDisplayModeOptions { get; } =
    [
        new(CalendarEventDisplayMode.Stacked, Translator.CalendarSettings_OverlappingEvents_Stacked, Translator.CalendarSettings_Overlap_StackedDescription),
        new(CalendarEventDisplayMode.Overlapped, Translator.CalendarSettings_Overlap_Cascade, Translator.CalendarSettings_Overlap_CascadeDescription),
        new(CalendarEventDisplayMode.LimitedOverlap, Translator.CalendarSettings_Overlap_Limited, Translator.CalendarSettings_Overlap_LimitedDescription),
        new(CalendarEventDisplayMode.ProtectTitles, Translator.CalendarSettings_Overlap_ProtectTitles, Translator.CalendarSettings_Overlap_ProtectTitlesDescription)
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlapPreviewItems))]
    public partial CalendarEventDisplayModeOption SelectedEventDisplayModeOption { get; set; }

    public CalendarOverlapPreviewItem[] OverlapPreviewItems
    {
        get
        {
            CalendarOverlapInterval[] samples =
            [
                new(0, Guid.Empty, 0, 180),
                new(1, Guid.Empty, 30, 120),
                new(2, Guid.Empty, 30, 90),
                new(3, Guid.Empty, 60, 150)
            ];
            string[] titles = [Translator.CalendarSettings_Overlap_SampleWork, Translator.CalendarSettings_Overlap_SampleMeeting,
                Translator.CalendarSettings_Overlap_SampleCall, Translator.CalendarSettings_Overlap_SampleReview];

            return CalendarEventPlacementCalculator.Calculate(samples, 360, 60, SelectedEventDisplayModeOption?.Mode ?? CalendarEventDisplayMode.Stacked)
                .Select(item => new CalendarOverlapPreviewItem(titles[item.SourceIndex], item.Left, samples[item.SourceIndex].StartMinute,
                    item.Width, samples[item.SourceIndex].EndMinute - samples[item.SourceIndex].StartMinute)).ToArray();
        }
    }

    partial void OnSelectedEventDisplayModeOptionChanged(CalendarEventDisplayModeOption value)
    {
        if (!IsLoaded || value is null)
            return;

        PreferencesService.CalendarEventDisplayMode = value.Mode;
    }

    [ObservableProperty]
    public partial CalendarNewEventBehaviorOption SelectedNewEventBehaviorOption { get; set; }

    [ObservableProperty]
    public partial AccountCalendarViewModel SelectedNewEventCalendar { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShouldShowCalendarStartupAccount))]
    public partial bool IsCalendarAccountsGrouped { get; set; }

    [ObservableProperty]
    public partial MailAccount SelectedCalendarStartupAccount { get; set; }

    [ObservableProperty]
    public partial int CalendarSyncIntervalMinutes { get; set; }

    public ObservableCollection<MailAccount> CalendarStartupAccounts { get; } = [];

    public bool ShouldShowSpecificNewEventCalendar
        => SelectedNewEventBehaviorOption?.Behavior == NewEventButtonBehavior.AlwaysUseSpecificCalendar;

    public bool ShouldShowCalendarStartupAccount => !IsCalendarAccountsGrouped;

    public bool ShowTasksInCalendar
    {
        get => PreferencesService.ShowTasksInCalendar;
        set
        {
            if (PreferencesService.ShowTasksInCalendar == value) return;
            PreferencesService.ShowTasksInCalendar = value;
            OnPropertyChanged();
        }
    }

    public bool IsAgendaPaneEnabled
    {
        get => PreferencesService.IsAgendaPaneEnabled;
        set
        {
            if (PreferencesService.IsAgendaPaneEnabled == value) return;
            PreferencesService.IsAgendaPaneEnabled = value;
            OnPropertyChanged();
        }
    }

    public bool IsWeekNumberEnabled
    {
        get => PreferencesService.IsCalendarWeekNumberEnabled;
        set
        {
            if (PreferencesService.IsCalendarWeekNumberEnabled == value) return;
            PreferencesService.IsCalendarWeekNumberEnabled = value;
            OnPropertyChanged();
        }
    }

    public Task InitializationTask { get; }

    /// <summary>The calendar sync interval is a choice only where the app runs its own timer (not on mobile).</summary>
    public bool IsSyncIntervalAvailable { get; }

    public CalendarPreferenceSettingsPageViewModel(
        IMessenger messenger,
        IPreferencesService preferencesService,
        ICalendarService calendarService,
        IAccountService accountService,
        IPlatformCapabilities platformCapabilities)
        : base(messenger, preferencesService, calendarService, accountService)
    {
        IsSyncIntervalAvailable = SettingAvailability.IsAvailable(PlatformSetting.SyncIntervals, platformCapabilities);
        SelectedEventDisplayModeOption = EventDisplayModeOptions.FirstOrDefault(option => option.Mode == preferencesService.CalendarEventDisplayMode)
            ?? EventDisplayModeOptions[0];

        LoadNewEventBehaviorOptions();
        SelectedNewEventBehaviorOption = GetSelectedNewEventBehaviorOption();
        IsCalendarAccountsGrouped = preferencesService.IsCalendarAccountsGrouped;
        CalendarSyncIntervalMinutes = Math.Max(1, preferencesService.CalendarSyncIntervalMinutes);

        IsLoaded = true;
        InitializationTask = LoadCalendarOptionsAsync();
    }

    partial void OnSelectedNewEventBehaviorOptionChanged(CalendarNewEventBehaviorOption value)
    {
        if (!IsLoaded)
            return;

        OnPropertyChanged(nameof(ShouldShowSpecificNewEventCalendar));
        SaveNewEventBehavior(SelectedNewEventBehaviorOption, SelectedNewEventCalendar);
    }

    partial void OnSelectedNewEventCalendarChanged(AccountCalendarViewModel value)
    {
        if (!IsLoaded)
            return;

        SaveNewEventBehavior(SelectedNewEventBehaviorOption, value);
    }

    partial void OnIsCalendarAccountsGroupedChanged(bool value)
    {
        if (!IsLoaded)
            return;

        PreferencesService.IsCalendarAccountsGrouped = value;
    }

    partial void OnSelectedCalendarStartupAccountChanged(MailAccount value)
    {
        if (!IsLoaded)
            return;

        PreferencesService.CalendarStartupAccountId = value?.Id;
    }

    partial void OnCalendarSyncIntervalMinutesChanged(int value)
    {
        if (!IsLoaded || value < 1)
            return;

        PreferencesService.CalendarSyncIntervalMinutes = value;
    }

    private async Task LoadCalendarOptionsAsync()
    {
        var accounts = await AccountService.GetAccountsAsync().ConfigureAwait(false);
        var orderedAccounts = accounts
            .OrderBy(account => account.Order)
            .ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(account => account.Id)
            .ToList();
        var calendarOptions = new List<AccountCalendarViewModel>();
        var startupAccounts = new List<MailAccount>();

        foreach (var account in orderedAccounts)
        {
            var calendars = await CalendarService.GetAccountCalendarsAsync(account.Id).ConfigureAwait(false);
            // New events cannot be written to read-only calendars, so the New event calendar setting never offers them.
            calendarOptions.AddRange(calendars.Where(calendar => !calendar.IsReadOnly).Select(calendar => new AccountCalendarViewModel(account, calendar)));

            if (GroupedAccountCalendarViewModel.SupportsCalendar(account) && calendars.Count > 0)
                startupAccounts.Add(account);
        }

        await ExecuteUIThread(() =>
        {
            AvailableNewEventCalendars.Clear();
            foreach (var calendar in calendarOptions)
            {
                AvailableNewEventCalendars.Add(calendar);
            }

            CalendarStartupAccounts.Clear();
            foreach (var account in startupAccounts)
            {
                CalendarStartupAccounts.Add(account);
            }

            ApplyStoredNewEventCalendarPreference();
            ApplyStoredCalendarStartupAccountPreference();
        });
    }

    private void ApplyStoredNewEventCalendarPreference()
    {
        var configuredCalendar = ResolveSelectedNewEventCalendar();
        if (PreferencesService.NewEventButtonBehavior == NewEventButtonBehavior.AlwaysUseSpecificCalendar && configuredCalendar == null)
        {
            SelectedNewEventBehaviorOption = NewEventBehaviorOptions.First(option => option.Behavior == NewEventButtonBehavior.AskEachTime);
            SelectedNewEventCalendar = null;
            return;
        }

        SelectedNewEventCalendar = configuredCalendar ?? ResolveFallbackNewEventCalendar();
    }

    private void ApplyStoredCalendarStartupAccountPreference()
    {
        var configuredAccountId = PreferencesService.CalendarStartupAccountId;
        var configuredAccount = configuredAccountId.HasValue
            ? CalendarStartupAccounts.FirstOrDefault(account => account.Id == configuredAccountId.Value)
            : null;
        SelectedCalendarStartupAccount = configuredAccount ?? CalendarStartupAccounts.FirstOrDefault();

        var repairedAccountId = SelectedCalendarStartupAccount?.Id;
        if (PreferencesService.CalendarStartupAccountId != repairedAccountId)
            PreferencesService.CalendarStartupAccountId = repairedAccountId;
    }
}
