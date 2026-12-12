using System;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class PrivacySecurityPage : PrivacySecurityPageAbstract
{
    public PrivacySecurityPage()
    {
        InitializeComponent();

        Loaded += (_, _) => ViewModel.PropertyChanged += ViewModelPropertyChanged;
        Unloaded += (_, _) => ViewModel.PropertyChanged -= ViewModelPropertyChanged;
    }

    // An organization policy can change the mode while the page is open.
    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.SelectedMode))
            SyncModeSelection();
    }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();

        Bindings.Update();
    }

    private void ModePicker_Loaded(object sender, RoutedEventArgs e) => SyncModeSelection();

    private void ModePicker_SelectionChanged(ItemsView sender, ItemsViewSelectionChangedEventArgs args)
    {
        // A disabled ItemsView hides its selection, so a managed picker stays enabled and snaps back instead.
        if (sender.SelectedItem is RemoteContentModeOption option && (ViewModel.CanChangeRemoteContent || option.Mode == ViewModel.SelectedMode))
            option.IsSelected = true;
        else
            SyncModeSelection();
    }

    // A mode is always active, so Ctrl+click deselection snaps back to the saved mode.
    private void SyncModeSelection()
    {
        var index = Array.FindIndex(ViewModel.ModeOptions, option => option.Mode == ViewModel.SelectedMode);

        if (index >= 0 && !ReferenceEquals(ModePicker.SelectedItem, ViewModel.ModeOptions[index]))
            ModePicker.Select(index);
    }
}
