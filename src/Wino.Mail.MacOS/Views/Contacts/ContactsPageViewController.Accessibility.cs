using AppKit;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Contacts;

/// <summary>The Contacts parts of Accessibility mode (Windows ContactsPage.Accessibility).</summary>
public sealed partial class ContactsPageViewController : IAccessibilityPaneHost, IAccessibilityListHost
{
    private static readonly TimeSpan ListLoadTimeout = TimeSpan.FromSeconds(15);

    private readonly AccessibilityBehavior _accessibility;
    private AccessibilityTableFocusKeeper? _focusKeeper;
    private NSView? _listPane;

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    [
        new AccessibilityPane(AccessibilityPaneKind.List, _listPane, FocusContactList),
        new AccessibilityPane(AccessibilityPaneKind.OpenItem, _detailPane, () => AccessibilityPanes.FocusFirst(_detailPane))
    ];

    /// <summary>The table on its selected contact; opening a contact is left to the arrow keys, as a click would.</summary>
    private bool FocusContactList()
    {
        if (_released || !AccessibilityPanes.IsShown(_table) || _table.Window is not { } window || !window.MakeFirstResponder(_table)) return false;
        if (_table.SelectedRowCount > 0) _table.ScrollRowToVisible(_table.SelectedRow);
        return true;
    }

    async Task IAccessibilityListHost.FocusListWhenLoadedAsync(bool announceEmpty)
    {
        await AccessibilityPanes.WaitAsync(() => !ViewModel.IsLoading, ListLoadTimeout, () => _released);
        if (_released) return;
        if (!FocusContactList()) AccessibilityPanes.FocusFirst(View);
    }

    private AccessibilityTableFocusKeeper FocusKeeper
        => _focusKeeper ??= new AccessibilityTableFocusKeeper(_table, _accessibility, row => row >= 0 && row < _entries.Count && _entries[(int)row].Contact is not null);
}
