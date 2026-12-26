using AppKit;
using Wino.Core.Domain.Models.Accessibility;

namespace Wino.Mail.MacOS.Infrastructure;

internal enum AccessibilityPaneKind
{
    Navigation,
    List,
    OpenItem,
    Header,
    Body
}

/// <summary>
/// One stop of the Accessibility mode pane keys. <see cref="Container"/> decides which pane holds the first responder;
/// the focus callback decides where focus lands when the pane is entered.
/// </summary>
internal sealed class AccessibilityPane(AccessibilityPaneKind kind, NSView? container, Func<bool>? focus = null)
{
    public AccessibilityPaneKind Kind { get; } = kind;

    public NSView? Container { get; } = container;

    public bool Focus() => focus?.Invoke() ?? AccessibilityPanes.FocusFirst(Container);
}

/// <summary>A page whose regions are stops of Next pane and Previous pane, in that order.</summary>
internal interface IAccessibilityPaneHost
{
    IReadOnlyList<AccessibilityPane> GetAccessibilityPanes();
}

/// <summary>A root page whose main list needs its first load to finish before it can take focus.</summary>
internal interface IAccessibilityListHost
{
    Task FocusListWhenLoadedAsync(bool announceEmpty);
}

/// <summary>
/// AppKit has no keyboard focus apart from the first responder, so a pane is entered by making a view in it first
/// responder. The pane a responder belongs to is found through the view hierarchy; a field editor counts as the text
/// field it edits.
/// </summary>
internal static class AccessibilityPanes
{
    public static NSView? FocusedView(NSWindow? window) => window?.FirstResponder switch
    {
        NSText { FieldEditor: true, Delegate: NSView edited } => edited,
        NSView view => view,
        _ => null
    };

    public static bool IsShown(NSView? view)
        => view is { Window: not null, IsHiddenOrHasHiddenAncestor: false } && view.Frame.Width > 0 && view.Frame.Height > 0;

    public static bool IsWithin(NSView? view, NSView? container)
        => view is not null && container is not null && (view == container || view.IsDescendantOf(container));

    public static bool FocusView(NSView? view)
        => view is not null && IsShown(view) && view.Window!.MakeFirstResponder(view) && view.Window.FirstResponder is not null
           && IsWithin(FocusedView(view.Window), view);

    /// <summary>The first view in the container that takes keyboard focus, in view order.</summary>
    public static bool FocusFirst(NSView? container)
    {
        if (container is null || !IsShown(container)) return false;
        return FindFirstKeyView(container) is { } target && FocusView(target);
    }

    private static NSView? FindFirstKeyView(NSView view)
    {
        if (view.IsHiddenOrHasHiddenAncestor) return null;
        if (view.CanBecomeKeyView) return view;
        foreach (var child in view.Subviews)
            if (FindFirstKeyView(child) is { } found) return found;
        return null;
    }

    /// <summary>The innermost pane that holds <paramref name="focused"/>, or -1.</summary>
    public static int IndexOf(IReadOnlyList<AccessibilityPane> panes, NSView? focused)
    {
        var best = -1;
        for (var index = 0; index < panes.Count; index++)
        {
            if (!IsWithin(focused, panes[index].Container)) continue;
            if (best < 0 || IsWithin(panes[index].Container, panes[best].Container)) best = index;
        }
        return best;
    }

    /// <summary>Moves focus to the next shown pane in <paramref name="direction"/>, wrapping round; skips panes that take no focus.</summary>
    public static bool Cycle(IReadOnlyList<AccessibilityPane> panes, NSView? focused, int direction)
    {
        if (panes.Count == 0) return false;
        var current = IndexOf(panes, focused);
        for (var step = 1; step <= panes.Count; step++)
        {
            var index = current < 0
                ? (direction > 0 ? step - 1 : panes.Count - step)
                : ((current + direction * step) % panes.Count + panes.Count) % panes.Count;
            if (index == current) continue;
            if (panes[index].Focus()) return true;
        }
        return false;
    }

    public static bool FocusKind(IReadOnlyList<AccessibilityPane> panes, AccessibilityPaneKind kind)
    {
        foreach (var pane in panes)
            if (pane.Kind == kind && pane.Focus()) return true;
        return false;
    }

    /// <summary>Waits on the main thread until <paramref name="ready"/> or the timeout; false on timeout or when <paramref name="cancelled"/>.</summary>
    public static async Task<bool> WaitAsync(Func<bool> ready, TimeSpan timeout, Func<bool>? cancelled = null)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!ready())
        {
            if (cancelled?.Invoke() == true || DateTime.UtcNow >= deadline) return false;
            await Task.Delay(50);
        }
        return cancelled?.Invoke() != true;
    }
}

/// <summary>
/// "Stay in place after delete" for a plain table: when the rows the user had selected leave while the table is the
/// first responder, the row that took their place is selected, so the next key acts on it instead of on nothing.
/// The table stays first responder in AppKit; only the selection would be lost.
/// </summary>
internal sealed class AccessibilityTableFocusKeeper(NSTableView table, AccessibilityBehavior accessibility, Func<nint, bool> isSelectable)
{
    private nint _lastSelectedRow = -1;
    private nint _rowCountBefore;
    private bool _hadSelection;

    /// <summary>Call from the table's selection change, outside programmatic restores.</summary>
    public void SelectionChanged()
    {
        if (table.SelectedRowCount > 0) _lastSelectedRow = table.SelectedRow;
    }

    /// <summary>Call before the rows are rebuilt.</summary>
    public void BeforeReload()
    {
        _rowCountBefore = table.RowCount;
        _hadSelection = table.SelectedRowCount > 0;
        if (_hadSelection) _lastSelectedRow = table.SelectedRow;
    }

    /// <summary>Call after the rows are rebuilt and the stored selection is restored. Returns whether a row was selected.</summary>
    public bool AfterReload()
    {
        if (!accessibility.KeepFocusAfterRemoval || !_hadSelection || table.SelectedRowCount > 0 || table.RowCount >= _rowCountBefore
            || _lastSelectedRow < 0 || table.Window is not { } window || !AccessibilityPanes.IsWithin(AccessibilityPanes.FocusedView(window), table))
            return false;

        var count = table.RowCount;
        if (count == 0) return false;
        var start = Math.Min(_lastSelectedRow, count - 1);
        for (var row = start; row < count; row++)
            if (Select(row)) return true;
        for (var row = start - 1; row >= 0; row--)
            if (Select(row)) return true;
        return false;
    }

    private bool Select(nint row)
    {
        if (!isSelectable(row)) return false;
        table.SelectRow(row, false);
        table.ScrollRowToVisible(row);
        return true;
    }
}
