using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class VirtualFolderEditorPage : VirtualFolderEditorPageAbstract
{
    // ItemsView raises SelectionChanged while it takes its items source, before the page has shown the ViewModel's choice.
    private bool _isApplyingAccountSelection = true;
    private bool _isAccountSelectionRefreshPending;

    public VirtualFolderEditorPage()
    {
        InitializeComponent();
    }

    public ObservableCollection<VirtualFolderAccountChoice> AccountChoices { get; } = [VirtualFolderAccountChoice.AllAccounts];

    private void PageLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged += ViewModelPropertyChanged;
        ViewModel.Accounts.CollectionChanged += AccountsCollectionChanged;
        _isApplyingAccountSelection = false;
        RebuildAccountChoices();
    }

    private void PageUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModelPropertyChanged;
        ViewModel.Accounts.CollectionChanged -= AccountsCollectionChanged;
        _isApplyingAccountSelection = true;
        DetachAccountOptions();
    }

    private void AccountsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => RebuildAccountChoices();

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VirtualFolderEditorPageViewModel.IsAllAccounts))
            ApplyAccountSelection();
    }

    private void AccountOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VirtualFolderAccountOption.IsChecked))
            ApplyAccountSelection();
    }

    private void DetachAccountOptions()
    {
        foreach (var choice in AccountChoices)
        {
            if (choice.Option is { } option)
                option.PropertyChanged -= AccountOptionPropertyChanged;
        }
    }

    private void RebuildAccountChoices()
    {
        _isApplyingAccountSelection = true;

        try
        {
            DetachAccountOptions();

            while (AccountChoices.Count > 1)
                AccountChoices.RemoveAt(AccountChoices.Count - 1);

            foreach (var option in ViewModel.Accounts)
            {
                option.PropertyChanged += AccountOptionPropertyChanged;
                AccountChoices.Add(VirtualFolderAccountChoice.For(option));
            }
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }

        _isAccountSelectionRefreshPending = true;
        ApplyAccountSelection();
    }

    // ItemsView does not show a selection made before its items are realized, so it is applied again after the next layout.
    private void AccountsLayoutUpdated(object? sender, object e)
    {
        if (!_isAccountSelectionRefreshPending || AccountsItemsView.ActualHeight <= 0)
            return;

        _isAccountSelectionRefreshPending = false;
        ApplyAccountSelection(refresh: true);
    }

    /// <summary>Shows the ViewModel's account choice as the selection: "All accounts" alone, or the checked accounts.</summary>
    private void ApplyAccountSelection() => ApplyAccountSelection(refresh: false);

    private void ApplyAccountSelection(bool refresh)
    {
        if (_isApplyingAccountSelection)
            return;

        _isApplyingAccountSelection = true;

        try
        {
            for (var index = 0; index < AccountChoices.Count; index++)
            {
                var choice = AccountChoices[index];
                var shouldSelect = choice.Option is { } option ? !ViewModel.IsAllAccounts && option.IsChecked : ViewModel.IsAllAccounts;

                var isSelected = AccountsItemsView.IsSelected(index);

                if (shouldSelect && isSelected && refresh)
                {
                    AccountsItemsView.Deselect(index);
                    isSelected = false;
                }

                if (shouldSelect == isSelected)
                    continue;

                if (shouldSelect)
                    AccountsItemsView.Select(index);
                else
                    AccountsItemsView.Deselect(index);
            }
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }
    }

    /// <summary>
    /// Picking "All accounts" clears the single accounts; picking an account while "All accounts" is on turns it off.
    /// </summary>
    private void AccountsSelectionChanged(ItemsView sender, ItemsViewSelectionChangedEventArgs args)
    {
        if (_isApplyingAccountSelection || AccountChoices.Count == 0)
            return;

        var allSelected = sender.IsSelected(0);
        var anyAccountSelected = false;

        for (var index = 1; index < AccountChoices.Count; index++)
            anyAccountSelected |= sender.IsSelected(index);

        _isApplyingAccountSelection = true;

        try
        {
            if (allSelected && (!ViewModel.IsAllAccounts || !anyAccountSelected))
            {
                ViewModel.IsAllAccounts = true;

                foreach (var option in ViewModel.Accounts)
                    option.IsChecked = false;
            }
            else
            {
                ViewModel.IsAllAccounts = false;

                for (var index = 1; index < AccountChoices.Count; index++)
                {
                    if (AccountChoices[index].Option is { } option)
                        option.IsChecked = sender.IsSelected(index);
                }
            }
        }
        finally
        {
            _isApplyingAccountSelection = false;
        }

        ApplyAccountSelection();
    }

    private void PresetClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is VirtualFolderPresetOption preset)
            ViewModel.ApplyPreset(preset);
    }

    private async void ChangeAppearanceClicked(object sender, RoutedEventArgs e)
        => await ViewModel.ChooseIconAndColorsAsync();

    private async void MatchingFoldersFlyoutOpening(object sender, object e)
        => await ViewModel.LoadMatchingFoldersAsync();

    private async void ChooseFoldersClicked(object sender, RoutedEventArgs e)
        => await ViewModel.PickFoldersAsync();

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RemovePickedFolderClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: VirtualFolderPickedFolderItem item })
            ViewModel.RemovePickedFolder(item);
    }

    private void AddConditionClicked(object sender, RoutedEventArgs e)
        => ViewModel.AddCondition();

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void RemoveConditionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MailFilterConditionEditorItem item })
            ViewModel.RemoveCondition(item);
    }

    private async void DeleteClicked(object sender, RoutedEventArgs e)
        => await ViewModel.DeleteAsync();

    private void CancelClicked(object sender, RoutedEventArgs e)
        => ViewModel.Cancel();

    private async void SaveClicked(object sender, RoutedEventArgs e)
        => await ViewModel.SaveAsync();
}
