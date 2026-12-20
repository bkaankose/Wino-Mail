using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.WinUI.Helpers;
using WinRT;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class ContactsPage : IAccessibilityPaneHost, IAccessibilityListHost
{
    private static readonly TimeSpan ListLoadTimeout = TimeSpan.FromSeconds(15);

    private readonly AccessibilityBehavior _accessibility = App.Current.Services.GetRequiredService<AccessibilityBehavior>();
    private AccessibilityListFocusKeeper? _listFocusKeeper;

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    (AccessibilityPane[])[
        new(AccessibilityPaneKind.List, ContactsListView, FocusContactList),
        new(AccessibilityPaneKind.OpenItem, DetailPane, () => AccessibilityPanes.FocusFirst(DetailPane))
    ];

    private bool FocusContactList()
    {
        if (ContactsListView.Items.Count == 0)
            return false;

        var index = ContactsListView.SelectedIndex >= 0 ? ContactsListView.SelectedIndex : 0;
        if (ContactsListView.ContainerFromIndex(index) is null)
        {
            ContactsListView.ScrollIntoView(ContactsListView.Items[index]);
            ContactsListView.UpdateLayout();
        }

        return ContactsListView.ContainerFromIndex(index) is { } container && AccessibilityPanes.FocusElement(container);
    }

    async Task IAccessibilityListHost.FocusListWhenLoadedAsync(bool announceEmpty)
    {
        var deadline = DateTime.UtcNow + ListLoadTimeout;
        while (ViewModel.IsLoading && DateTime.UtcNow < deadline && !IsPreparedForClose)
            await Task.Delay(50);

        if (IsPreparedForClose)
            return;

        ContactsListView.UpdateLayout();
        if (!FocusContactList() && announceEmpty && ViewModel.IsEmpty)
            App.Current.Services.GetRequiredService<AccessibilityAnnouncements>().Announce(Translator.ContactsPage_NoContacts);
    }

    private void AttachAccessibility()
    {
        if (_listFocusKeeper is not null)
            return;

        _listFocusKeeper = new AccessibilityListFocusKeeper(ContactsListView, () => _accessibility.KeepFocusAfterRemoval);
        ContactsListView.PreviewKeyDown += ContactsListPreviewKeyDownForAccessibility;
    }

    private static bool IsKeyDown(VirtualKey key)
        => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void DetachAccessibility()
    {
        _listFocusKeeper?.Detach();
        _listFocusKeeper = null;
        ContactsListView.PreviewKeyDown -= ContactsListPreviewKeyDownForAccessibility;
    }

    // The letter headers of the grouped list take arrow-key focus and are spoken as a stop of their own; with the pane
    // and item keys on, Up and Down go from contact to contact and select it, as they do between contacts of one letter.
    [DynamicWindowsRuntimeCast(typeof(Control))]
    [DynamicWindowsRuntimeCast(typeof(ListViewItem))]
    private void ContactsListPreviewKeyDownForAccessibility(object sender, KeyRoutedEventArgs e)
    {
        if (!_accessibility.PaneAndItemKeys ||
            e.Key is not (VirtualKey.Up or VirtualKey.Down) ||
            IsKeyDown(VirtualKey.Shift) || IsKeyDown(VirtualKey.Control) || IsKeyDown(VirtualKey.Menu) ||
            ContactsListView.XamlRoot is null)
        {
            return;
        }

        var focused = KeyboardFocusRecovery.GetFocusedElement(ContactsListView.XamlRoot);
        var index = -1;
        for (var element = focused; element is not null && index < 0; element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
        {
            if (element is ListViewItem container)
                index = ContactsListView.IndexFromContainer(container);
        }

        if (index < 0)
            return;

        e.Handled = true;
        var target = index + (e.Key == VirtualKey.Down ? 1 : -1);
        if (target < 0 || target >= ContactsListView.Items.Count)
            return;

        var item = ContactsListView.Items[target];
        if (ContactsListView.ContainerFromIndex(target) is null)
        {
            ContactsListView.ScrollIntoView(item);
            ContactsListView.UpdateLayout();
        }

        ContactsListView.SelectedItem = item;
        if (ContactsListView.ContainerFromIndex(target) is Control targetContainer)
            targetContainer.Focus(FocusState.Keyboard);
    }
}
