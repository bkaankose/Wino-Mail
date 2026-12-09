using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Mail.Controls.Core;
using VirtualKey = Windows.System.VirtualKey;
using WinRT;

namespace Wino.Mail.Controls.MailListView;

public partial class WinoMailListView
{
    /// <summary>
    /// When set, the arrow, Home, End and page keys move keyboard focus without changing the selection, so a message
    /// opens only on Space or Enter. Pointer input is unchanged.
    /// </summary>
    public bool IsFocusOnlyArrowNavigation { get; set; }

    /// <summary>When set, Enter and the UI Automation Invoke pattern on a single message raise <see cref="ItemActivated"/>.</summary>
    public bool IsItemActivationEnabled { get; set; }

    /// <summary>Enter or Invoke opened one message from the keyboard. Thread heads, drafts and multi-select never raise it here.</summary>
    public event EventHandler<MailListItemActivatedEventArgs>? ItemActivated;

    /// <summary>
    /// When set, removing the open or focused mail never drops keyboard focus to the first control of the window: a
    /// removed focused row hands focus to its neighbour, and <see cref="SelectionRemoved"/> tells the host what took
    /// the place of a removed selection.
    /// </summary>
    public bool KeepFocusOnRemoval { get; set; }

    /// <summary>The whole selection was removed from the list. Raised only while <see cref="KeepFocusOnRemoval"/> is set.</summary>
    public event EventHandler<MailListSelectionRemovedEventArgs>? SelectionRemoved;

    private MailListRow? _removedSelectionNeighbor;
    private FocusedRowAnchor _focusedRowAnchor;

    private readonly record struct FocusedRowAnchor(bool IsSet, Guid FocusedId, Guid? SuccessorId, Guid? PredecessorId);

    private FocusedRowAnchor CaptureFocusedRowAnchor()
    {
        if (_projection is null || GetFocusedRow() is not { } row)
        {
            return default;
        }

        var index = _projection.GetVisibleRowIndex(row);
        return new FocusedRowAnchor(
            true,
            row.SourceItem.StableId,
            _projection.GetRowAtVisibleIndex(index + 1)?.SourceItem.StableId,
            index > 0 ? _projection.GetRowAtVisibleIndex(index - 1)?.SourceItem.StableId : null);
    }

    private void KeepFocusAfterRemoval(MailListRow? replacement, bool focusWasInsideList)
    {
        var neighbor = _removedSelectionNeighbor;
        _removedSelectionNeighbor = null;
        var focusedAnchor = _focusedRowAnchor;
        _focusedRowAnchor = default;

        if (neighbor is not null)
        {
            if (replacement is null && focusWasInsideList)
            {
                FocusRowWhenRealized(neighbor);
            }

            SelectionRemoved?.Invoke(this, new MailListSelectionRemovedEventArgs(replacement?.SourceItem, neighbor.SourceItem));
            return;
        }

        // A focused row outside the selection was removed, for example after acting on it with "Only move focus".
        if (focusedAnchor.IsSet && _projection is not null && _projection.FindItem(focusedAnchor.FocusedId) is null &&
            (ResolveVisibleRow(focusedAnchor.SuccessorId) ?? ResolveVisibleRow(focusedAnchor.PredecessorId)) is { } focusTarget)
        {
            FocusRowWhenRealized(focusTarget);
        }
    }

    private void FocusRowWhenRealized(MailListRow row) =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_disposed || _projection?.FindRow(row.SourceItem.StableId) is not { } current)
            {
                return;
            }

            if (ContainerFromItem(current) is null)
            {
                ScrollIntoView(current);
                UpdateLayout();
            }

            FocusRow(current);
        });

    /// <summary>
    /// Moves keyboard focus from <paramref name="row"/> to the row after it, else the one before it, so removing the
    /// row does not drop focus to the first control of the window. Returns whether focus moved.
    /// </summary>
    public bool FocusNeighborBeforeRemoval(MailListRow row)
    {
        if (_projection is null)
        {
            return false;
        }

        var index = _projection.GetVisibleRowIndex(row);
        if (index < 0)
        {
            return false;
        }

        var neighbor = _projection.GetRowAtVisibleIndex(index + 1) ?? (index > 0 ? _projection.GetRowAtVisibleIndex(index - 1) : null);
        if (neighbor is null)
        {
            return false;
        }

        if (ContainerFromItem(neighbor) is null)
        {
            ScrollIntoView(neighbor);
            UpdateLayout();
        }

        return FocusRow(neighbor);
    }

    /// <summary>The row that has keyboard focus, or null when focus is not on a row.</summary>
    [DynamicWindowsRuntimeCast(typeof(WinoMailListViewItem))]
    public MailListRow? GetFocusedRow()
    {
        if (XamlRoot is null || FocusManager.GetFocusedElement(XamlRoot) is not WinoMailListViewItem { Row: { } row } item)
        {
            return null;
        }

        return ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(item), this) ? row : null;
    }

    /// <summary>Focuses the selected row, else the first row, else the list itself.</summary>
    public bool FocusSelectedOrFirstRow()
    {
        if (!_uiDispatcherQueue.HasThreadAccess)
        {
            return false;
        }

        var row = SelectedItem as MailListRow ?? _projection?.GetRowAtVisibleIndex(0);
        if (row is not null)
        {
            if (ContainerFromItem(row) is null)
            {
                ScrollIntoView(row);
                UpdateLayout();
            }

            if (FocusRow(row))
            {
                return true;
            }
        }

        return Focus(FocusState.Keyboard);
    }

    /// <summary>
    /// Opens the message <paramref name="offset"/> rows from the open one, in the order the rows are shown. Returns the
    /// message that was opened.
    /// </summary>
    public IMailListSourceItem? OpenAdjacentRow(int offset, bool focusRow = true)
    {
        if (_projection is null || offset == 0)
        {
            return null;
        }

        var current = SelectedItem as MailListRow ?? GetFocusedRow();
        var index = current is null ? -1 : _projection.GetVisibleRowIndex(current);
        if (index < 0 || _projection.GetRowAtVisibleIndex(index + offset) is not { } target)
        {
            return null;
        }

        if (ContainerFromItem(target) is null)
        {
            ScrollIntoView(target);
            UpdateLayout();
        }

        SelectedItem = target;
        if (focusRow)
        {
            FocusRow(target);
        }

        return target.SourceItem;
    }

    /// <summary>Called by the row's automation peer for the Invoke pattern.</summary>
    internal bool TryActivateRow(MailListRow row)
    {
        if (!IsItemActivationEnabled || row.IsThreadHead || SelectedItems.Count > 1 || SelectionMode == ListViewSelectionMode.Multiple)
        {
            return false;
        }

        if (!ReferenceEquals(SelectedItem, row) || SelectedItems.Count != 1)
        {
            SelectedItem = row;
        }

        FocusRow(row);
        ItemActivated?.Invoke(this, new MailListItemActivatedEventArgs(row.SourceItem));
        return true;
    }

    private bool TryHandleAccessibilityKey(KeyRoutedEventArgs e)
    {
        if (_projection is null ||
            e.OriginalSource is not WinoMailListViewItem { Row: { } row } ||
            IsKeyDown(VirtualKey.Control) ||
            IsKeyDown(VirtualKey.Shift) ||
            IsKeyDown(VirtualKey.Menu))
        {
            return false;
        }

        if (e.Key == VirtualKey.Enter)
        {
            return TryOpenFromKeyboard(row, activate: IsItemActivationEnabled);
        }

        if (!IsFocusOnlyArrowNavigation)
        {
            return false;
        }

        if (e.Key == VirtualKey.Space)
        {
            return TryOpenFromKeyboard(row, activate: false);
        }

        var index = _projection.GetVisibleRowIndex(row);
        if (index < 0)
        {
            return false;
        }

        var target = e.Key switch
        {
            VirtualKey.Up => index - 1,
            VirtualKey.Down => index + 1,
            VirtualKey.Home => 0,
            VirtualKey.End => _projection.RowCount - 1,
            VirtualKey.PageUp => Math.Max(0, index - GetRowsPerPage()),
            VirtualKey.PageDown => Math.Min(_projection.RowCount - 1, index + GetRowsPerPage()),
            _ => -2
        };

        if (target == -2)
        {
            return false;
        }

        // At either end the key is still consumed, or the list would select the row it moves to.
        if (_projection.GetRowAtVisibleIndex(target) is not { } targetRow)
        {
            return true;
        }

        if (ContainerFromItem(targetRow) is null)
        {
            ScrollIntoView(targetRow);
            UpdateLayout();
        }

        FocusRow(targetRow);
        return true;
    }

    // Thread heads and a multi-selection keep today's Enter and Space.
    private bool TryOpenFromKeyboard(MailListRow row, bool activate)
    {
        if (row.IsThreadHead || SelectionMode == ListViewSelectionMode.Multiple || (SelectedItems.Count > 1 && IsSelected(row)))
        {
            return false;
        }

        if (activate)
        {
            return TryActivateRow(row);
        }

        if (!IsFocusOnlyArrowNavigation)
        {
            return false;
        }

        if (!ReferenceEquals(SelectedItem, row) || SelectedItems.Count != 1)
        {
            SelectedItem = row;
        }

        return FocusRow(row);
    }

    private int GetRowsPerPage()
    {
        var rowHeight = SelectedItem is MailListRow selected && ContainerFromItem(selected) is FrameworkElement container && container.ActualHeight > 0
            ? container.ActualHeight
            : 48;

        return Math.Max(1, (int)((_scrollViewer?.ViewportHeight ?? ActualHeight) / rowHeight) - 1);
    }

    /// <summary>
    /// Moves keyboard focus to the row that shows a mail, or to its thread head when the mail is
    /// inside a collapsed thread. Selection does not change.
    /// </summary>
    public bool FocusItem(Guid stableId)
    {
        if (!_uiDispatcherQueue.HasThreadAccess || ResolveVisibleRow(stableId) is not { } row)
        {
            return false;
        }

        if (ContainerFromItem(row) is null)
        {
            ScrollIntoView(row);
            UpdateLayout();
        }

        return FocusRow(row);
    }

    // Tree conventions for threads: Right expands a collapsed thread, Left collapses an expanded
    // one, and Left on a message inside a thread moves to the thread. Mirrored in right-to-left layouts.
    [DynamicWindowsRuntimeCast(typeof(WinoMailListViewItem))]
    protected override void OnPreviewKeyDown(KeyRoutedEventArgs e)
    {
        if ((IsFocusOnlyArrowNavigation || IsItemActivationEnabled) && TryHandleAccessibilityKey(e))
        {
            e.Handled = true;
            return;
        }

        if (e.Key is VirtualKey.Left or VirtualKey.Right &&
            e.OriginalSource is WinoMailListViewItem { Row: { } row } &&
            !IsKeyDown(VirtualKey.Control) &&
            !IsKeyDown(VirtualKey.Shift) &&
            !IsKeyDown(VirtualKey.Menu) &&
            TryHandleThreadArrowKey(row, opens: (e.Key == VirtualKey.Right) == (FlowDirection == FlowDirection.LeftToRight)))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private bool TryHandleThreadArrowKey(MailListRow row, bool opens)
    {
        if (_projection is null)
        {
            return false;
        }

        if (row.IsThreadHead)
        {
            if (opens && row.IsExpanded)
            {
                return GetFirstChildRow(row) is { } firstChild && MoveToRow(firstChild);
            }

            if (!opens && !row.IsExpanded)
            {
                return false;
            }

            if (opens)
            {
                ExpandThread(row.ThreadKey);
            }
            else
            {
                CollapseThread(row.ThreadKey);
            }

            KeepFocusOnThreadHead(row.ThreadKey);
            return true;
        }

        return row.IsThreadChild &&
            !opens &&
            _projection.FindThreadHead(row.ThreadKey) is { } head &&
            MoveToRow(head);
    }

    private MailListRow? GetFirstChildRow(MailListRow head)
    {
        if (_projection is null)
        {
            return null;
        }

        var headIndex = _projection.GetVisibleRowIndex(head);
        return headIndex >= 0 &&
            _projection.GetRowAtVisibleIndex(headIndex + 1) is { IsThreadChild: true } child &&
            string.Equals(child.ThreadKey, head.ThreadKey, StringComparison.Ordinal)
                ? child
                : null;
    }

    // Matches Up and Down: outside multi-select the selection follows keyboard focus, unless the arrows only move focus.
    private bool MoveToRow(MailListRow row)
    {
        if (!IsFocusOnlyArrowNavigation && SelectionMode != ListViewSelectionMode.Multiple && !ReferenceEquals(SelectedItem, row))
        {
            SelectedItem = row;
        }

        return FocusRow(row);
    }

    // The projection change can recycle the focused container; focus then falls to the next
    // control in tab order or to a row that took the head's slot, so the head is focused again
    // once the rows are laid out.
    private void KeepFocusOnThreadHead(string threadKey) =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_disposed && _projection?.FindThreadHead(threadKey) is { } head)
            {
                FocusRow(head);
            }
        });

    [DynamicWindowsRuntimeCast(typeof(Control))]
    private bool FocusRow(MailListRow row)
    {
        if (ContainerFromItem(row) is not Control container)
        {
            return false;
        }

        return container.FocusState != FocusState.Unfocused || container.Focus(FocusState.Keyboard);
    }
}
