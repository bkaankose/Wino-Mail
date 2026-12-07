#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Launch;
using Wino.Core.Domain.Models.PersonHub;
using Wino.Mail.ViewModels.Activation;
using Wino.Mail.ViewModels.Common.Attachments;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Drives the person hub: who someone is, the latest messages with them, the files they sent and the meetings
/// shared with them. One instance per hosting surface, reused for the next person. Gathering belongs to
/// <see cref="IPersonHubService"/> and goes on after the surface closes.
/// </summary>
public sealed partial class PersonHubViewModel : ObservableObject, IRecipient<PersonHubUpdated>, IDisposable
{
    private const int RecentCount = 5;

    private readonly IMessenger _messenger;
    private readonly IDispatcher _dispatcher;
    private readonly IPersonHubService _hub;
    private readonly IClipboardService _clipboard;
    private readonly IMailDialogService _dialogs;
    private readonly INotificationResponseService _responses;
    private readonly IApplicationShellHost _shellHost;
    private readonly IActivationStateService _activationState;
    private readonly MailAttachmentActions _attachmentActions;

    private volatile string? _key;
    private volatile int _generation;
    private long _appliedRevision = -1;
    private bool _isRegistered;

    public PersonHubViewModel(IMessenger messenger, IDispatcher dispatcher, IPersonHubService hub, IClipboardService clipboard,
        IMailDialogService dialogs, INotificationResponseService responses, IApplicationShellHost shellHost,
        IActivationStateService activationState, MailAttachmentActions attachmentActions)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _responses = responses ?? throw new ArgumentNullException(nameof(responses));
        _shellHost = shellHost ?? throw new ArgumentNullException(nameof(shellHost));
        _activationState = activationState ?? throw new ArgumentNullException(nameof(activationState));
        _attachmentActions = attachmentActions ?? throw new ArgumentNullException(nameof(attachmentActions));
    }

    /// <summary>Raised on the UI thread before a command navigates away; the host dismisses the surface.</summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverviewSelected))]
    [NotifyPropertyChangedFor(nameof(IsMessagesSelected))]
    [NotifyPropertyChangedFor(nameof(IsFilesSelected))]
    public partial PersonHubTab SelectedTab { get; set; } = PersonHubTab.Overview;

    /// <summary>Mirrors <see cref="SelectedTab"/> for tab controls that bind an index.</summary>
    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; }

    public bool IsOverviewSelected => SelectedTab == PersonHubTab.Overview;
    public bool IsMessagesSelected => SelectedTab == PersonHubTab.Messages;
    public bool IsFilesSelected => SelectedTab == PersonHubTab.Files;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendMailCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddToContactsCommand))]
    public partial string PrimaryAddress { get; set; } = string.Empty;

    /// <summary>"Job title · Company", or empty.</summary>
    [ObservableProperty]
    public partial string SecondaryLine { get; set; } = string.Empty;

    /// <summary>The saved contact; null for someone who is only known from mail.</summary>
    [ObservableProperty]
    public partial AccountContact? Contact { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenInContactsCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddToContactsCommand))]
    public partial bool IsSavedContact { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookInOlderMailCommand))]
    public partial bool IsGathering { get; set; }

    [ObservableProperty]
    public partial int PendingCount { get; set; }

    [ObservableProperty]
    public partial int ProcessedCount { get; set; }

    [ObservableProperty]
    public partial string GatherStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookInOlderMailCommand))]
    public partial bool HasMoreToSearch { get; set; }

    [ObservableProperty]
    public partial bool HasMessages { get; set; }

    [ObservableProperty]
    public partial bool HasFiles { get; set; }

    [ObservableProperty]
    public partial bool HasUpcomingMeetings { get; set; }

    [ObservableProperty]
    public partial bool HasPastMeetings { get; set; }

    [ObservableProperty]
    public partial bool HasContactLines { get; set; }

    [ObservableProperty]
    public partial string MessagesEmptyText { get; set; } = Translator.PersonHub_NoMessages;

    [ObservableProperty]
    public partial string FilesEmptyText { get; set; } = Translator.PersonHub_NoFiles;

    /// <summary>Other email addresses, then phone numbers, then postal addresses; never <see cref="PrimaryAddress"/>, which the header shows. Phones and postal addresses only for a saved contact.</summary>
    public ObservableCollection<PersonHubContactLineViewModel> ContactLines { get; } = [];

    /// <summary>The first messages of <see cref="Messages"/>; the same instances.</summary>
    public ObservableCollection<PersonHubMessageRowViewModel> RecentMessages { get; } = [];

    public ObservableCollection<PersonHubMessageRowViewModel> Messages { get; } = [];

    /// <summary>The first files of <see cref="Files"/>; the same instances.</summary>
    public ObservableCollection<PersonHubFileRowViewModel> RecentFiles { get; } = [];

    public ObservableCollection<PersonHubFileRowViewModel> Files { get; } = [];

    /// <summary>Soonest first.</summary>
    public ObservableCollection<PersonHubMeetingRowViewModel> UpcomingMeetings { get; } = [];

    /// <summary>Most recent first.</summary>
    public ObservableCollection<PersonHubMeetingRowViewModel> PastMeetings { get; } = [];

    /// <summary>Shows a person. Call when the surface opens; a newer call supersedes an earlier one.</summary>
    public async Task LoadAsync(string? address, string? displayName, AccountContact? contact = null, Guid? accountId = null)
    {
        var generation = ++_generation;
        var requestedAddress = address?.Trim() ?? contact?.PrimaryEmailAddress ?? string.Empty;
        var isSamePerson = _key != null && string.Equals(requestedAddress, PrimaryAddress, StringComparison.OrdinalIgnoreCase);

        _key = null;

        await _dispatcher.ExecuteOnUIThread(() =>
        {
            if (generation != _generation)
                return;

            if (!_isRegistered)
            {
                _messenger.Register<PersonHubUpdated>(this);
                _isRegistered = true;
            }

            _appliedRevision = -1;
            IsLoading = true;
            DisplayName = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim()
                : contact is not null && !string.IsNullOrWhiteSpace(contact.DisplayValue) ? contact.DisplayValue
                : requestedAddress;
            PrimaryAddress = requestedAddress;

            if (!isSamePerson)
            {
                SelectedTab = PersonHubTab.Overview;
                ApplyEmpty();
            }
        }).ConfigureAwait(false);

        PersonHubSnapshot snapshot;

        try
        {
            snapshot = await _hub.OpenAsync(new PersonHubRequest(address, displayName, contact?.Id, accountId)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not open the person hub.");

            await _dispatcher.ExecuteOnUIThread(() =>
            {
                if (generation == _generation)
                    IsLoading = false;
            }).ConfigureAwait(false);

            return;
        }

        if (generation != _generation)
            return;

        _key = snapshot.Key;
        await _dispatcher.ExecuteOnUIThread(() => Apply(snapshot, generation)).ConfigureAwait(false);

        // An update published before the key was known was dropped; the cached snapshot covers it.
        if (_hub.GetSnapshot(snapshot.Key) is { } latest && latest.Revision > snapshot.Revision)
            await _dispatcher.ExecuteOnUIThread(() => Apply(latest, generation)).ConfigureAwait(false);
    }

    /// <summary>Stops listening when the surface closes. Gathering goes on.</summary>
    public void Detach()
    {
        ++_generation;
        _key = null;

        if (_isRegistered)
        {
            _messenger.Unregister<PersonHubUpdated>(this);
            _isRegistered = false;
        }
    }

    public void Dispose() => Detach();

    public void Receive(PersonHubUpdated message)
    {
        if (message.PersonKey != _key)
            return;

        var generation = _generation;
        _ = _dispatcher.ExecuteOnUIThread(() => Apply(message.Snapshot, generation));
    }

    partial void OnSelectedTabChanged(PersonHubTab value) => SelectedTabIndex = (int)value;

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (Enum.IsDefined(typeof(PersonHubTab), value))
            SelectedTab = (PersonHubTab)value;
    }

    [RelayCommand]
    private void SelectTab(PersonHubTab tab) => SelectedTab = tab;

    /// <summary>Copies an address, phone number or postal address; null copies <see cref="PrimaryAddress"/>.</summary>
    [RelayCommand]
    private async Task CopyAddressAsync(string? value)
    {
        var text = string.IsNullOrWhiteSpace(value) ? PrimaryAddress : value;

        if (string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            (await _clipboard.CopyTextAsync(text)).ThrowIfNotSucceeded();
            _dialogs.InfoBarMessage(Translator.ClipboardTextCopied_Title, string.Format(Translator.ClipboardTextCopied_Message, text), InfoBarMessageType.Information);
        }
        catch (Exception)
        {
            _dialogs.InfoBarMessage(Translator.GeneralTitle_Error, string.Format(Translator.ClipboardTextCopyFailed_Message, text), InfoBarMessageType.Error);
        }
    }

    private bool CanSendMail(string? address) => !string.IsNullOrWhiteSpace(address) || !string.IsNullOrWhiteSpace(PrimaryAddress);

    /// <summary>Starts a new message to the address, or to <see cref="PrimaryAddress"/>; the same path as a mailto link.</summary>
    [RelayCommand(CanExecute = nameof(CanSendMail))]
    private async Task SendMailAsync(string? address)
    {
        var target = string.IsNullOrWhiteSpace(address) ? PrimaryAddress : address.Trim();

        if (string.IsNullOrWhiteSpace(target))
            return;

        CloseRequested?.Invoke(this, EventArgs.Empty);

        var mailReady = _shellHost.IsShellActive(WinoApplicationMode.Mail);
        _activationState.MailToUri = new MailToUri("mailto:" + Uri.EscapeDataString(target));

        if (!await _shellHost.EnsureShellAsync(WinoApplicationMode.Mail)) return;
        if (mailReady) _messenger.Send(new MailtoProtocolMessageRequested());
    }

    [RelayCommand]
    private async Task OpenMailAsync(PersonHubMessageRowViewModel? row)
    {
        if (row == null)
            return;

        CloseRequested?.Invoke(this, EventArgs.Empty);
        await _responses.OpenMailAsync(row.MailUniqueId);
    }

    [RelayCommand]
    private async Task OpenFileAsync(PersonHubFileRowViewModel? row)
    {
        if (row == null)
            return;

        row.IsBusy = true;

        try
        {
            var resolved = await _attachmentActions.ResolveAsync(row.AccountId, row.FileId, row.MailUniqueId, row.PartIndex, row.FileName);

            if (resolved == null)
                await RefreshAfterStaleFileAsync();
            else
                await _attachmentActions.OpenAsync(resolved.Attachment, resolved.WorkingFolderPath);
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveFileAsync(PersonHubFileRowViewModel? row)
    {
        if (row == null)
            return;

        row.IsBusy = true;

        try
        {
            var resolved = await _attachmentActions.ResolveAsync(row.AccountId, row.FileId, row.MailUniqueId, row.PartIndex, row.FileName);

            if (resolved == null)
                await RefreshAfterStaleFileAsync();
            else
                await _attachmentActions.SaveAsync(resolved.Attachment);
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenFileMailAsync(PersonHubFileRowViewModel? row)
    {
        if (row == null)
            return;

        CloseRequested?.Invoke(this, EventArgs.Empty);
        await _responses.OpenMailAsync(row.MailUniqueId);
    }

    [RelayCommand]
    private async Task OpenMeetingAsync(PersonHubMeetingRowViewModel? row)
    {
        if (row == null)
            return;

        CloseRequested?.Invoke(this, EventArgs.Empty);
        await _responses.OpenCalendarItemAsync(row.CalendarItemId);
    }

    private bool CanOpenInContacts() => IsSavedContact;

    [RelayCommand(CanExecute = nameof(CanOpenInContacts))]
    private async Task OpenInContactsAsync()
    {
        if (Contact is not { } contact)
            return;

        CloseRequested?.Invoke(this, EventArgs.Empty);

        var contactsReady = _shellHost.IsShellActive(WinoApplicationMode.Contacts);

        if (!await _shellHost.EnsureShellAsync(WinoApplicationMode.Contacts, new ContactShowNavigationParameter(contact.Id))) return;
        if (contactsReady) _messenger.Send(new ContactShowRequested(contact.Id));
    }

    private bool CanAddToContacts() => !IsSavedContact && !string.IsNullOrWhiteSpace(PrimaryAddress);

    [RelayCommand(CanExecute = nameof(CanAddToContacts))]
    private async Task AddToContactsAsync()
    {
        var draft = new ContactImportDraft(new AccountContact
        {
            DisplayName = DisplayName,
            Address = PrimaryAddress
        });

        CloseRequested?.Invoke(this, EventArgs.Empty);
        await _shellHost.EnsureShellAsync(WinoApplicationMode.Contacts, new ContactEditNavigationParameter(ImportDraft: draft));
    }

    private bool CanLookInOlderMail() => HasMoreToSearch && !IsGathering;

    [RelayCommand(CanExecute = nameof(CanLookInOlderMail))]
    private async Task LookInOlderMailAsync()
    {
        if (_key is { } key)
            await _hub.ContinueAsync(key);
    }

    private async Task RefreshAfterStaleFileAsync()
    {
        if (_key is { } key)
            await _hub.RefreshAsync(key);
    }

    private void Apply(PersonHubSnapshot snapshot, int generation)
    {
        if (generation != _generation || snapshot.Key != _key || snapshot.Revision <= _appliedRevision)
            return;

        _appliedRevision = snapshot.Revision;

        DisplayName = snapshot.DisplayName;
        PrimaryAddress = snapshot.PrimaryAddress;
        Contact = snapshot.Contact;
        IsSavedContact = snapshot.Contact is not null;
        SecondaryLine = BuildSecondaryLine(snapshot.Contact);

        var state = snapshot.State;
        IsGathering = state.IsGathering;
        PendingCount = state.PendingCount;
        ProcessedCount = state.ProcessedCount;
        HasMoreToSearch = state.HasMoreToSearch;
        GatherStatusText = !state.IsGathering ? string.Empty
            : state.PendingCount > 0 ? string.Format(Translator.PersonHub_GatheringProgress, state.ProcessedCount, state.PendingCount)
            : Translator.PersonHub_Gathering;

        Reconcile(ContactLines, BuildContactLines(snapshot));

        var existingMessages = Messages.ToDictionary(row => row.Id);
        var messages = snapshot.Messages.Select(message =>
        {
            if (existingMessages.TryGetValue(message.MailUniqueId, out var row) && row.CanUpdateFrom(message))
            {
                row.IsRead = message.IsRead;
                return row;
            }

            return new PersonHubMessageRowViewModel(message);
        }).ToList();

        Reconcile(Messages, messages);
        Reconcile(RecentMessages, messages.Take(RecentCount).ToList());

        var existingFiles = Files.ToDictionary(row => row.Id);
        var files = snapshot.Files
            .Select(file => existingFiles.TryGetValue(file.AttachmentId, out var row) && row.Source == file ? row : new PersonHubFileRowViewModel(file))
            .ToList();

        Reconcile(Files, files);
        Reconcile(RecentFiles, files.Take(RecentCount).ToList());

        var existingMeetings = UpcomingMeetings.Concat(PastMeetings).ToDictionary(row => row.Id);
        var meetings = snapshot.Meetings
            .Select(meeting => existingMeetings.TryGetValue(meeting.CalendarItemId, out var row) && row.Source == meeting ? row : new PersonHubMeetingRowViewModel(meeting))
            .ToList();

        Reconcile(UpcomingMeetings, meetings.Where(meeting => meeting.IsUpcoming).ToList());
        Reconcile(PastMeetings, meetings.Where(meeting => !meeting.IsUpcoming).ToList());

        UpdateCounts();
        IsLoading = false;
    }

    private void ApplyEmpty()
    {
        Contact = null;
        IsSavedContact = false;
        SecondaryLine = string.Empty;
        IsGathering = false;
        PendingCount = 0;
        ProcessedCount = 0;
        HasMoreToSearch = false;
        GatherStatusText = string.Empty;

        Reconcile(ContactLines, new List<PersonHubContactLineViewModel>());
        Reconcile(RecentMessages, new List<PersonHubMessageRowViewModel>());
        Reconcile(Messages, new List<PersonHubMessageRowViewModel>());
        Reconcile(RecentFiles, new List<PersonHubFileRowViewModel>());
        Reconcile(Files, new List<PersonHubFileRowViewModel>());
        Reconcile(UpcomingMeetings, new List<PersonHubMeetingRowViewModel>());
        Reconcile(PastMeetings, new List<PersonHubMeetingRowViewModel>());

        UpdateCounts();
    }

    private void UpdateCounts()
    {
        HasContactLines = ContactLines.Count > 0;
        HasMessages = Messages.Count > 0;
        HasFiles = Files.Count > 0;
        HasUpcomingMeetings = UpcomingMeetings.Count > 0;
        HasPastMeetings = PastMeetings.Count > 0;
        MessagesEmptyText = Translator.PersonHub_NoMessages;
        FilesEmptyText = IsGathering ? Translator.PersonHub_NoFilesStillLooking : Translator.PersonHub_NoFiles;
    }

    private List<PersonHubContactLineViewModel> BuildContactLines(PersonHubSnapshot snapshot)
    {
        var desired = new List<PersonHubContactLineViewModel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(snapshot.PrimaryAddress))
            seen.Add(new PersonHubContactLineViewModel(PersonHubContactLineKind.Email, string.Empty, snapshot.PrimaryAddress.Trim()).Id);

        var existing = ContactLines.ToDictionary(line => line.Id, StringComparer.Ordinal);

        void Add(PersonHubContactLineKind kind, string? label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;

            var line = new PersonHubContactLineViewModel(kind, label ?? string.Empty, value.Trim());

            if (!seen.Add(line.Id))
                return;

            desired.Add(existing.TryGetValue(line.Id, out var current) && current.Label == line.Label ? current : line);
        }

        var contact = snapshot.Contact;

        if (contact is not null)
        {
            foreach (var email in (contact.EmailAddresses ?? []).OrderByDescending(email => email.IsPrimary).ThenBy(email => email.Order))
                Add(PersonHubContactLineKind.Email, email.Label, email.Address);

            foreach (var phone in (contact.PhoneNumbers ?? []).OrderByDescending(phone => phone.IsPrimary).ThenBy(phone => phone.Order))
                Add(PersonHubContactLineKind.Phone, Translator.PersonHub_PhoneLabel, phone.Number);

            foreach (var postal in contact.PostalAddresses ?? [])
            {
                var parts = new[] { postal.PostOfficeBox, postal.Street, postal.City, postal.Region, postal.PostalCode, postal.Country }
                    .Where(part => !string.IsNullOrWhiteSpace(part))
                    .Select(part => part.Trim());

                Add(PersonHubContactLineKind.PostalAddress, Translator.PersonHub_AddressLabel, string.Join(", ", parts));
            }
        }

        foreach (var address in snapshot.Addresses)
            Add(PersonHubContactLineKind.Email, string.Empty, address);

        return desired;
    }

    private static string BuildSecondaryLine(AccountContact? contact)
    {
        if (contact is null)
            return string.Empty;

        return string.Join(" · ", new[] { contact.JobTitle, contact.CompanyName }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part.Trim()));
    }

    // Moves rows in place instead of clearing, so lists keep their scroll position and selection.
    private static void Reconcile<T>(ObservableCollection<T> target, List<T> desired) where T : class
    {
        var keep = new HashSet<T>(desired, ReferenceEqualityComparer.Instance);

        for (var index = target.Count - 1; index >= 0; index--)
        {
            if (!keep.Contains(target[index]))
                target.RemoveAt(index);
        }

        for (var index = 0; index < desired.Count; index++)
        {
            var item = desired[index];

            if (index < target.Count && ReferenceEquals(target[index], item))
                continue;

            var existingIndex = -1;

            for (var search = index + 1; search < target.Count; search++)
            {
                if (ReferenceEquals(target[search], item))
                {
                    existingIndex = search;
                    break;
                }
            }

            if (existingIndex >= 0)
                target.Move(existingIndex, index);
            else
                target.Insert(index, item);
        }
    }
}
