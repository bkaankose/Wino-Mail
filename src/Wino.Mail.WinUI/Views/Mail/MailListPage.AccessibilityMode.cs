using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.MailListView;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Helpers;
using WinRT;

namespace Wino.Mail.WinUI.Views.Mail;

/// <summary>
/// The Mail parts of Accessibility mode, built only on what the mail list already offers. Every path starts from an
/// effective flag of <see cref="AccessibilityBehavior"/>, so with the mode off the list, its keys and its selection
/// behave exactly as before.
/// </summary>
public sealed partial class MailListPage : IAccessibilityPaneHost, IAccessibilityListHost, IAccessibilityRemovalHost
{
    private static readonly TimeSpan ListLoadTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReaderAppearTimeout = TimeSpan.FromSeconds(5);

    private readonly AccessibilityBehavior _accessibility = App.Current.Services.GetRequiredService<AccessibilityBehavior>();
    private readonly AccessibilityAnnouncements _accessibilityAnnouncements = App.Current.Services.GetRequiredService<AccessibilityAnnouncements>();
    private readonly IPreferencesService _accessibilityPreferences = App.Current.Services.GetRequiredService<IPreferencesService>();

    private MailItemViewModel? _accessibilityActiveMail;
    private Guid? _accessibilityRemovalFocusTarget;

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    (AccessibilityPane[])[
        new(AccessibilityPaneKind.List, this, FocusListForAccessibility),
        new(AccessibilityPaneKind.OpenItem, RenderingGrid, FocusOpenItemForAccessibility)
    ];

    private bool FocusListForAccessibility()
    {
        if (MailListView.SelectedItem is MailListRow selected && MailListView.FocusItem(selected.SourceItem.StableId))
            return true;

        if (MailListView.Items.Count > 0 && MailListView.Items[0] is MailListRow first && MailListView.FocusItem(first.SourceItem.StableId))
            return true;

        return MailListView.Focus(FocusState.Keyboard);
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private bool FocusOpenItemForAccessibility()
    {
        if (!AccessibilityPanes.IsShown(RenderingGrid))
            return false;

        return RenderingFrame.Content switch
        {
            MailRenderingPage reader => reader.FocusMessageText(),
            ComposePage composer => composer.FocusForAccessibility(),
            DependencyObject content => AccessibilityPanes.FocusFirst(content),
            _ => false
        };
    }

    async Task IAccessibilityListHost.FocusListWhenLoadedAsync(bool announceEmpty)
    {
        var deadline = DateTime.UtcNow + ListLoadTimeout;
        while (ViewModel.IsInitializingFolder && DateTime.UtcNow < deadline && !IsPreparedForClose)
            await Task.Delay(50);

        if (IsPreparedForClose)
            return;

        if (ViewModel.MailCollection.Count == 0)
        {
            if (announceEmpty)
                _accessibilityAnnouncements.Announce(Translator.NoMessageEmptyFolder);
            else
                FocusListForAccessibility();

            return;
        }

        MailListView.UpdateLayout();
        FocusListForAccessibility();
    }

    private void AttachAccessibilityMode()
    {
        _accessibilityPreferences.PreferenceChanged -= AccessibilityPreferenceChanged;
        _accessibilityPreferences.PreferenceChanged += AccessibilityPreferenceChanged;
        ApplyAccessibilityListOptions();
    }

    private void DetachAccessibilityMode()
        => _accessibilityPreferences.PreferenceChanged -= AccessibilityPreferenceChanged;

    private void AccessibilityPreferenceChanged(object? sender, string propertyName)
    {
        if (AccessibilityBehavior.IsAccessibilityPreference(propertyName) || propertyName == nameof(IPreferencesService.AutoSelectNextItem))
            DispatcherQueue.TryEnqueue(ApplyAccessibilityListOptions);
    }

    /// <summary>
    /// "Only move focus; Enter opens" turns off the list's selection following focus, and "Stay in place after delete"
    /// selects the neighbour of a removed message, which also keeps focus in the list. Otherwise both keep their usual values.
    /// </summary>
    private void ApplyAccessibilityListOptions()
    {
        var selectionFollowsFocus = !_accessibility.ArrowKeysMoveFocusOnly;
        if (MailListView.SingleSelectionFollowsFocus != selectionFollowsFocus)
            MailListView.SingleSelectionFollowsFocus = selectionFollowsFocus;

        MailListView.SelectAdjacentOnRemoval = _accessibilityPreferences.AutoSelectNextItem || _accessibility.KeepFocusAfterRemoval;
    }

    /// <summary>
    /// "Only move focus; Enter opens": the list selects with Extended selection whatever SingleSelectionFollowsFocus
    /// says, so the page moves focus itself for the plain navigation keys and Space opens the focused message. Enter
    /// opens a message and moves into its text.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(WinoMailListViewItem))]
    private void MailListViewPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_accessibility.ArrowKeysMoveFocusOnly && TryMoveFocusOnly(e))
        {
            e.Handled = true;
            return;
        }

        var isEnter = e.Key == VirtualKey.Enter && _accessibility.EnterOpensMessageText;
        var isSpace = e.Key == VirtualKey.Space && _accessibility.ArrowKeysMoveFocusOnly;
        if (!isEnter && !isSpace)
            return;

        if (e.OriginalSource is not WinoMailListViewItem { Row: { IsThreadHead: false } row } item ||
            !ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(item), MailListView) ||
            IsModifierDown(VirtualKey.Control) || IsModifierDown(VirtualKey.Shift) || IsModifierDown(VirtualKey.Menu) ||
            MailListView.SelectionMode == ListViewSelectionMode.Multiple ||
            (MailListView.SelectedItems.Count > 1 && item.IsSelected))
        {
            return;
        }

        if (isEnter && row.SourceItem is not MailItemViewModel { IsDraft: false })
            return;

        if (!ReferenceEquals(MailListView.SelectedItem, row) || MailListView.SelectedItems.Count != 1)
            MailListView.SelectedItem = row;

        e.Handled = true;

        if (isEnter && row.SourceItem is MailItemViewModel mail)
            _ = FocusMessageTextAsync(mail.MailCopy.UniqueId);
    }

    private const int FocusPageRows = 10;

    [DynamicWindowsRuntimeCast(typeof(WinoMailListViewItem))]
    private bool TryMoveFocusOnly(KeyRoutedEventArgs e)
    {
        var offset = e.Key switch
        {
            VirtualKey.Down => 1,
            VirtualKey.Up => -1,
            VirtualKey.PageDown => FocusPageRows,
            VirtualKey.PageUp => -FocusPageRows,
            VirtualKey.End => int.MaxValue,
            VirtualKey.Home => int.MinValue,
            _ => 0
        };

        if (offset == 0 ||
            e.OriginalSource is not WinoMailListViewItem { Row: { } row } item ||
            !ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(item), MailListView) ||
            IsModifierDown(VirtualKey.Control) || IsModifierDown(VirtualKey.Shift) || IsModifierDown(VirtualKey.Menu) ||
            MailListView.SelectionMode == ListViewSelectionMode.Multiple)
        {
            return false;
        }

        var step = offset > 0 ? 1 : -1;
        var remaining = Math.Abs((long)offset);
        var targetId = row.SourceItem.StableId;
        while (remaining-- > 0 && MailListView.GetAdjacentVisibleItem(targetId, step) is { } next)
            targetId = next.StableId;

        // At either end the key does nothing, as in the list itself.
        if (targetId != row.SourceItem.StableId)
            MailListView.FocusItem(targetId);

        return true;
    }

    private static bool IsModifierDown(VirtualKey key)
        => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    [DynamicWindowsRuntimeCast(typeof(WinoMailListViewItem))]
    private MailListRow? GetFocusedMailListRow()
    {
        if (XamlRoot is null || FocusManager.GetFocusedElement(XamlRoot) is not WinoMailListViewItem { Row: { } row } item)
            return null;

        return ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(item), MailListView) ? row : null;
    }

    private async Task FocusMessageTextAsync(Guid mailUniqueId)
    {
        var deadline = DateTime.UtcNow + ReaderAppearTimeout;
        while (RenderingFrame.Content is not MailRenderingPage && DateTime.UtcNow < deadline && !IsPreparedForClose)
            await Task.Delay(50);

        if (RenderingFrame.Content is MailRenderingPage reader)
            await reader.FocusMessageTextWhenLoadedAsync(mailUniqueId, caretAtTop: true);
    }

    /// <summary>Next message and Previous message: opens the adjacent row; focus in the text stays in the text.</summary>
    internal bool OpenAdjacentMessageForAccessibility(int offset)
    {
        // The row takes focus first even when the text had it: the view is reused for the next message, so a screen
        // reader says nothing unless focus leaves it, and the row tells which message opened before its text is read.
        var keepFocusInText = RenderingFrame.Content is MailRenderingPage reader && reader.IsMessageTextFocused();
        var current = MailListView.SelectedItem as MailListRow ?? GetFocusedMailListRow();
        if (current is null ||
            MailListView.GetAdjacentVisibleItem(current.SourceItem.StableId, offset) is not { } target ||
            !MailListView.FocusItem(target.StableId) ||
            GetFocusedMailListRow() is not { } targetRow)
        {
            return MailListView.SelectionSnapshot.ActiveItem is not null;
        }

        MailListView.SelectedItem = targetRow;

        if (keepFocusInText && targetRow.SourceItem is MailItemViewModel { IsDraft: false } mail)
            _ = FocusMessageTextAsync(mail.MailCopy.UniqueId);

        return true;
    }

    /// <summary>
    /// "Stay in place after delete": when the open message was removed while its text had focus and its neighbour
    /// opened in its place, the neighbour's text takes focus.
    /// </summary>
    private void TrackActiveMailForAccessibility(MailListSelectionSnapshot snapshot)
    {
        var previous = _accessibilityActiveMail;
        var next = snapshot.ActiveItem as MailItemViewModel;
        _accessibilityActiveMail = next;

        if (!_accessibility.KeepFocusAfterRemoval ||
            previous is null ||
            next is not { IsDraft: false } ||
            ReferenceEquals(previous, next) ||
            ViewModel.MailCollection.ContainsMailUniqueId(previous.MailCopy.UniqueId) ||
            RenderingFrame.Content is not MailRenderingPage reader ||
            !reader.IsMessageTextFocused())
        {
            return;
        }

        _ = FocusMessageTextAsync(next.MailCopy.UniqueId);
    }

    /// <summary>
    /// With "Only move focus" the Delete key acts on a focused row outside the selection, like the keyboard shortcuts do.
    /// Returns false when the key should keep its usual meaning.
    /// </summary>
    private bool TryDeleteFocusedRowForAccessibility()
    {
        if (!_accessibility.ArrowKeysMoveFocusOnly ||
            GetFocusedMailListRow() is not { } row ||
            MailListView.SelectedItems.Contains(row))
        {
            return false;
        }

        var mails = row.LeafItems
            .OfType<MailItemViewModel>()
            .Select(item => item.MailCopy)
            .ToList();
        if (mails.Count == 0)
            return false;

        _accessibilityRemovalFocusTarget = _accessibility.KeepFocusAfterRemoval ? FocusNeighborBeforeRemoval(row) : null;
        _ = DeleteFocusedRowAsync(mails);
        return true;
    }

    private async Task DeleteFocusedRowAsync(List<Wino.Core.Domain.Entities.Mail.MailCopy> mails)
    {
        var result = await ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.SoftDelete, mails));
        if (result is { IsSuccess: true, QueuedCount: > 0 })
            _accessibilityAnnouncements.Announce(AccessibilityAnnouncements.GetMailOperationResult(MailOperation.SoftDelete));

        KeepFocusOnRemovalTarget();
    }

    /// <summary>
    /// Moves focus from a row that is about to be removed to the row after it, else the one before it, so focus does not
    /// fall to the first control of the window. Returns the mail that took focus.
    /// </summary>
    private Guid? FocusNeighborBeforeRemoval(MailListRow row)
    {
        var stableId = row.SourceItem.StableId;
        var neighbor = MailListView.GetAdjacentVisibleItem(stableId, 1) ?? MailListView.GetAdjacentVisibleItem(stableId, -1);
        return neighbor is not null && MailListView.FocusItem(neighbor.StableId) ? neighbor.StableId : null;
    }

    // The removal can recycle the containers, so the row that took focus is focused again once the rows are laid out.
    private void KeepFocusOnRemovalTarget()
    {
        if (_accessibilityRemovalFocusTarget is not { } target)
            return;

        _accessibilityRemovalFocusTarget = null;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!IsPreparedForClose && GetFocusedMailListRow() is null &&
                !(RenderingFrame.Content is MailRenderingPage reader && reader.IsMessageTextFocused()))
            {
                MailListView.FocusItem(target);
            }
        });
    }

    /// <summary>
    /// "Stay in place after delete" for the delete and archive keys on a focused row outside the selection. A selected
    /// row needs nothing here: the list selects its neighbour and keeps focus itself.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(WinoMailListViewItem))]
    void IAccessibilityRemovalHost.PrepareKeyboardRemoval(WinoApplicationMode mode, KeyboardShortcutAction action, object? focusedElement)
    {
        _accessibilityRemovalFocusTarget = null;
        if (!_accessibility.KeepFocusAfterRemoval ||
            !_accessibility.ArrowKeysMoveFocusOnly ||
            mode != WinoApplicationMode.Mail ||
            action is not (KeyboardShortcutAction.Delete or KeyboardShortcutAction.ToggleArchive) ||
            focusedElement is not WinoMailListViewItem { IsSelected: false, Row: { } row } item ||
            !ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(item), MailListView))
        {
            return;
        }

        _accessibilityRemovalFocusTarget = FocusNeighborBeforeRemoval(row);
    }

    void IAccessibilityRemovalHost.CompleteKeyboardRemoval() => KeepFocusOnRemovalTarget();
}
