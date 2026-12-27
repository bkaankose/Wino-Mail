#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;

namespace Wino.Mail.ViewModels.Data;

/// <summary>What the page does with the items of a group. The group itself only knows which ones are meant.</summary>
public sealed record SecurityItemActions(
    Func<SecurityItemGroupViewModel, Task> Import,
    Func<IReadOnlyList<SecurityItemViewModel>, Task> Export,
    Func<SecurityItemViewModel, Task> BackUp,
    Func<SecurityItemViewModel, Task> Copy,
    Func<IReadOnlyList<SecurityItemViewModel>, Task> Remove);

/// <summary>One list of the signature and encryption page: certificates or keys, the user's own or of other people.</summary>
public sealed partial class SecurityItemGroupViewModel(string id, bool isOwn, string title, string description, string emptyText, SecurityItemActions actions) : ObservableObject
{
    private bool _isUpdatingSelection;

    /// <summary>A stable name for automation ids; it is never shown.</summary>
    public string Id { get; } = id;

    public bool IsOwn { get; } = isOwn;

    public string Title { get; } = title;

    public string Description { get; } = description;

    public string EmptyText { get; } = emptyText;

    public string ImportName => string.Format(CultureInfo.CurrentCulture, Translator.SecurityItems_GroupActionName, Translator.Buttons_Import, Title);

    public string SelectName => string.Format(CultureInfo.CurrentCulture, Translator.SecurityItems_GroupActionName, Translator.SecurityItems_Select, Title);

    public ObservableCollection<SecurityItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    public partial bool IsSelecting { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    public bool CanSelect => Items.Count > 1 && !IsSelecting && IsExpanded;

    public int SelectedCount => Items.Count(static item => item.IsSelected);

    public bool HasSelection => SelectedCount > 0;

    public string SelectedText => string.Format(CultureInfo.CurrentCulture, Translator.ContactsPage_SelectedContactsCount, SelectedCount);

    /// <summary>True for every item, false for none, null for some.</summary>
    public bool? AreAllSelected => SelectedCount switch
    {
        0 => false,
        var count when count == Items.Count => true,
        _ => null
    };

    /// <summary>Replaces the items and keeps the open ones open.</summary>
    public void SetItems(IEnumerable<SecurityItemViewModel> items)
    {
        var expanded = Items.Where(static item => item.IsExpanded).Select(static item => item.Identifier).ToHashSet();

        Items.Clear();
        foreach (var item in items)
        {
            item.IsExpanded = expanded.Contains(item.Identifier);
            Items.Add(item);
        }

        IsEmpty = Items.Count == 0;
        IsSelecting = false;
        OnPropertyChanged(nameof(CanSelect));
        OnSelectionChanged();
    }

    internal void OnSelectionChanged()
    {
        if (_isUpdatingSelection) return;

        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(AreAllSelected));
        ExportSelectedCommand.NotifyCanExecuteChanged();
        RemoveSelectedCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsSelectingChanged(bool value)
    {
        if (!value) SelectItems(false);
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (!value) IsSelecting = false;
    }

    private void SelectItems(bool isSelected)
    {
        _isUpdatingSelection = true;
        foreach (var item in Items) item.IsSelected = isSelected;
        _isUpdatingSelection = false;
        OnSelectionChanged();
    }

    [RelayCommand]
    private void StartSelection() => IsSelecting = true;

    [RelayCommand]
    private void CancelSelection() => IsSelecting = false;

    [RelayCommand]
    private void ToggleSelectAll() => SelectItems(AreAllSelected != true);

    [RelayCommand]
    private Task ImportAsync() => actions.Import(this);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task ExportSelectedAsync() => actions.Export([.. Items.Where(static item => item.IsSelected)]);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task RemoveSelectedAsync() => actions.Remove([.. Items.Where(static item => item.IsSelected)]);

    [RelayCommand]
    private Task ExportItemAsync(SecurityItemViewModel item) => actions.Export([item]);

    [RelayCommand]
    private Task BackUpItemAsync(SecurityItemViewModel item) => actions.BackUp(item);

    [RelayCommand]
    private Task CopyItemAsync(SecurityItemViewModel item) => actions.Copy(item);

    [RelayCommand]
    private Task RemoveItemAsync(SecurityItemViewModel item) => actions.Remove([item]);
}
