using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Contacts;
using Wino.Mail.ViewModels;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class ContactEditPage : ContactEditPageAbstract
{
    public ContactEditPage() => InitializeComponent();

    // The editor opens from Ctrl+N or a New contact button while focus is in the mode switcher, which the page's own
    // navigation focus leaves alone. The editor always takes focus into its first field instead.
    protected override bool MovesFocusAfterNavigation => false;

    private void ContactEditPage_Loaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Bindings.Update();
        SelectCategoryNavigationItem();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, FocusFirstField);
    }

    private void FocusFirstField()
    {
        if (!IsLoaded || ReferenceEquals(KeyboardFocusRecovery.FindHostPage(KeyboardFocusRecovery.GetFocusedElement(XamlRoot)), this))
            return;

        if (DisplayNameTextBox.Visibility == Visibility.Visible && DisplayNameTextBox.IsEnabled)
            KeyboardFocusRecovery.TryFocus(DisplayNameTextBox);
        else if (FocusManager.FindFirstFocusableElement(this) is { } target)
            KeyboardFocusRecovery.TryFocus(target);
    }

    private void ContactEditPage_Unloaded(object sender, RoutedEventArgs e)
        => ViewModel.PropertyChanged -= ViewModel_PropertyChanged;

    private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModel.PreviewPhotoBytes) or nameof(ViewModel.PreviewPhotoPath))
            Bindings.Update();
        else if (e.PropertyName == nameof(ViewModel.SelectedCategory))
            SelectCategoryNavigationItem();
    }

    [DynamicWindowsRuntimeCast(typeof(NavigationViewItem))]
    private void CategoryNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem selectedItem)
            return;

        ViewModel.SelectedCategory = selectedItem switch
        {
            _ when ReferenceEquals(selectedItem, ContactInformationNavigationItem) => ContactEditorCategory.ContactInformation,
            _ when ReferenceEquals(selectedItem, WorkNavigationItem) => ContactEditorCategory.Work,
            _ when ReferenceEquals(selectedItem, AddressNavigationItem) => ContactEditorCategory.Address,
            _ when ReferenceEquals(selectedItem, OtherNavigationItem) => ContactEditorCategory.Other,
            _ when ReferenceEquals(selectedItem, NotesNavigationItem) => ContactEditorCategory.Notes,
            _ => ViewModel.SelectedCategory
        };
    }

    private void SelectCategoryNavigationItem()
    {
        if (CategoryNavigation is null)
            return;

        CategoryNavigation.SelectedItem = ViewModel.SelectedCategory switch
        {
            ContactEditorCategory.Work => WorkNavigationItem,
            ContactEditorCategory.Address => AddressNavigationItem,
            ContactEditorCategory.Other => OtherNavigationItem,
            ContactEditorCategory.Notes => NotesNavigationItem,
            _ => ContactInformationNavigationItem
        };
    }

    // With nothing picked the box shows only its placeholder, which screen readers do not read as the value.
    public string GetDestinationAutomationName(ContactCreateDestination? destination)
        => destination is null ? Translator.ContactEditor_SaveToChosenOnSaveAutomationName : Translator.ContactEditor_SaveTo;

    public Visibility GetContactInformationCategoryVisibility(ContactEditorCategory category)
        => category == ContactEditorCategory.ContactInformation ? Visibility.Visible : Visibility.Collapsed;

    public Visibility GetWorkCategoryVisibility(ContactEditorCategory category)
        => category == ContactEditorCategory.Work ? Visibility.Visible : Visibility.Collapsed;

    public Visibility GetAddressCategoryVisibility(ContactEditorCategory category)
        => category == ContactEditorCategory.Address ? Visibility.Visible : Visibility.Collapsed;

    public Visibility GetOtherCategoryVisibility(ContactEditorCategory category)
        => category == ContactEditorCategory.Other ? Visibility.Visible : Visibility.Collapsed;

    public Visibility GetNotesCategoryVisibility(ContactEditorCategory category)
        => category == ContactEditorCategory.Notes ? Visibility.Visible : Visibility.Collapsed;

    private void ContactEditPage_LosingFocus(UIElement sender, LosingFocusEventArgs args)
        => ViewModel.MarkDirty();

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void RemoveEmail_Click(object sender, RoutedEventArgs e)
        => ViewModel.RemoveEmailCommand.Execute((sender as Button)?.DataContext as ContactEmailAddress);

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void RemovePhone_Click(object sender, RoutedEventArgs e)
        => ViewModel.RemovePhoneCommand.Execute((sender as Button)?.DataContext as ContactPhoneNumber);

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void RemoveImAddress_Click(object sender, RoutedEventArgs e)
        => ViewModel.RemoveImAddressCommand.Execute((sender as Button)?.DataContext as ContactImAddress);

    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void RemoveRelation_Click(object sender, RoutedEventArgs e)
        => ViewModel.RemoveRelationCommand.Execute((sender as Button)?.DataContext as ContactRelation);
}
