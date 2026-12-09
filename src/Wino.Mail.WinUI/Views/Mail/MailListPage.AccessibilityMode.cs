using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Controls.MailListView;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.Views.Mail;

/// <summary>
/// The Mail parts of Accessibility mode. Every path starts from an effective flag of <see cref="AccessibilityBehavior"/>,
/// so with the mode off the list, Enter, Escape and selection behave exactly as before.
/// </summary>
public sealed partial class MailListPage : IAccessibilityPaneHost, IAccessibilityListHost
{
    private static readonly TimeSpan ListLoadTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReaderAppearTimeout = TimeSpan.FromSeconds(5);

    private readonly AccessibilityBehavior _accessibility = App.Current.Services.GetRequiredService<AccessibilityBehavior>();
    private readonly AccessibilityAnnouncements _accessibilityAnnouncements = App.Current.Services.GetRequiredService<AccessibilityAnnouncements>();
    private readonly IPreferencesService _accessibilityPreferences = App.Current.Services.GetRequiredService<IPreferencesService>();

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    (AccessibilityPane[])[
        new(AccessibilityPaneKind.List, this, FocusListForAccessibility),
        new(AccessibilityPaneKind.OpenItem, RenderingGrid, FocusOpenItemForAccessibility)
    ];

    private bool FocusListForAccessibility() => MailListView.FocusSelectedOrFirstRow();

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
                MailListView.FocusSelectedOrFirstRow();

            return;
        }

        MailListView.UpdateLayout();
        MailListView.FocusSelectedOrFirstRow();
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
        if (AccessibilityBehavior.IsAccessibilityPreference(propertyName))
            DispatcherQueue.TryEnqueue(ApplyAccessibilityListOptions);
    }

    private void ApplyAccessibilityListOptions()
    {
        MailListView.IsFocusOnlyArrowNavigation = _accessibility.ArrowKeysMoveFocusOnly;
        MailListView.IsItemActivationEnabled = _accessibility.EnterOpensMessageText;
        MailListView.KeepFocusOnRemoval = _accessibility.KeepFocusAfterRemoval;
    }

    /// <summary>"Enter opens the message text": once the reader shows the message, its text takes focus at the top.</summary>
    private async void MailListViewItemActivated(object? sender, MailListItemActivatedEventArgs e)
    {
        if (!_accessibility.EnterOpensMessageText || e.Item is not MailItemViewModel { IsDraft: false } mail)
            return;

        await FocusMessageTextAsync(mail.MailCopy.UniqueId);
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
        if (MailListView.OpenAdjacentRow(offset, focusRow: true) is not MailItemViewModel { IsDraft: false } mail)
            return MailListView.SelectionSnapshot.ActiveItem is not null;

        if (keepFocusInText)
            _ = FocusMessageTextAsync(mail.MailCopy.UniqueId);

        return true;
    }

    /// <summary>
    /// "Stay in place after delete": when the open message was removed while its text had focus and the next one
    /// opened, the new message's text takes focus.
    /// </summary>
    private void MailListViewSelectionRemoved(object? sender, MailListSelectionRemovedEventArgs e)
    {
        if (!_accessibility.KeepFocusAfterRemoval)
            return;

        var wasInText = RenderingFrame.Content is MailRenderingPage reader && reader.IsMessageTextFocused();
        if (!wasInText)
            return;

        if (e.Replacement is MailItemViewModel { IsDraft: false } replacement)
        {
            MailListView.FocusItem(replacement.StableId);
            _ = FocusMessageTextAsync(replacement.MailCopy.UniqueId);
            return;
        }

        if (e.Neighbor is { } neighbor)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => MailListView.FocusItem(neighbor.StableId));
    }

    /// <summary>
    /// With "Only move focus" the Delete key acts on a focused row outside the selection, like the keyboard shortcuts do.
    /// Returns false when the key should keep its usual meaning.
    /// </summary>
    private bool TryDeleteFocusedRowForAccessibility()
    {
        if (!_accessibility.ArrowKeysMoveFocusOnly ||
            MailListView.GetFocusedRow() is not { } row ||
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

        if (_accessibility.KeepFocusAfterRemoval)
            MailListView.FocusNeighborBeforeRemoval(row);

        _ = DeleteFocusedRowAsync(mails);
        return true;
    }

    /// <summary>"Stay in place after delete": the one selected row hands focus to its neighbour before it is removed.</summary>
    private void MoveFocusOffSelectedRowForAccessibility()
    {
        if (_accessibility.KeepFocusAfterRemoval &&
            MailListView.GetFocusedRow() is { } row &&
            MailListView.SelectedItems.Count == 1 &&
            MailListView.SelectedItems.Contains(row))
        {
            MailListView.FocusNeighborBeforeRemoval(row);
        }
    }

    private async Task DeleteFocusedRowAsync(List<Wino.Core.Domain.Entities.Mail.MailCopy> mails)
    {
        var result = await ViewModel.ExecuteMailOperationAsync(new MailOperationPreperationRequest(MailOperation.SoftDelete, mails));
        if (result is { IsSuccess: true, QueuedCount: > 0 })
            _accessibilityAnnouncements.Announce(AccessibilityAnnouncements.GetMailOperationResult(MailOperation.SoftDelete));
    }
}
