using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Platform;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Attachments;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Requests;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.Common;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Calendar;

public partial class EventDetailsPageViewModel : CalendarBaseViewModel,
    IRecipient<PreferenceChangedMessage>
{
    private readonly ICalendarService _calendarService;
    private readonly IExternalLauncher _externalLauncher;
    private readonly ILinkBrowserService _linkBrowserService;
    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly IPreferencesService _preferencesService;
    private readonly IMailDialogService _dialogService;
    private readonly WinoRequestCoordinator _requestCoordinator;
    private readonly INavigationService _navigationService;
    private readonly IUnderlyingThemeService _underlyingThemeService;
    private readonly INotificationBuilder _notificationBuilder;
    private readonly IContactService _contactService;
    private readonly IAttachmentFileService _attachmentFileService;
    private readonly ICalendarCapabilityService _calendarCapabilityService;
    private readonly CoalescedRefresh _calendarSettingsRefresh;

    // The calendar whose capabilities are loaded or loading; a late answer for another one is ignored.
    private Guid _capabilityCalendarId;
    private int _capabilityRequestVersion;
    private CalendarCapabilities _calendarCapabilities = CalendarCapabilities.None;

    private CalendarSettings _currentSettings;

    public CalendarSettings CurrentSettings
    {
        get => _currentSettings;
        private set => SetProperty(ref _currentSettings, value);
    }

    public IExternalLauncher ExternalLauncher => _externalLauncher;

    /// <summary>Opens a link from the event description in the browser chosen for the calendar's account.</summary>
    public Task<PlatformOperationResult> OpenLinkAsync(Uri uri)
        => _linkBrowserService?.OpenLinkAsync(uri, CurrentEvent?.AssignedCalendar?.AccountId) ?? _externalLauncher.LaunchUriAsync(uri);
    public bool LastMutationSucceeded { get; private set; }

    /// <summary>
    /// False keeps the page open after Save instead of navigating back to the calendar
    /// (the Mac details pane and pop-out window). Windows keeps the default.
    /// </summary>
    public bool NavigatesBackAfterSave { get; set; } = true;

    /// <summary>
    /// False stops this page from navigating the shell at all (the Mac pop-out window, which is not the shell).
    /// </summary>
    public bool CanNavigateShell { get; set; } = true;

    [ObservableProperty]
    public partial bool IsDarkWebviewRenderer { get; set; }

    public ObservableCollection<CalendarAttachmentViewModel> Attachments { get; } = new ObservableCollection<CalendarAttachmentViewModel>();

    public IPreferencesService PreferencesService => _preferencesService;

    /// <summary>
    /// Returns true if the current event has attachments.
    /// </summary>
    public bool HasAttachments => Attachments.Count > 0;

    #region Details

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanViewSeries))]
    [NotifyPropertyChangedFor(nameof(CanEditSeries))]
    [NotifyPropertyChangedFor(nameof(IsCurrentUserOrganizer))]
    [NotifyPropertyChangedFor(nameof(CurrentRsvpText))]
    [NotifyPropertyChangedFor(nameof(CurrentRsvpStatus))]
    public partial CalendarItemViewModel CurrentEvent { get; set; }

    partial void OnCurrentEventChanged(CalendarItemViewModel value)
    {
        RefreshCapabilitiesForCurrentEvent(value);
        BeginLinkedItemsLoad(value);

        // Read-only also depends on the event's own calendar, not only the capabilities.
        NotifyCapabilityPropertiesChanged();

        // Notify the view to re-render the description
        Messenger.Send(new CalendarDescriptionRenderingRequested());
    }

    /// <summary>
    /// What the event's calendar can do. Holds the provider's fixed set until the capability
    /// service answers, and <see cref="CalendarCapabilities.None"/> without an event.
    /// </summary>
    public CalendarCapabilities CalendarCapabilities
    {
        get => _calendarCapabilities;
        private set
        {
            if (SetProperty(ref _calendarCapabilities, value ?? CalendarCapabilities.None))
                NotifyCapabilityPropertiesChanged();
        }
    }

    /// <summary>Completes when the capabilities of the current event's calendar are loaded.</summary>
    public Task CapabilityLoadTask { get; private set; } = Task.CompletedTask;

    public bool IsCalendarReadOnly => CalendarCapabilities.IsReadOnly || CurrentEvent?.AssignedCalendar?.IsReadOnly == true;

    /// <summary>Accept, Tentative and Decline are offered; a read-only calendar refuses them.</summary>
    public bool CanRespondToInvitation => CurrentEvent != null && !IsCalendarReadOnly;

    public bool SendsInvitations => CalendarCapabilities.SendsInvitations;

    /// <summary>The server stores a response but does not deliver it to the organizer.</summary>
    public bool HasResponseNotSentWarning => CalendarCapabilities.Source == CalendarCapabilitySource.CalDav && !SendsInvitations;

    public string ResponseNotSentText => HasResponseNotSentWarning ? Translator.CalendarCapability_ResponseNotSent : string.Empty;

    private void RefreshCapabilitiesForCurrentEvent(CalendarItemViewModel value)
    {
        var calendarId = value?.CalendarItem?.CalendarId ?? Guid.Empty;

        // Optimistic updates replace the item view model often; the calendar rarely changes.
        if (calendarId == _capabilityCalendarId && calendarId != Guid.Empty)
            return;

        var requestVersion = ++_capabilityRequestVersion;
        _capabilityCalendarId = calendarId;

        if (calendarId == Guid.Empty)
        {
            CalendarCapabilities = CalendarCapabilities.None;
            CapabilityLoadTask = Task.CompletedTask;
            return;
        }

        CalendarCapabilities = CalendarCapabilityPresenter.GetFallback(value.AssignedCalendar?.MailAccount, null);
        CapabilityLoadTask = _calendarCapabilityService == null
            ? Task.CompletedTask
            : LoadCapabilitiesAsync(calendarId, requestVersion);
    }

    private async Task LoadCapabilitiesAsync(Guid calendarId, int requestVersion)
    {
        CalendarCapabilities capabilities;

        try
        {
            capabilities = await _calendarCapabilityService.GetCalendarCapabilitiesAsync(calendarId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not load the capabilities of calendar {CalendarId}", calendarId);
            return;
        }

        await ExecuteUIThread(() =>
        {
            if (requestVersion != _capabilityRequestVersion || calendarId != _capabilityCalendarId)
                return;

            if (capabilities != null && capabilities.Source != CalendarCapabilitySource.None)
                CalendarCapabilities = capabilities;
        }).ConfigureAwait(false);
    }

    private void NotifyCapabilityPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsCalendarReadOnly));
        OnPropertyChanged(nameof(CanEditEvent));
        OnPropertyChanged(nameof(CanEditEventSeries));
        OnPropertyChanged(nameof(EditEventText));
        OnPropertyChanged(nameof(CanRespondToInvitation));
        OnPropertyChanged(nameof(SendsInvitations));
        OnPropertyChanged(nameof(HasResponseNotSentWarning));
        OnPropertyChanged(nameof(ResponseNotSentText));
    }

    [ObservableProperty]
    public partial CalendarItemViewModel SeriesParent { get; set; }
    [ObservableProperty]
    public partial List<Reminder> Reminders { get; set; }

    public ObservableCollection<ReminderOption> ReminderOptions { get; } = new ObservableCollection<ReminderOption>();

    /// <summary>
    /// Returns true if the event is part of a recurring series (as a child occurrence).
    /// Used to enable "View Series" functionality.
    /// </summary>
    public bool CanViewSeries => CurrentEvent?.IsRecurringChild ?? false;

    /// <summary>
    /// Returns true if the "Edit Series" button should be visible.
    /// Only visible for child occurrences of recurring events, not for master events or single events.
    /// </summary>
    public bool CanEditSeries => CurrentEvent?.IsRecurringChild ?? false;

    public bool CanEditEvent => CurrentEvent?.CalendarItem is CalendarItem item && !IsCalendarReadOnly && item.CanChangeStartAndEndDate;

    public bool CanEditEventSeries => CanEditEvent && CurrentEvent.IsRecurringChild;

    public string EditEventText => CurrentEvent?.IsRecurringChild == true
        ? Translator.CalendarEventDetails_EditOccurrence
        : Translator.CalendarEventDetails_Edit;

    /// <summary>
    /// Returns true if the current user is the organizer of the event.
    /// Used to determine if the user can invite attendees or modify the event.
    /// </summary>
    public bool IsCurrentUserOrganizer => CurrentEvent?.Attendees?.Any(a => a.IsOrganizer) ?? true;

    #endregion

    #region Show As Options

    public ObservableCollection<ShowAsOption> ShowAsOptions { get; } = new ObservableCollection<ShowAsOption>();

    [ObservableProperty]
    public partial ShowAsOption SelectedShowAsOption { get; set; }

    #endregion

    #region RSVP Panel

    [ObservableProperty]
    public partial bool IsRsvpPanelVisible { get; set; }

    public bool IncludeRsvpMessage => !string.IsNullOrEmpty(RsvpMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IncludeRsvpMessage))]
    public partial string RsvpMessage { get; set; } = string.Empty;

    public ObservableCollection<RsvpStatusOption> RsvpStatusOptions { get; } = new ObservableCollection<RsvpStatusOption>();

    public CalendarItemStatus CurrentRsvpStatus
    {
        get
        {
            return CurrentEvent?.CalendarItem?.Status ?? CalendarItemStatus.NotResponded;
        }
    }

    public string CurrentRsvpText
    {
        get
        {
            if (CurrentEvent?.CalendarItem == null) return Translator.CalendarEventResponse_Accept;

            return CurrentEvent.CalendarItem.Status switch
            {
                CalendarItemStatus.Accepted => Translator.CalendarEventResponse_AcceptedResponse,
                CalendarItemStatus.Tentative => Translator.CalendarEventResponse_TentativeResponse,
                CalendarItemStatus.Cancelled => Translator.CalendarEventResponse_DeclinedResponse,
                CalendarItemStatus.NotResponded => Translator.CalendarEventResponse_NotResponded,
                _ => Translator.CalendarEventResponse_NotResponded
            };
        }
    }

    #endregion

    private readonly ISynchronizationManager _synchronizationManager;

    public EventDetailsPageViewModel(IMessenger messenger, ISynchronizationManager synchronizationManager, ICalendarService calendarService,
                                     IExternalLauncher externalLauncher,
                                     IPreferencesService preferencesService,
                                     IMailDialogService dialogService,
                                     WinoRequestCoordinator requestCoordinator,
                                     INavigationService navigationService,
                                     INotificationBuilder notificationBuilder,
                                     IUnderlyingThemeService underlyingThemeService,
                                     IContactService contactService,
                                     IApplicationConfiguration applicationConfiguration,
                                     IAttachmentFileService attachmentFileService = null,
                                     ICalendarCapabilityService calendarCapabilityService = null,
                                     ILinkBrowserService linkBrowserService = null,
                                     Links.ConnectedItemsCoordinator connectedItems = null,
                                     Printing.CalendarPrintService calendarPrintService = null,
                                     IHtmlPrintPresenter htmlPrintPresenter = null) : base(messenger)
    {
        _connectedItems = connectedItems;
        _calendarPrintService = calendarPrintService;
        _htmlPrintPresenter = htmlPrintPresenter;
        _synchronizationManager = synchronizationManager;
        _calendarService = calendarService;
        _externalLauncher = externalLauncher;
        _linkBrowserService = linkBrowserService;
        _applicationConfiguration = applicationConfiguration;
        _preferencesService = preferencesService;
        _dialogService = dialogService;
        _requestCoordinator = requestCoordinator;
        _navigationService = navigationService;
        _underlyingThemeService = underlyingThemeService;
        _notificationBuilder = notificationBuilder;
        _contactService = contactService;
        _attachmentFileService = attachmentFileService;
        _calendarCapabilityService = calendarCapabilityService;
        _calendarSettingsRefresh = new CoalescedRefresh(() => ExecuteUIThread(() => CurrentSettings = _preferencesService.GetCurrentCalendarSettings()));

        CurrentSettings = _preferencesService.GetCurrentCalendarSettings();
        IsDarkWebviewRenderer = _underlyingThemeService.IsUnderlyingThemeDark();

        foreach (var showAs in CalendarItemActionOptions.ShowAsOptions)
        {
            ShowAsOptions.Add(new ShowAsOption(showAs));
        }

        SelectedShowAsOption = ShowAsOptions.FirstOrDefault(option => option.ShowAs == CalendarItemShowAs.Busy) ?? ShowAsOptions.FirstOrDefault();

        foreach (var responseStatus in CalendarItemActionOptions.ResponseOptions)
        {
            RsvpStatusOptions.Add(new RsvpStatusOption(responseStatus));
        }
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters);

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        if (parameters == null || parameters is not CalendarItemTarget args)
            return;

        await LoadCalendarItemTargetAsync(args);
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        Messenger.Register<PreferenceChangedMessage>(this);
        Messenger.Register<Wino.Core.Domain.Messaging.UI.ItemLinksChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<PreferenceChangedMessage>(this);
        Messenger.Unregister<Wino.Core.Domain.Messaging.UI.ItemLinksChanged>(this);
    }

    public void Receive(PreferenceChangedMessage message)
    {
        if (CalendarSettings.PreferenceKeys.Contains(message.PropertyName))
        {
            _calendarSettingsRefresh.Request();
        }
    }

    protected override async void OnCalendarItemUpdated(CalendarItem calendarItem, EntityUpdateSource source)
    {
        base.OnCalendarItemUpdated(calendarItem, source);

        // If the current event was updated, reload it
        if (IsCurrentEventMatch(calendarItem))
        {
            // Reflect client-side optimistic changes immediately; fallback to DB for server updates.
            if (source == EntityUpdateSource.ClientUpdated || source == EntityUpdateSource.ClientReverted)
            {
                var previousAttendees = CurrentEvent?.Attendees?.ToList() ?? [];
                CurrentEvent = new CalendarItemViewModel(calendarItem)
                {
                    IsBusy = source == EntityUpdateSource.ClientUpdated
                };

                foreach (var attendee in previousAttendees)
                {
                    CurrentEvent.Attendees.Add(attendee);
                }

                if (source == EntityUpdateSource.ClientReverted)
                    await RestoreStoredEditStateAsync(calendarItem);

                return;
            }

            // Refresh from DB when update comes from server sync.
            var refreshedEvent = await _calendarService.GetCalendarItemAsync(calendarItem.Id);
            if (refreshedEvent != null)
            {
                CurrentEvent = new CalendarItemViewModel(refreshedEvent);
                await LoadAttendeesAsync(refreshedEvent.Id, refreshedEvent);
            }
        }
    }

    protected override async void OnCalendarItemAdded(CalendarItem calendarItem, EntityUpdateSource source)
    {
        base.OnCalendarItemAdded(calendarItem, source);

        if (!IsCurrentEventMatch(calendarItem))
            return;

        if (source == EntityUpdateSource.ClientUpdated || source == EntityUpdateSource.ClientReverted)
        {
            CurrentEvent = new CalendarItemViewModel(calendarItem)
            {
                IsBusy = source == EntityUpdateSource.ClientUpdated
            };

            return;
        }

        var refreshedEvent = await _calendarService.GetCalendarItemAsync(calendarItem.Id);
        if (refreshedEvent != null)
        {
            CurrentEvent = new CalendarItemViewModel(refreshedEvent);
            await LoadAttendeesAsync(refreshedEvent.Id, refreshedEvent);
        }
    }

    protected override void OnCalendarItemDeleted(CalendarItem calendarItem, EntityUpdateSource source)
    {
        base.OnCalendarItemDeleted(calendarItem, source);

        // If the current event was deleted, navigate back
        if (IsCurrentEventMatch(calendarItem))
        {
            NavigateBackToCalendar(forceReload: true);
        }
    }

    protected override void OnCalendarItemOperationsCompleted(Guid accountId, IReadOnlyCollection<Guid> calendarItemIds)
    {
        base.OnCalendarItemOperationsCompleted(accountId, calendarItemIds);

        if (CurrentEvent?.IsBusy != true || calendarItemIds == null)
            return;

        var currentItem = CurrentEvent.CalendarItem;
        var trackedLocalItemId = currentItem?.RemoteEventId.GetClientTrackingId();

        if (currentItem != null &&
            (calendarItemIds.Contains(currentItem.Id) ||
             (trackedLocalItemId.HasValue && calendarItemIds.Contains(trackedLocalItemId.Value))))
        {
            CurrentEvent.IsBusy = false;
        }
    }

    /// <summary>A refused edit leaves the stored event untouched, so the selections go back to what is stored.</summary>
    private async Task RestoreStoredEditStateAsync(CalendarItem revertedItem)
    {
        var storedReminders = await _calendarService.GetRemindersAsync(revertedItem.Id);

        await LoadAttendeesAsync(revertedItem.Id, revertedItem);

        await ExecuteUIThread(() =>
        {
            Reminders = storedReminders;
            InitializeReminderOptions();
            SelectedShowAsOption = ShowAsOptions.FirstOrDefault(option => option.ShowAs == revertedItem.ShowAs) ?? SelectedShowAsOption;
        });
    }

    private bool IsCurrentEventMatch(CalendarItem calendarItem)
    {
        if (CurrentEvent?.CalendarItem == null || calendarItem == null)
            return false;

        var trackedLocalItemId = calendarItem.RemoteEventId.GetClientTrackingId();

        return CurrentEvent.CalendarItem.Id == calendarItem.Id ||
               (trackedLocalItemId.HasValue && CurrentEvent.CalendarItem.Id == trackedLocalItemId.Value) ||
               CurrentEvent.CalendarItem.RecurringCalendarItemId == calendarItem.Id;
    }

    private async Task LoadCalendarItemTargetAsync(CalendarItemTarget target)
    {
        try
        {
            var currentEventItem = await _calendarService.GetCalendarItemTargetAsync(target);

            if (currentEventItem == null)
                return;

            CurrentEvent = new CalendarItemViewModel(currentEventItem);

            await LoadAttendeesAsync(currentEventItem.Id, currentEventItem);

            // Initialize SelectedShowAsOption based on current event's ShowAs
            SelectedShowAsOption = ShowAsOptions.FirstOrDefault(o => o.ShowAs == currentEventItem.ShowAs) ?? ShowAsOptions[2];

            // Load reminders for this calendar item
            Reminders = await _calendarService.GetRemindersAsync(currentEventItem.Id);
            InitializeReminderOptions();

            // Load attachments
            await LoadAttachmentsAsync(currentEventItem.Id);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
        }
    }

    private async Task LoadAttendeesAsync(Guid calendarItemId, CalendarItem calendarItem)
    {
        var attendees = await _calendarService.GetAttendeesAsync(calendarItemId);

        // Resolve contacts for all attendees in a single batch DB query.
        var emails = attendees
            .Where(a => !string.IsNullOrEmpty(a.Email))
            .Select(a => a.Email)
            .ToList();

        if (!string.IsNullOrEmpty(calendarItem.OrganizerEmail))
            emails.Add(calendarItem.OrganizerEmail);

        var contacts = await _contactService.GetContactsByAddressesAsync(calendarItem.AssignedCalendar?.AccountId, emails).ConfigureAwait(false);
        var contactLookup = contacts.ToDictionary(c => c.Address, StringComparer.OrdinalIgnoreCase);

        foreach (var attendee in attendees)
        {
            if (!string.IsNullOrEmpty(attendee.Email) && contactLookup.TryGetValue(attendee.Email, out var contact))
                attendee.ResolvedContact = contact;
        }

        // Separate organizer from other attendees to ensure organizer is always first
        var organizer = attendees.FirstOrDefault(a => a.IsOrganizer);
        var nonOrganizerAttendees = attendees.Where(a => !a.IsOrganizer).ToList();

        var attendeesForUi = new List<CalendarEventAttendee>();

        // If the organizer is in the list, add them first
        if (organizer != null)
        {
            attendeesForUi.Add(organizer);
        }
        else if (!string.IsNullOrEmpty(calendarItem.OrganizerEmail))
        {
            // If the organizer is not in the attendees list, create and add them first
            var organizerAttendee = new CalendarEventAttendee
            {
                Id = Guid.NewGuid(),
                CalendarItemId = calendarItem.Id,
                Name = calendarItem.OrganizerDisplayName ?? calendarItem.OrganizerEmail,
                Email = calendarItem.OrganizerEmail,
                IsOrganizer = true,
                AttendenceStatus = AttendeeStatus.Accepted
            };

            if (contactLookup.TryGetValue(calendarItem.OrganizerEmail, out var organizerContact))
                organizerAttendee.ResolvedContact = organizerContact;

            attendeesForUi.Add(organizerAttendee);
        }

        // Add all other attendees after the organizer
        foreach (var item in nonOrganizerAttendees)
        {
            attendeesForUi.Add(item);
        }

        await ExecuteUIThread(() =>
        {
            if (CurrentEvent == null)
                return;

            CurrentEvent.Attendees.Clear();

            foreach (var attendee in attendeesForUi)
            {
                CurrentEvent.Attendees.Add(attendee);
            }
        });
    }

    private async Task LoadAttachmentsAsync(Guid calendarItemId)
    {
        try
        {
            var attachments = await _calendarService
                .GetAttachmentsAsync(calendarItemId)
                .ConfigureAwait(false);

            await ExecuteUIThread(() =>
            {
                Attachments.Clear();

                foreach (var attachment in attachments)
                {
                    var attachmentViewModel = new CalendarAttachmentViewModel(attachment);
                    Attachments.Add(attachmentViewModel);

                    if (attachmentViewModel.IsDownloaded && File.Exists(attachment.LocalFilePath))
                        BeginAttachmentInspection(attachmentViewModel);
                }

                OnPropertyChanged(nameof(HasAttachments));
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error loading attachments: {ex.Message}");
        }
    }

    private void InitializeReminderOptions()
    {
        ReminderOptions.Clear();

        foreach (var minutes in _calendarService.GetPredefinedReminderMinutes().OrderByDescending(minutes => minutes))
            ReminderOptions.Add(new ReminderOption(minutes));

        ReminderOption.Select(
            ReminderOptions,
            (Reminders ?? []).Select(reminder => new CalendarReminderDraft(reminder.DurationInSeconds, reminder.ReminderType)),
            selectionChanged: null);
    }

    /// <summary>Opens the reminder editor; the edited reminders are saved with the event.</summary>
    [RelayCommand]
    private async Task EditRemindersAsync()
    {
        if (CurrentEvent == null)
            return;

        var edited = await _dialogService.ShowCalendarReminderEditorAsync(
            ReminderOption.GetSelectedDrafts(ReminderOptions),
            CalendarCapabilities.SupportsEmailReminder);

        if (edited == null)
            return;

        ReminderOption.Select(ReminderOptions, edited, selectionChanged: null);
    }


    [RelayCommand]
    private async Task SaveAsync()
    {
        LastMutationSucceeded = false;
        if (CurrentEvent == null) return;

        await CapabilityLoadTask;

        if (IsCalendarReadOnly)
        {
            _dialogService.ShowReadOnlyCalendarMessage();
            return;
        }

        try
        {
            // Capture original state BEFORE making any changes for potential revert
            var originalItem = await _calendarService.GetCalendarItemAsync(CurrentEvent.CalendarItem.Id);
            var originalAttendees = await _calendarService.GetAttendeesAsync(CurrentEvent.CalendarItem.Id);
            var originalReminders = await _calendarService.GetRemindersAsync(CurrentEvent.CalendarItem.Id);

            var newReminders = ReminderOption.BuildReminders(ReminderOptions, CurrentEvent.Id, originalReminders);

            Reminders = newReminders;

            if (SelectedShowAsOption != null)
            {
                CurrentEvent.CalendarItem.ShowAs = SelectedShowAsOption.ShowAs;
            }

            var preparationRequest = new CalendarOperationPreparationRequest(
                CalendarSynchronizerOperation.UpdateEvent,
                CurrentEvent.CalendarItem,
                CurrentEvent.Attendees.ToList(),
                ResponseMessage: null,
                OriginalItem: originalItem,
                OriginalAttendees: originalAttendees,
                Reminders: newReminders,
                OriginalReminders: originalReminders);

            var result = await _requestCoordinator.ExecuteCalendarOperationAsync(preparationRequest);
            if (result.Error != null)
            {
                Reminders = originalReminders;
                if (originalItem != null)
                    CurrentEvent.CalendarItem.ShowAs = originalItem.ShowAs;
            }

            LastMutationSucceeded = true;
            if (NavigatesBackAfterSave)
                NavigateBackToCalendar(forceReload: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error saving event: {ex.Message}");
            _dialogService.InfoBarMessage(
                Translator.Info_AttachmentSaveFailedTitle,
                ex.Message,
                InfoBarMessageType.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        LastMutationSucceeded = false;
        if (CurrentEvent == null) return;

        await CapabilityLoadTask;

        if (IsCalendarReadOnly)
        {
            _dialogService.ShowReadOnlyCalendarMessage();
            return;
        }

        try
        {
            var deletingItem = await RecurringEventDeletion.ResolveDeleteTargetAsync(CurrentEvent.CalendarItem, _dialogService, _calendarService);
            if (deletingItem == null) return;

            var preparationRequest = new CalendarOperationPreparationRequest(
                CalendarSynchronizerOperation.DeleteEvent,
                deletingItem,
                null);

            await _requestCoordinator.ExecuteCalendarOperationAsync(preparationRequest);

            LastMutationSucceeded = true;
            NavigateBackToCalendar(forceReload: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error deleting calendar event: {ex.Message}");
        }
    }

    private void NavigateBackToCalendar(bool forceReload)
    {
        if (!CanNavigateShell)
            return;

        var navigationDate = CurrentEvent?.CalendarItem.LocalStartDate ?? DateTime.Now;

        _navigationService.Navigate(
            WinoPage.CalendarPage,
            new CalendarPageNavigationArgs
            {
                NavigationDate = navigationDate,
                ForceReload = forceReload
            });
    }

    public override async Task KeyboardShortcutHook(KeyboardShortcutTriggerDetails args)
    {
        if (args.Handled || args.Mode != WinoApplicationMode.Calendar || args.Action != KeyboardShortcutAction.Delete)
            return;

        await DeleteAsync();
        args.Handled = true;
    }

    [RelayCommand]
    private Task JoinOnlineAsync()
    {
        if (!CalendarJoinLinkResolver.TryGetEffectiveJoinUri(CurrentEvent?.CalendarItem, out var joinUri))
            return Task.CompletedTask;

        return _externalLauncher.LaunchUriAsync(joinUri);
    }

    [RelayCommand]
    private Task CreateTestNotificationAsync()
    {
        if (CurrentEvent?.CalendarItem == null)
            return Task.CompletedTask;

        var reminderDurationInSeconds = Reminders?
            .Where(x => x.DurationInSeconds > 0)
            .OrderByDescending(x => x.DurationInSeconds)
            .Select(x => x.DurationInSeconds)
            .FirstOrDefault() ?? 0;

        if (reminderDurationInSeconds <= 0)
            reminderDurationInSeconds = Math.Max(_preferencesService.DefaultReminderDurationInSeconds, 30 * 60);

        return _notificationBuilder.CreateCalendarReminderNotificationAsync(CurrentEvent.CalendarItem, reminderDurationInSeconds);
    }

    [RelayCommand]
    private void ToggleRsvpPanel()
    {
        IsRsvpPanelVisible = !IsRsvpPanelVisible;

        if (IsRsvpPanelVisible && CurrentEvent?.CalendarItem != null)
        {
            // Initialize selection based on current status
            foreach (var item in RsvpStatusOptions)
            {
                item.IsSelected = CurrentEvent?.CalendarItem?.Status == item.Status;
            }
        }
    }

    [RelayCommand]
    private void CloseRsvpPanel()
    {
        IsRsvpPanelVisible = false;
        RsvpMessage = string.Empty;
    }

    [RelayCommand]
    private async Task SendRsvpResponse(AttendeeStatus status)
    {
        if (CurrentEvent == null) return;

        await CapabilityLoadTask;

        if (!CanRespondToInvitation)
        {
            _dialogService.ShowReadOnlyCalendarMessage();
            return;
        }

        try
        {
            // Get the optional response message if user wants to include it
            var responseMessage = IncludeRsvpMessage ? RsvpMessage : null;

            // Map status to operation
            CalendarSynchronizerOperation operation = status switch
            {
                AttendeeStatus.Accepted => CalendarSynchronizerOperation.AcceptEvent,
                AttendeeStatus.Tentative => CalendarSynchronizerOperation.TentativeEvent,
                AttendeeStatus.Declined => CalendarSynchronizerOperation.DeclineEvent,
                _ => throw new InvalidOperationException($"Invalid RSVP status: {status}")
            };

            // Create preparation request with the optional message
            var preparationRequest = new CalendarOperationPreparationRequest(
                operation,
                CurrentEvent.CalendarItem,
                null,
                responseMessage);

            await _requestCoordinator.ExecuteCalendarOperationAsync(preparationRequest);

            // Reload attendees to get the updated status from the server
            await LoadAttendeesAsync(CurrentEvent.CalendarItem.Id, CurrentEvent.CalendarItem);

            OnPropertyChanged(nameof(CurrentRsvpText));
            OnPropertyChanged(nameof(CurrentRsvpStatus));

            CloseRsvpPanel();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error sending RSVP response: {ex.Message}");
            _dialogService.InfoBarMessage(
                Translator.Info_AttachmentSaveFailedTitle,
                ex.Message,
                InfoBarMessageType.Error);
        }
    }

    [RelayCommand]
    private async Task ViewSeriesAsync()
    {
        if (CurrentEvent == null || !CurrentEvent.IsRecurringChild) return;

        try
        {
            // Get the master event from the recurring series
            var masterEventId = CurrentEvent.CalendarItem.RecurringCalendarItemId.Value;
            var masterEvent = await _calendarService.GetCalendarItemAsync(masterEventId);

            if (masterEvent == null) return;

            // Load the master event without navigation
            var target = new CalendarItemTarget(masterEvent, CalendarEventTargetType.Series);
            await LoadCalendarItemTargetAsync(target);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error loading series: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task EditEventAsync()
    {
        if (CurrentEvent?.CalendarItem is not CalendarItem item)
            return;

        await OpenEventEditorAsync(item);
    }

    [RelayCommand]
    private async Task EditEventSeriesAsync()
    {
        if (CurrentEvent?.CalendarItem?.RecurringCalendarItemId is not Guid masterEventId)
            return;

        var masterEvent = await _calendarService.GetCalendarItemAsync(masterEventId);

        if (masterEvent == null)
        {
            _dialogService.InfoBarMessage(
                Translator.CalendarEventCompose_EditUnavailableTitle,
                Translator.CalendarEventCompose_EditUnavailableMessage,
                InfoBarMessageType.Warning);
            return;
        }

        await OpenEventEditorAsync(masterEvent);
    }

    private async Task OpenEventEditorAsync(CalendarItem item)
    {
        await CapabilityLoadTask;

        if (IsCalendarReadOnly)
        {
            _dialogService.ShowReadOnlyCalendarMessage();
            return;
        }

        if (!CanEditEvent)
        {
            _dialogService.InfoBarMessage(
                Translator.CalendarDragDropMoveNotAllowedTitle,
                Translator.CalendarEventDetails_EditNotAllowedMessage,
                InfoBarMessageType.Warning);
            return;
        }

        if (!CanNavigateShell)
            return;

        _navigationService.Navigate(WinoPage.CalendarEventComposePage, new CalendarEventComposeNavigationArgs
        {
            EditCalendarItemId = item.Id,
            SelectedCalendarId = item.CalendarId,
            NotesHtml = GetEditableNotesHtml(item.Description)
        });
    }

    private static string GetEditableNotesHtml(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return string.Empty;

        if (description.Contains('<'))
            return description;

        return System.Net.WebUtility.HtmlEncode(description)
            .Replace("\r\n", "\n")
            .Replace("\n", "<br>");
    }

    [RelayCommand]
    private async Task OpenAttachmentAsync(CalendarAttachmentViewModel attachmentViewModel)
    {
        if (attachmentViewModel == null || CurrentEvent?.CalendarItem == null) return;

        try
        {
            if (!await ConfirmExecutableAttachmentAsync(_preferencesService, _dialogService, attachmentViewModel.FileName))
                return;

            attachmentViewModel.IsBusy = true;

            // If not downloaded, download it first
            if (!attachmentViewModel.IsDownloaded)
            {
                await DownloadAttachmentAsync(attachmentViewModel);
            }

            if (!string.IsNullOrEmpty(attachmentViewModel.Attachment.LocalFilePath) &&
                File.Exists(attachmentViewModel.Attachment.LocalFilePath))
            {
                if (attachmentViewModel.InspectionTask == null)
                    BeginAttachmentInspection(attachmentViewModel);

                var detection = await attachmentViewModel.GetInspectionAsync();
                var source = attachmentViewModel.CreateFileSource();
                var result = await _attachmentFileService.OpenAsync(
                    source,
                    _applicationConfiguration.CalendarAttachmentsFolderPath,
                    detection,
                    mismatchApproved: false);

                if (result.Status == AttachmentFileOperationStatus.ConfirmationRequired)
                {
                    var approved = await _dialogService.ShowWinoCustomMessageDialogAsync(
                        Translator.Attachment_ContentTypeMismatchTitle,
                        string.Format(
                            Translator.Attachment_ContentTypeMismatchMessage,
                            attachmentViewModel.FileName,
                            detection.Description ?? detection.Label ?? Translator.Attachment_UnknownContentType),
                        Translator.Attachment_OpenAnyway,
                        WinoCustomMessageDialogIcon.Warning,
                        Translator.Buttons_Cancel);

                    if (approved)
                    {
                        result = await _attachmentFileService.OpenAsync(
                            source,
                            _applicationConfiguration.CalendarAttachmentsFolderPath,
                            detection,
                            mismatchApproved: true);
                    }
                }

                if (result.Status is AttachmentFileOperationStatus.Failed or AttachmentFileOperationStatus.PolicyBlocked)
                    throw new IOException(result.ErrorMessage);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open calendar attachment.");
            _dialogService.InfoBarMessage(
                Translator.Info_AttachmentOpenFailedTitle,
                Translator.Info_AttachmentOpenFailedMessage,
                InfoBarMessageType.Error);
        }
        finally
        {
            attachmentViewModel.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveAttachmentAsync(CalendarAttachmentViewModel attachmentViewModel)
    {
        if (attachmentViewModel == null) return;

        try
        {
            attachmentViewModel.IsBusy = true;

            var pickedPath = await _dialogService.PickFolderAsync();
            if (string.IsNullOrEmpty(pickedPath)) return;

            // Download if not already downloaded
            if (!attachmentViewModel.IsDownloaded)
            {
                await DownloadAttachmentAsync(attachmentViewModel);
            }

            // Copy to selected location
            if (!string.IsNullOrEmpty(attachmentViewModel.Attachment.LocalFilePath) &&
                File.Exists(attachmentViewModel.Attachment.LocalFilePath))
            {
                var result = await _attachmentFileService.SaveAsync(
                    attachmentViewModel.CreateFileSource(),
                    pickedPath);

                if (!result.IsSuccess)
                    throw new IOException(result.ErrorMessage);

                _dialogService.InfoBarMessage(
                    Translator.Info_AttachmentSaveSuccessTitle,
                    Translator.Info_AttachmentSaveSuccessMessage,
                    InfoBarMessageType.Success);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to save calendar attachment.");
            _dialogService.InfoBarMessage(
                Translator.Info_AttachmentSaveFailedTitle,
                Translator.Info_AttachmentSaveFailedMessage,
                InfoBarMessageType.Error);
        }
        finally
        {
            attachmentViewModel.IsBusy = false;
        }
    }

    private async Task DownloadAttachmentAsync(CalendarAttachmentViewModel attachmentViewModel)
    {
        if (CurrentEvent?.CalendarItem == null) return;

        // Create attachments folder for this calendar item
        var attachmentsFolder = Path.Combine(
            _applicationConfiguration.CalendarAttachmentsFolderPath,
            CurrentEvent.CalendarItem.Id.ToString());

        Directory.CreateDirectory(attachmentsFolder);

        var localFilePath = Path.Combine(attachmentsFolder, attachmentViewModel.FileName);

        // Download attachment using synchronizer
        await _synchronizationManager.DownloadCalendarAttachmentAsync(
            CurrentEvent.CalendarItem,
            attachmentViewModel.Attachment,
            localFilePath);

        // Mark as downloaded
        await _calendarService.MarkAttachmentDownloadedAsync(
            attachmentViewModel.Id,
            localFilePath);

        // Update view model
        attachmentViewModel.Attachment.IsDownloaded = true;
        attachmentViewModel.Attachment.LocalFilePath = localFilePath;
        OnPropertyChanged(nameof(attachmentViewModel.IsDownloaded));
        BeginAttachmentInspection(attachmentViewModel);
    }

    private void BeginAttachmentInspection(CalendarAttachmentViewModel attachmentViewModel)
    {
        if (_attachmentFileService == null)
            return;

        var inspection = _attachmentFileService.InspectAsync(attachmentViewModel.CreateFileSource()).AsTask();
        attachmentViewModel.BeginInspection(inspection);
        _ = ApplyAttachmentInspectionAsync(attachmentViewModel, inspection);
    }

    private async Task ApplyAttachmentInspectionAsync(
        CalendarAttachmentViewModel attachmentViewModel,
        Task<ContentTypeDetectionResult> inspection)
    {
        try
        {
            var detection = await inspection.ConfigureAwait(false);
            await ExecuteUIThread(() => attachmentViewModel.ContentTypeDetection = detection).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }
}

public partial class ReminderOption : ObservableObject
{
    public override string ToString() => DisplayText;

    /// <summary>Seconds before the event start: negative after it, zero at the start.</summary>
    public long OffsetSeconds { get; }
    public CalendarItemReminderType ReminderType { get; }
    public int Minutes => (int)(OffsetSeconds / 60);
    public bool IsCustom { get; }
    public string AutomationId => ReminderType == CalendarItemReminderType.Email
        ? $"EventDetailsReminderOption{Minutes}EmailCheckBox"
        : $"EventDetailsReminderOption{Minutes}CheckBox";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string DisplayText => CalendarReminderFormatter.Format(OffsetSeconds, ReminderType);

    private readonly Action<ReminderOption> _selectionChanged;

    public ReminderOption(int minutes, bool isCustom = false, Action<ReminderOption> selectionChanged = null)
        : this(minutes * 60L, CalendarItemReminderType.Popup, isCustom, selectionChanged)
    {
    }

    public ReminderOption(long offsetSeconds, CalendarItemReminderType reminderType, bool isCustom, Action<ReminderOption> selectionChanged)
    {
        OffsetSeconds = offsetSeconds;
        ReminderType = reminderType;
        IsCustom = isCustom;
        _selectionChanged = selectionChanged;
    }

    partial void OnIsSelectedChanged(bool value) => _selectionChanged?.Invoke(this);

    public bool Matches(long offsetSeconds, CalendarItemReminderType reminderType)
        => OffsetSeconds == offsetSeconds && ReminderType == reminderType;

    public CalendarReminderDraft ToDraft() => new(OffsetSeconds, ReminderType);

    /// <summary>The selected options as one line, or the None text when nothing is selected.</summary>
    public static string Summarize(IEnumerable<ReminderOption> options)
    {
        var selected = options.Where(option => option.IsSelected).Select(option => option.DisplayText).ToList();
        return selected.Count == 0 ? Translator.CalendarReminder_None : string.Join(", ", selected);
    }

    public static List<CalendarReminderDraft> GetSelectedDrafts(IEnumerable<ReminderOption> options)
        => options.Where(option => option.IsSelected).Select(option => option.ToDraft()).ToList();

    /// <summary>
    /// Selects exactly <paramref name="reminders"/>, adding an option for each one the list does not offer.
    /// Options stay ordered from the earliest reminder to the latest.
    /// </summary>
    public static void Select(IList<ReminderOption> options, IEnumerable<CalendarReminderDraft> reminders, Action<ReminderOption> selectionChanged)
    {
        var wanted = (reminders ?? []).Distinct().ToList();

        foreach (var reminder in wanted.Where(reminder => !options.Any(option => option.Matches(reminder.OffsetSeconds, reminder.ReminderType))))
        {
            var index = options.TakeWhile(option => option.OffsetSeconds > reminder.OffsetSeconds ||
                                                    (option.OffsetSeconds == reminder.OffsetSeconds && option.ReminderType < reminder.ReminderType)).Count();
            options.Insert(index, new ReminderOption(reminder.OffsetSeconds, reminder.ReminderType, isCustom: true, selectionChanged));
        }

        foreach (var option in options)
            option.IsSelected = wanted.Any(reminder => option.Matches(reminder.OffsetSeconds, reminder.ReminderType));
    }

    /// <summary>
    /// The reminder rows for the selected options. An option that matches a stored reminder keeps its id.
    /// </summary>
    public static List<Reminder> BuildReminders(IEnumerable<ReminderOption> options, Guid calendarItemId, IReadOnlyCollection<Reminder> storedReminders)
        => options
            .Where(option => option.IsSelected)
            .Select(option => new Reminder
            {
                Id = storedReminders?.FirstOrDefault(reminder => option.Matches(reminder.DurationInSeconds, reminder.ReminderType))?.Id ?? Guid.NewGuid(),
                CalendarItemId = calendarItemId,
                DurationInSeconds = option.OffsetSeconds,
                ReminderType = option.ReminderType
            })
            .ToList();
}

public partial class ShowAsOption : ObservableObject
{
    public override string ToString() => DisplayText;

    public CalendarItemShowAs ShowAs { get; }

    public string DisplayText
    {
        get
        {
            return ShowAs switch
            {
                CalendarItemShowAs.Free => Translator.CalendarShowAs_Free,
                CalendarItemShowAs.Tentative => Translator.CalendarShowAs_Tentative,
                CalendarItemShowAs.Busy => Translator.CalendarShowAs_Busy,
                CalendarItemShowAs.OutOfOffice => Translator.CalendarShowAs_OutOfOffice,
                CalendarItemShowAs.WorkingElsewhere => Translator.CalendarShowAs_WorkingElsewhere,
                _ => Translator.CalendarShowAs_Busy
            };
        }
    }

    public ShowAsOption(CalendarItemShowAs showAs)
    {
        ShowAs = showAs;
    }
}

public partial class RsvpStatusOption : ObservableObject
{
    public CalendarItemStatus Status { get; }

    public string StatusText
    {
        get
        {
            return Status switch
            {
                CalendarItemStatus.Accepted => Translator.CalendarEventResponse_Accept,
                CalendarItemStatus.Tentative => Translator.CalendarEventResponse_Tentative,
                CalendarItemStatus.Cancelled => Translator.CalendarEventResponse_Decline,
                _ => Translator.CalendarEventResponse_Accept
            };
        }
    }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public RsvpStatusOption(CalendarItemStatus status)
    {
        Status = status;
    }
}
