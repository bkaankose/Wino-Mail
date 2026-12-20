using AppKit;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.MacOS.Views.ToDo;

/// <summary>The To Do parts of Accessibility mode (Windows ToDoPage.Accessibility).</summary>
public sealed partial class ToDoPageViewController : IAccessibilityPaneHost, IAccessibilityListHost
{
    private static readonly TimeSpan ListLoadTimeout = TimeSpan.FromSeconds(15);

    private readonly AccessibilityBehavior _accessibility;
    private readonly AccessibilityAnnouncements _accessibilityAnnouncements;
    private AccessibilityTableFocusKeeper? _focusKeeper;

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    [
        new AccessibilityPane(AccessibilityPaneKind.List, _listSurface, FocusTaskListOrComposer),
        new AccessibilityPane(AccessibilityPaneKind.OpenItem, _detailPane, () => AccessibilityPanes.FocusFirst(_detailPane))
    ];

    private bool FocusTaskList()
    {
        if (_released || !AccessibilityPanes.IsShown(_table) || _table.Window is not { } window) return false;
        var first = _entries.FindIndex(static entry => entry.Item is not null);
        if (first < 0 || !window.MakeFirstResponder(_table)) return false;
        // The task keys act on the selected task, so a list entered with nothing selected selects its first task.
        if (_table.SelectedRowCount == 0) _table.SelectRow(first, false);
        _table.ScrollRowToVisible(_table.SelectedRow);
        return true;
    }

    // An empty list has no row to take focus, so the pane key lands on the field that adds the first task.
    private bool FocusTaskListOrComposer()
    {
        if (FocusTaskList()) return true;
        if (_released || ViewModel.IsLoading || !AccessibilityPanes.IsShown(_quickAdd)) return false;
        _quickAdd.Focus();
        return true;
    }

    async Task IAccessibilityListHost.FocusListWhenLoadedAsync(bool announceEmpty)
    {
        await AccessibilityPanes.WaitAsync(() => !ViewModel.IsLoading, ListLoadTimeout, () => _released);
        // The tasks arrive a moment after loading ends.
        await AccessibilityPanes.WaitAsync(() => _entries.Count > 0 || ViewModel.IsEmpty, TimeSpan.FromSeconds(1), () => _released);
        if (_released) return;
        FocusTaskListOrComposer();
        if (announceEmpty && ViewModel.IsEmpty) _accessibilityAnnouncements.Announce(_emptyTitle.StringValue);
    }

    private AccessibilityTableFocusKeeper FocusKeeper
        => _focusKeeper ??= new AccessibilityTableFocusKeeper(_table, _accessibility, row => EntryAt(row)?.Item is not null);
}
