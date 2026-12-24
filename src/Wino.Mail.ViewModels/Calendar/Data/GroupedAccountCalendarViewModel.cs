using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Synchronization;

namespace Wino.Mail.ViewModels.Calendar.Data;

public partial class GroupedAccountCalendarViewModel : ObservableObject
{
    private readonly ObservableCollection<AccountCalendarViewModel> _writeableAccountCalendars = new();
    private readonly HashSet<AccountCalendarViewModel> _observedCalendars = new();

    public event EventHandler CollectiveSelectionStateChanged;
    public event EventHandler<AccountCalendarViewModel> CalendarSelectionStateChanged;

    public MailAccount Account { get; }
    public ObservableCollection<AccountCalendarViewModel> AccountCalendars { get; }
    public ReadOnlyObservableCollection<AccountCalendarViewModel> WriteableAccountCalendars { get; }
    public bool HasWriteableAccountCalendars => WriteableAccountCalendars.Count > 0;

    public static bool SupportsCalendar(MailAccount account)
        => account?.IsCalendarAccessEnabled == true || account?.IsCalendarAccessGranted == true;

    public GroupedAccountCalendarViewModel(MailAccount account, IEnumerable<AccountCalendarViewModel> calendarViewModels)
    {
        Account = account;
        AccountCalendars = new ObservableCollection<AccountCalendarViewModel>(calendarViewModels);
        WriteableAccountCalendars = new ReadOnlyObservableCollection<AccountCalendarViewModel>(_writeableAccountCalendars);
        AccountColorHex = account.AccountColorHex;

        ManageIsCheckedState();
        AccountCalendars.CollectionChanged += CalendarListUpdated;
        UpdateWriteableAccountCalendars();
    }

    private void CalendarListUpdated(object sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateWriteableAccountCalendars();
    }

    private void UpdateWriteableAccountCalendars()
    {
        var currentCalendars = AccountCalendars.ToHashSet();
        foreach (var calendar in _observedCalendars.Except(currentCalendars).ToList())
        {
            calendar.PropertyChanged -= CalendarPropertyChanged;
            _observedCalendars.Remove(calendar);
        }
        foreach (var calendar in currentCalendars.Except(_observedCalendars))
        {
            calendar.PropertyChanged += CalendarPropertyChanged;
            _observedCalendars.Add(calendar);
        }

        var hadWriteableCalendars = HasWriteableAccountCalendars;
        var writeableCalendars = AccountCalendars.Where(calendar => !calendar.IsReadOnly).ToList();
        for (var index = 0; index < writeableCalendars.Count; index++)
        {
            if (index < _writeableAccountCalendars.Count && _writeableAccountCalendars[index] == writeableCalendars[index])
                continue;

            var existingIndex = -1;
            for (var candidate = index + 1; candidate < _writeableAccountCalendars.Count; candidate++)
            {
                if (_writeableAccountCalendars[candidate] == writeableCalendars[index])
                {
                    existingIndex = candidate;
                    break;
                }
            }

            if (existingIndex >= 0)
                _writeableAccountCalendars.Move(existingIndex, index);
            else
                _writeableAccountCalendars.Insert(index, writeableCalendars[index]);
        }
        while (_writeableAccountCalendars.Count > writeableCalendars.Count)
            _writeableAccountCalendars.RemoveAt(_writeableAccountCalendars.Count - 1);

        if (hadWriteableCalendars != HasWriteableAccountCalendars)
            OnPropertyChanged(nameof(HasWriteableAccountCalendars));
    }

    private void CalendarPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not AccountCalendarViewModel viewModel)
            return;

        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(AccountCalendarViewModel.IsReadOnly))
            UpdateWriteableAccountCalendars();

        if (e.PropertyName == nameof(AccountCalendarViewModel.IsChecked))
        {
            ManageIsCheckedState();
            UpdateCalendarCheckedState(viewModel, viewModel.IsChecked, true);
        }
    }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool? IsCheckedState { get; set; } = true;

    [ObservableProperty]
    public partial string AccountColorHex { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSynchronize), nameof(IsSynchronizationProgressVisible), nameof(IsProgressIndeterminate))]
    public partial bool IsSynchronizationInProgress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SynchronizationProgress), nameof(SynchronizationProgressValue), nameof(IsProgressIndeterminate))]
    public partial int TotalItemsToSync { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SynchronizationProgress), nameof(SynchronizationProgressValue), nameof(IsProgressIndeterminate))]
    public partial int RemainingItemsToSync { get; set; }

    [ObservableProperty]
    public partial string SynchronizationStatus { get; set; } = string.Empty;

    public bool CanSynchronize => !IsSynchronizationInProgress;
    public bool IsSynchronizationProgressVisible => IsSynchronizationInProgress;
    public bool IsProgressIndeterminate => IsSynchronizationInProgress && TotalItemsToSync <= 0;
    public string AccountAddressDisplay => string.IsNullOrWhiteSpace(Account?.DisplayAddress) ? string.Empty : $" ({Account.DisplayAddress})";

    public double SynchronizationProgress
    {
        get
        {
            if (TotalItemsToSync <= 0)
                return 0;

            return ((double)(TotalItemsToSync - RemainingItemsToSync) / TotalItemsToSync) * 100;
        }
    }

    public double SynchronizationProgressValue => SynchronizationProgress;

    private bool _isExternalPropChangeBlocked;

    public void ApplySynchronizationProgress(AccountSynchronizationProgress progress)
    {
        if (progress == null || progress.AccountId != Account.Id)
            return;

        IsSynchronizationInProgress = progress.IsInProgress;
        TotalItemsToSync = progress.TotalUnits;
        RemainingItemsToSync = progress.RemainingUnits;
        SynchronizationStatus = progress.Status ?? string.Empty;
    }

    private void ManageIsCheckedState()
    {
        if (_isExternalPropChangeBlocked)
            return;

        _isExternalPropChangeBlocked = true;

        if (AccountCalendars.All(c => c.IsChecked))
        {
            IsCheckedState = true;
        }
        else if (AccountCalendars.All(c => !c.IsChecked))
        {
            IsCheckedState = false;
        }
        else
        {
            IsCheckedState = null;
        }

        _isExternalPropChangeBlocked = false;
    }

    partial void OnIsCheckedStateChanged(bool? oldValue, bool? newValue)
    {
        if (_isExternalPropChangeBlocked)
            return;

        _isExternalPropChangeBlocked = true;

        if (newValue == null)
        {
            foreach (var calendar in AccountCalendars)
            {
                UpdateCalendarCheckedState(calendar, calendar.IsPrimary);
            }
        }
        else
        {
            foreach (var calendar in AccountCalendars)
            {
                UpdateCalendarCheckedState(calendar, newValue.GetValueOrDefault());
            }
        }

        _isExternalPropChangeBlocked = false;
        CollectiveSelectionStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateCalendarCheckedState(AccountCalendarViewModel accountCalendarViewModel, bool newValue, bool ignoreValueCheck = false)
    {
        var currentValue = accountCalendarViewModel.IsChecked;

        if (currentValue == newValue && !ignoreValueCheck)
            return;

        accountCalendarViewModel.IsChecked = newValue;

        if (_isExternalPropChangeBlocked)
            return;

        CalendarSelectionStateChanged?.Invoke(this, accountCalendarViewModel);
    }

    public void UpdateAccount(MailAccount updatedAccount)
    {
        if (updatedAccount == null || updatedAccount.Id != Account.Id)
            return;

        Account.Name = updatedAccount.Name;
        Account.Address = updatedAccount.Address;
        Account.AccountColorHex = updatedAccount.AccountColorHex;
        Account.AttentionReason = updatedAccount.AttentionReason;
        Account.MergedInboxId = updatedAccount.MergedInboxId;
        AccountColorHex = updatedAccount.AccountColorHex;
        OnPropertyChanged(nameof(Account));
        OnPropertyChanged(nameof(AccountAddressDisplay));
    }
}
