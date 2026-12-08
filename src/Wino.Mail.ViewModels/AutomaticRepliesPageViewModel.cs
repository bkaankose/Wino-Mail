#nullable enable
using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AutomaticReplies;
using Wino.Mail.ViewModels.Common;
using Wino.Services.Extensions;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Editor of an account's server-side automatic reply. The form always shows what the server last reported; a save
/// changes nothing in Wino until the server confirmed it, and unsaved edits are dropped when the page is left.
/// </summary>
public partial class AutomaticRepliesPageViewModel : CoreBaseViewModel
{
    private const int AudienceNoneIndex = 0;

    private readonly IAccountService _accountService;
    private readonly IAutomaticReplyService _automaticReplyService;
    private readonly IMailDialogService _dialogService;
    private readonly IPreferencesService _preferencesService;
    private readonly IExternalLauncher? _externalLauncher;

    private AutomaticReplySettings? _loadedSettings;
    private FormState? _loadedForm;
    private bool _isApplyingSettings;

    public AutomaticRepliesPageViewModel(
        IMessenger messenger,
        IAccountService accountService,
        IAutomaticReplyService automaticReplyService,
        IMailDialogService dialogService,
        IPreferencesService preferencesService,
        IExternalLauncher? externalLauncher = null) : base(messenger)
    {
        _accountService = accountService;
        _automaticReplyService = automaticReplyService;
        _dialogService = dialogService;
        _preferencesService = preferencesService;
        _externalLauncher = externalLauncher;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadingText))]
    public partial MailAccount? Account { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNeedsPermissionVisible))]
    [NotifyPropertyChangedFor(nameof(IsPermissionExpiredVisible))]
    [NotifyPropertyChangedFor(nameof(IsManagedOnWebVisible))]
    [NotifyPropertyChangedFor(nameof(IsNotSupportedVisible))]
    [NotifyPropertyChangedFor(nameof(IsFormVisible))]
    [NotifyPropertyChangedFor(nameof(IsLoadingTextVisible))]
    [NotifyCanExecuteChangedFor(nameof(GrantPermissionCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenWebSettingsCommand))]
    public partial AutomaticReplyAvailability? Availability { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingTextVisible))]
    [NotifyPropertyChangedFor(nameof(IsBusyIndicatorVisible))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    [NotifyCanExecuteChangedFor(nameof(GrantPermissionCommand))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusyIndicatorVisible))]
    [NotifyCanExecuteChangedFor(nameof(GrantPermissionCommand))]
    public partial bool IsRequestingPermission { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadErrorVisible))]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSaveErrorVisible))]
    public partial string SaveError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormVisible))]
    public partial bool HasLoaded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormEditable))]
    [NotifyPropertyChangedFor(nameof(AreDetailsEnabled))]
    [NotifyPropertyChangedFor(nameof(IsExternalMessageEnabled))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscardCommand))]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AreDetailsEnabled))]
    [NotifyPropertyChangedFor(nameof(IsExternalMessageEnabled))]
    [NotifyPropertyChangedFor(nameof(IsEmptyMessageCautionVisible))]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsScheduled { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? StartDate { get; set; }

    [ObservableProperty]
    public partial TimeSpan StartTime { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? EndDate { get; set; }

    [ObservableProperty]
    public partial TimeSpan EndTime { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyMessageCautionVisible))]
    public partial string InternalMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExternalMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExternalMessageEnabled))]
    public partial int ExternalAudienceIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FirstSectionHeader))]
    [NotifyPropertyChangedFor(nameof(InternalMessageLabel))]
    public partial bool SupportsExternalAudience { get; set; } = true;

    [ObservableProperty]
    public partial bool SupportsSeparateExternalMessage { get; set; } = true;

    [ObservableProperty]
    public partial bool InternalMessageHadFormatting { get; set; }

    [ObservableProperty]
    public partial bool ExternalMessageHadFormatting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScheduleValidationVisible))]
    public partial string ScheduleValidationMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(DiscardCommand))]
    public partial bool IsDirty { get; set; }

    public bool IsNeedsPermissionVisible => !IsLoading && Availability == AutomaticReplyAvailability.NeedsPermission;

    public bool IsPermissionExpiredVisible => !IsLoading && Availability == AutomaticReplyAvailability.ReauthorizationRequired;

    public bool IsManagedOnWebVisible => Availability == AutomaticReplyAvailability.ManagedOnWeb;

    public bool IsNotSupportedVisible => Availability == AutomaticReplyAvailability.NotSupported;

    public bool IsLoadErrorVisible => !string.IsNullOrEmpty(LoadError);

    public bool IsSaveErrorVisible => !string.IsNullOrEmpty(SaveError);

    public bool IsFormVisible => HasLoaded && Availability == AutomaticReplyAvailability.Available;

    public bool IsLoadingTextVisible => IsLoading && Availability == AutomaticReplyAvailability.Available;

    public bool IsBusyIndicatorVisible => IsLoading || IsRequestingPermission;

    public bool IsFormEditable => !IsSaving;

    public bool AreDetailsEnabled => IsEnabled && !IsSaving;

    public bool IsExternalMessageEnabled => AreDetailsEnabled && ExternalAudienceIndex != AudienceNoneIndex;

    public bool IsEmptyMessageCautionVisible => IsEnabled && string.IsNullOrWhiteSpace(InternalMessage);

    public bool IsScheduleValidationVisible => !string.IsNullOrEmpty(ScheduleValidationMessage);

    public string FirstSectionHeader => SupportsExternalAudience ? Translator.AutomaticReplies_InsideHeader : Translator.AutomaticReplies_MessageHeader;

    public string InternalMessageLabel => SupportsExternalAudience ? Translator.AutomaticReplies_InternalMessageLabel : Translator.AutomaticReplies_SingleMessageLabel;

    public string LoadingText => string.Format(Translator.AutomaticReplies_Loading, Account?.ProviderType == MailProviderType.Exchange ? "Exchange" : "Outlook");

    public string TimeZoneCaption => string.Format(Translator.AutomaticReplies_TimeZoneCaption, TimeZoneInfo.Local.DisplayName);

    public string TimePickerClockIdentifier => _preferencesService.GetCurrentCalendarSettings().DayHeaderDisplayType == DayHeaderDisplayType.TwentyFourHour
        ? "24HourClock"
        : "12HourClock";

    public async Task LoadAsync(object? parameter)
    {
        var accountId = parameter switch
        {
            Guid guid => guid,
            string text when Guid.TryParse(text, out var parsed) => parsed,
            _ => Guid.Empty
        };

        if (accountId == Guid.Empty)
            return;

        var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        if (account == null)
            return;

        await ExecuteUIThread(() => Account = account);
        await LoadFromServerAsync(account).ConfigureAwait(false);
    }

    private async Task LoadFromServerAsync(MailAccount account)
    {
        await ExecuteUIThread(() =>
        {
            IsLoading = true;
            LoadError = string.Empty;
            SaveError = string.Empty;
        });

        try
        {
            var availability = await _automaticReplyService.GetAvailabilityAsync(account).ConfigureAwait(false);
            await ExecuteUIThread(() => Availability = availability);

            if (availability != AutomaticReplyAvailability.Available)
            {
                await ExecuteUIThread(() => HasLoaded = false);
                return;
            }

            var settings = await _automaticReplyService.GetAsync(account).ConfigureAwait(false);
            await ExecuteUIThread(() => ApplySettings(settings));
        }
        catch (Exception ex)
        {
            var availability = await GetAvailabilityAfterFailureAsync(account).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                Availability = availability;
                if (availability == AutomaticReplyAvailability.Available && !HasLoaded)
                    LoadError = ex.Message;
            });
        }
        finally
        {
            await ExecuteUIThread(() => IsLoading = false);
        }
    }

    private async Task<AutomaticReplyAvailability> GetAvailabilityAfterFailureAsync(MailAccount account)
    {
        try
        {
            return await _automaticReplyService.GetAvailabilityAsync(account).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return AutomaticReplyAvailability.Available;
        }
    }

    private void ApplySettings(AutomaticReplySettings settings)
    {
        _isApplyingSettings = true;

        try
        {
            _loadedSettings = settings;

            SupportsExternalAudience = settings.SupportsExternalAudience;
            SupportsSeparateExternalMessage = settings.SupportsExternalAudience && settings.SupportsSeparateExternalMessage;

            IsEnabled = settings.Status != AutomaticReplyStatus.Disabled;
            IsScheduled = settings.Status == AutomaticReplyStatus.Scheduled;
            SetPeriod(settings.ScheduledStartUtc, settings.ScheduledEndUtc);

            InternalMessage = ToEditorText(settings.InternalMessageHtml);
            ExternalMessage = ToEditorText(settings.ExternalMessageHtml);
            InternalMessageHadFormatting = MailHtmlText.HasFormatting(settings.InternalMessageHtml);
            ExternalMessageHadFormatting = MailHtmlText.HasFormatting(settings.ExternalMessageHtml);
            ExternalAudienceIndex = (int)settings.ExternalAudience;

            _loadedForm = CaptureForm();
            HasLoaded = true;
        }
        finally
        {
            _isApplyingSettings = false;
        }

        UpdateDerivedState();
    }

    private void SetPeriod(DateTimeOffset? startUtc, DateTimeOffset? endUtc)
    {
        if (startUtc is { } start && endUtc is { } end)
        {
            var localStart = start.ToLocalTime();
            var localEnd = end.ToLocalTime();
            StartDate = new DateTimeOffset(localStart.Date, localStart.Offset);
            StartTime = localStart.TimeOfDay;
            EndDate = new DateTimeOffset(localEnd.Date, localEnd.Offset);
            EndTime = localEnd.TimeOfDay;
            return;
        }

        StartDate = null;
        EndDate = null;
        StartTime = TimeSpan.Zero;
        EndTime = TimeSpan.Zero;
    }

    private void ApplyDefaultPeriod()
    {
        var now = DateTime.Now;
        var minutes = now.Minute < 30 ? 30 : 60;
        var start = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Local).AddMinutes(minutes);
        var end = start.AddDays(1);

        SetPeriod(new DateTimeOffset(start), new DateTimeOffset(end));
    }

    partial void OnIsScheduledChanged(bool value)
    {
        if (value && !_isApplyingSettings && (StartDate is null || EndDate is null))
            ApplyDefaultPeriod();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (_isApplyingSettings)
            return;

        switch (e.PropertyName)
        {
            case nameof(IsEnabled):
            case nameof(IsScheduled):
            case nameof(StartDate):
            case nameof(StartTime):
            case nameof(EndDate):
            case nameof(EndTime):
            case nameof(InternalMessage):
            case nameof(ExternalMessage):
            case nameof(ExternalAudienceIndex):
                UpdateDerivedState();
                break;
        }
    }

    private void UpdateDerivedState()
    {
        ScheduleValidationMessage = GetScheduleValidationMessage();
        IsDirty = _loadedForm is { } loaded && CaptureForm() != loaded;
        SaveCommand.NotifyCanExecuteChanged();
    }

    private string GetScheduleValidationMessage()
    {
        if (!IsEnabled || !IsScheduled)
            return string.Empty;

        if (GetLocalMoment(StartDate, StartTime) is not { } start || GetLocalMoment(EndDate, EndTime) is not { } end)
            return Translator.AutomaticReplies_EndBeforeStart;

        if (end <= start)
            return Translator.AutomaticReplies_EndBeforeStart;

        return end <= DateTimeOffset.Now ? Translator.AutomaticReplies_EndInPast : string.Empty;
    }

    private static string ToEditorText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        return html.Contains('<') ? MailHtmlText.ToPlainText(html).Trim() : html.ReplaceLineEndings("\n").Trim();
    }

    private static DateTimeOffset? GetLocalMoment(DateTimeOffset? date, TimeSpan time)
    {
        if (date is not { } value)
            return null;

        var local = DateTime.SpecifyKind(value.Date + time, DateTimeKind.Local);
        return new DateTimeOffset(local);
    }

    private FormState CaptureForm()
        => new(
            IsEnabled,
            IsScheduled,
            IsScheduled ? GetLocalMoment(StartDate, StartTime) : null,
            IsScheduled ? GetLocalMoment(EndDate, EndTime) : null,
            InternalMessage ?? string.Empty,
            ExternalMessage ?? string.Empty,
            ExternalAudienceIndex);

    private bool CanSave() => HasLoaded && IsDirty && !IsSaving && string.IsNullOrEmpty(GetScheduleValidationMessage());

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (Account is not { } account || _loadedForm is not { } loaded)
            return;

        var form = CaptureForm();
        var status = !form.IsEnabled
            ? AutomaticReplyStatus.Disabled
            : form.IsScheduled ? AutomaticReplyStatus.Scheduled : AutomaticReplyStatus.AlwaysEnabled;

        var update = new AutomaticReplyUpdate(status)
        {
            ScheduledStartUtc = status == AutomaticReplyStatus.Scheduled ? form.Start?.ToUniversalTime() : null,
            ScheduledEndUtc = status == AutomaticReplyStatus.Scheduled ? form.End?.ToUniversalTime() : null,
            ExternalAudience = SupportsExternalAudience ? (AutomaticReplyExternalAudience)form.ExternalAudienceIndex : null,
            InternalMessageHtml = form.InternalMessage != loaded.InternalMessage ? AutomaticReplyMessageText.ToHtml(form.InternalMessage) : null,
            ExternalMessageHtml = SupportsSeparateExternalMessage && form.ExternalMessage != loaded.ExternalMessage
                ? AutomaticReplyMessageText.ToHtml(form.ExternalMessage)
                : null
        };

        IsSaving = true;
        SaveError = string.Empty;

        try
        {
            var saved = await _automaticReplyService.SaveAsync(account, update).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                ApplySettings(saved);
                _dialogService.InfoBarMessage(Translator.AutomaticReplies_SavedTitle, GetSavedMessage(saved), InfoBarMessageType.Success);
            });
        }
        catch (Exception ex)
        {
            var availability = await GetAvailabilityAfterFailureAsync(account).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                if (availability != AutomaticReplyAvailability.Available)
                {
                    Availability = availability;
                    HasLoaded = false;
                    return;
                }

                SaveError = string.Format(Translator.AutomaticReplies_SaveErrorMessage, ex.Message);
            });
        }
        finally
        {
            await ExecuteUIThread(() => IsSaving = false);
        }
    }

    private static string GetSavedMessage(AutomaticReplySettings settings) => settings.Status switch
    {
        AutomaticReplyStatus.AlwaysEnabled => Translator.AutomaticReplies_SavedOn,
        AutomaticReplyStatus.Scheduled when settings.ScheduledStartUtc is { } start && settings.ScheduledEndUtc is { } end
            => string.Format(
                Translator.AutomaticReplies_SavedScheduled,
                start.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                end.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
        AutomaticReplyStatus.Scheduled => Translator.AutomaticReplies_SavedOn,
        _ => Translator.AutomaticReplies_SavedOff
    };

    private bool CanDiscard() => IsDirty && !IsSaving;

    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void Discard()
    {
        if (_loadedSettings is { } settings)
        {
            SaveError = string.Empty;
            ApplySettings(settings);
        }
    }

    private bool CanRetry() => !IsLoading;

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task RetryAsync()
        => Account is { } account ? LoadFromServerAsync(account) : Task.CompletedTask;

    private bool CanGrantPermission()
        => !IsLoading
           && !IsRequestingPermission
           && Availability is AutomaticReplyAvailability.NeedsPermission or AutomaticReplyAvailability.ReauthorizationRequired;

    [RelayCommand(CanExecute = nameof(CanGrantPermission))]
    private async Task GrantPermissionAsync()
    {
        if (Account is not { } account)
            return;

        IsRequestingPermission = true;
        var granted = false;

        try
        {
            await _automaticReplyService.RequestPermissionAsync(account).ConfigureAwait(false);
            granted = true;
        }
        catch (AccountSetupCanceledException)
        {
        }
        catch (Exception ex)
        {
            await ExecuteUIThread(() => _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error));
        }
        finally
        {
            await ExecuteUIThread(() => IsRequestingPermission = false);
        }

        if (granted)
            await LoadFromServerAsync(account).ConfigureAwait(false);
    }

    private bool CanOpenWebSettings() => Availability == AutomaticReplyAvailability.ManagedOnWeb;

    [RelayCommand(CanExecute = nameof(CanOpenWebSettings))]
    private async Task OpenWebSettingsAsync()
    {
        if (Account is not { } account || _externalLauncher is null || _automaticReplyService.GetWebSettingsUri(account) is not { } uri)
            return;

        await _externalLauncher.LaunchUriAsync(uri).ConfigureAwait(false);
    }

    private sealed record FormState(
        bool IsEnabled,
        bool IsScheduled,
        DateTimeOffset? Start,
        DateTimeOffset? End,
        string InternalMessage,
        string ExternalMessage,
        int ExternalAudienceIndex);
}
