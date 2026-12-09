using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.Views.ToDo;

public sealed partial class ToDoPage : IAccessibilityPaneHost, IAccessibilityListHost
{
    private static readonly TimeSpan ListLoadTimeout = TimeSpan.FromSeconds(15);
    private const int ListRealizeAttempts = 20;

    private readonly AccessibilityBehavior _accessibility = App.Current.Services.GetRequiredService<AccessibilityBehavior>();
    private AccessibilityListFocusKeeper? _listFocusKeeper;

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    (AccessibilityPane[])[
        new(AccessibilityPaneKind.List, TaskSurface, FocusTaskListOrComposer),
        new(AccessibilityPaneKind.OpenItem, DetailPane, () => AccessibilityPanes.FocusFirst(DetailPane))
    ];

    private bool FocusTaskList()
    {
        if (!AccessibilityPanes.IsShown(TaskListView))
            return AccessibilityPanes.FocusFirst(this);

        var index = TaskListView.SelectedIndex >= 0 ? TaskListView.SelectedIndex : 0;
        if (TaskListView.Items.Count == 0 ||
            TaskListView.ContainerFromIndex(index) is not { } container ||
            !AccessibilityPanes.FocusElement(container))
        {
            return false;
        }

        // Focus from code does not select, and the task keys act on the selected task.
        if (_accessibility.KeysActOnFocusedItem && TaskListView.SelectedIndex < 0)
            TaskListView.SelectedIndex = index;

        return true;
    }

    // An empty list has no row to take focus, so the pane key lands on the field that adds the first task.
    private bool FocusTaskListOrComposer()
        => FocusTaskList() ||
           (!ViewModel.IsLoading && TaskListView.Items.Count == 0 &&
            (AccessibilityPanes.FocusElement(ComposerTextBox) || AccessibilityPanes.FocusElement(ListFilterTextBox)));

    async Task IAccessibilityListHost.FocusListWhenLoadedAsync(bool announceEmpty)
    {
        var deadline = DateTime.UtcNow + ListLoadTimeout;
        while (ViewModel.IsLoading && DateTime.UtcNow < deadline && !IsPreparedForClose)
            await Task.Delay(50);

        if (IsPreparedForClose)
            return;

        // The tasks arrive a moment after loading ends and their rows only after a layout pass.
        for (var attempt = 0; attempt < ListRealizeAttempts && !IsPreparedForClose; attempt++)
        {
            TaskListView.UpdateLayout();
            if (FocusTaskList())
                return;

            if (!ViewModel.IsEmpty && attempt + 1 < ListRealizeAttempts)
                await Task.Delay(50);
            else
                break;
        }

        // The field is turned on once the accounts are read, a moment after the tasks.
        for (var waited = 0; !ComposerTextBox.IsEnabled && ViewModel.IsQuickAddVisible && waited < 20 && !IsPreparedForClose; waited++)
            await Task.Delay(50);

        if (!ComposerTextBox.Focus(Microsoft.UI.Xaml.FocusState.Keyboard))
            AccessibilityPanes.FocusFirst(this);

        if (announceEmpty && ViewModel.IsEmpty)
            App.Current.Services.GetRequiredService<AccessibilityAnnouncements>().Announce(ViewModel.EmptyStateTitle);
    }

    private void AttachAccessibility()
        => _listFocusKeeper ??= new AccessibilityListFocusKeeper(TaskListView, () => _accessibility.KeepFocusAfterRemoval);

    private void DetachAccessibility()
    {
        _listFocusKeeper?.Detach();
        _listFocusKeeper = null;
    }
}
