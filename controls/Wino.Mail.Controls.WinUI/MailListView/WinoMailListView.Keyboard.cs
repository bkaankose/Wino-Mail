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
            if (opens == row.IsExpanded)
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
            ResolveThreadHead(row.ThreadKey) is { } head &&
            FocusRow(head);
    }

    // The projection change can recycle the focused container; focus then falls to the next
    // control in tab order, so the head is focused again once the rows are laid out.
    private void KeepFocusOnThreadHead(string threadKey) =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_disposed && ResolveThreadHead(threadKey) is { } head)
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
