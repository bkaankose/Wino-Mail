using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The Mail parts of the accessibility options (Windows MailListPage.AccessibilityMode). An NSTableView has no keyboard
/// focus apart from its selection, so a row the keyboard reached without opening it is a <em>highlight</em>: the table
/// selects it, VoiceOver reads it, but the selection is not handed to the ViewModel, so the open message stays. Return
/// and Space open it;
/// a click, a selection from code or any key that does not only move publishes it as before. Mail actions act on the
/// highlighted rows, as Windows acts on the focused row. Every path starts from an effective flag of
/// <see cref="AccessibilityBehavior"/>, so with every option at its default nothing here runs and the list behaves as before.
/// </summary>
public sealed partial class MailListPageViewController : IAccessibilityPaneHost, IAccessibilityListHost
{
    private static readonly TimeSpan ListLoadTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReaderAppearTimeout = TimeSpan.FromSeconds(5);

    private readonly AccessibilityBehavior _accessibility;
    private readonly AccessibilityAnnouncements _accessibilityAnnouncements;
    private bool _highlightPending;
    private bool _deferSelectionPublish;

    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    [
        new AccessibilityPane(AccessibilityPaneKind.List, _listZone, FocusListForAccessibility),
        new AccessibilityPane(AccessibilityPaneKind.OpenItem, _readerZone, FocusOpenItemForAccessibility)
    ];

#if DEBUG
    internal string AccessibilityDebugState()
        => $"opened={ViewModel.SelectedItemsCount} highlighted=[{string.Join(",", _table.SelectedRows.ToArray())}] pending={_highlightPending} pane={_paneChild?.GetType().Name} textFocused={ReaderForAccessibility?.IsMessageTextFocused()}";
#endif

    internal MailRenderingPageViewController? ReaderForAccessibility => _released ? null : _paneChild as MailRenderingPageViewController;

    internal bool IsComposerFocusedForAccessibility(NSResponder? responder) => IsComposerFocused(responder);

    /// <summary>The list as a pane stop: the table, on its selected row, or the first row highlighted.</summary>
    private bool FocusListForAccessibility()
    {
        if (_released || _table.Window is not { } window || !AccessibilityPanes.IsShown(_table) || !window.MakeFirstResponder(_table)) return false;
        if (_table.SelectedRowCount > 0)
        {
            _table.ScrollRowToVisible(_table.SelectedRow);
            return true;
        }
        var first = _entries.FindIndex(static entry => entry.Row is not null);
        if (first >= 0) Highlight(first);
        return true;
    }

    private bool FocusOpenItemForAccessibility()
    {
        if (_released || !AccessibilityPanes.IsShown(_readerZone)) return false;
        return _paneChild switch
        {
            MailRenderingPageViewController reader => reader.FocusMessageText(),
            ComposePageViewController composer => composer.FocusForAccessibility(),
            NSViewController content => AccessibilityPanes.FocusFirst(content.View),
            _ => false
        };
    }

    async Task IAccessibilityListHost.FocusListWhenLoadedAsync(bool announceEmpty)
    {
        await AccessibilityPanes.WaitAsync(() => !ViewModel.IsInitializingFolder, ListLoadTimeout, () => _released);
        if (_released) return;
        if (announceEmpty && _entries.TrueForAll(static entry => entry.Row is null))
            _accessibilityAnnouncements.Announce(Translator.NoMessageEmptyFolder);
        FocusListForAccessibility();
    }

    /// <summary>Selects a row in the table without opening it (see the class summary).</summary>
    private void Highlight(int index)
    {
        _highlightPending = true;
        _restoringSelection = true;
        try { _table.SelectRow(index, false); }
        finally { _restoringSelection = false; }
        _table.ScrollRowToVisible(index);
        SyncSelectionFromTable();
    }

    /// <summary>Hands a highlight to the ViewModel, which opens it like a click.</summary>
    private void PublishHighlight()
    {
        if (!_highlightPending) return;
        _highlightPending = false;
        SyncSelectionFromTable();
    }

    /// <summary>The mails of the highlighted rows while a highlight waits for Return; null otherwise.</summary>
    private IReadOnlyList<MailItemViewModel>? PendingHighlightItems()
    {
        if (!_highlightPending) return null;
        var items = new List<MailItemViewModel>();
        foreach (var index in _table.SelectedRows.ToArray())
            if (RowAt((nint)index) is { } row) items.AddRange(Leaves(row));
        return items.Count > 0 ? items : null;
    }

    /// <summary>
    /// Keys of the table that the accessibility options change. Returns true when the key was used; <paramref name="moveOnly"/>
    /// runs the table's own handling of a key that may only move the highlight.
    /// </summary>
    private bool AccessibilityTableKeyDown(NSEvent theEvent, Action<NSEvent> moveOnly)
    {
        const NSEventModifierMask commandKeys = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask | NSEventModifierMask.AlternateKeyMask;
        if ((theEvent.ModifierFlags & commandKeys) != 0) return false;

        // Return and keypad Enter: open the highlighted message, and with "Enter opens the message text" move into it.
        if (theEvent.KeyCode is 36 or 76 && (theEvent.ModifierFlags & NSEventModifierMask.ShiftKeyMask) == 0)
        {
            var wasPending = _highlightPending;
            if (!wasPending && !_accessibility.EnterOpensMessageText) return false;
            PublishHighlight();
            if (_accessibility.EnterOpensMessageText && RowAt(_table.SelectedRow) is { } row && _table.SelectedRowCount == 1)
                _ = FocusMessageTextAsync(Leaves(row));
            return wasPending || _accessibility.EnterOpensMessageText;
        }

        // Space opens a highlighted message (Windows: Space opens the focused row); without a highlight it does what it did.
        if (theEvent.KeyCode == 49 && _highlightPending && (theEvent.ModifierFlags & NSEventModifierMask.ShiftKeyMask) == 0)
        {
            PublishHighlight();
            return true;
        }

        // Up, Down, Home, End, Page Up and Page Down (with Shift they extend the highlight).
        if (_accessibility.ArrowKeysMoveFocusOnly && theEvent.KeyCode is 125 or 126 or 115 or 119 or 116 or 121)
        {
            _deferSelectionPublish = true;
            try { moveOnly(theEvent); }
            finally { _deferSelectionPublish = false; }
            return true;
        }
        return false;
    }

    /// <summary>A selection change made by the table itself: deferred while an arrow key only moves.</summary>
    private void AccessibilitySelectionChanging() => _highlightPending = _deferSelectionPublish;

    /// <summary>"Enter opens the message text": once the reader shows one of <paramref name="mails"/>, its text takes focus at the top.</summary>
    private async Task FocusMessageTextAsync(IReadOnlyList<MailItemViewModel> mails)
    {
        try
        {
            var ids = mails.Where(static mail => !mail.IsDraft).Select(static mail => mail.MailCopy.UniqueId).ToHashSet();
            if (ids.Count == 0) return;
            await AccessibilityPanes.WaitAsync(() => _paneChild is MailRenderingPageViewController, ReaderAppearTimeout, () => _released);
            if (!_released && _paneChild is MailRenderingPageViewController reader)
                await reader.FocusMessageTextWhenLoadedAsync(ids.Contains, caretAtTop: true);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The message text could not take focus.");
        }
    }

    /// <summary>Escape in the message text: back to the message's row. False when the row already has focus.</summary>
    internal bool ReturnToListFromMessageText()
    {
        if (!_accessibility.EnterOpensMessageText || _paneChild is not MailRenderingPageViewController reader || !reader.IsMessageTextFocused() || reader.IsFindBarShown) return false;
        return _table.Window?.MakeFirstResponder(_table) == true;
    }

    /// <summary>Next message and Previous message: opens the adjacent row; focus in the text stays in the text.</summary>
    internal bool OpenAdjacentMessageForAccessibility(int offset)
    {
        if (_released) return false;
        var keepFocusInText = _paneChild is MailRenderingPageViewController reader && reader.IsMessageTextFocused();
        var current = _table.SelectedRowCount > 0 ? (int)(offset > 0 ? _table.SelectedRows.LastIndex : _table.SelectedRows.FirstIndex) : -1;
        var index = current;
        do index += offset;
        while (index >= 0 && index < _entries.Count && _entries[index].Row is null);
        if (index < 0 || index >= _entries.Count || _entries[index].Row is not { } row) return current >= 0;

        // The row takes focus first even when the text had it: the reader is reused for the next message, so VoiceOver
        // says nothing unless focus leaves it, and the row tells which message opened before its text is read.
        _highlightPending = false;
        _table.SelectRow(index, false);
        _table.ScrollRowToVisible(index);
        _table.Window?.MakeFirstResponder(_table);
        if (keepFocusInText) _ = FocusMessageTextAsync(Leaves(row));
        return true;
    }

    /// <summary>
    /// "Stay in place after delete" when the removed message is not replaced by the next one (Auto select next item is
    /// off): the row that took its place is highlighted, so the list keeps a position without opening anything.
    /// </summary>
    private bool ShouldHighlightAfterRemoval()
        => _accessibility.KeepFocusAfterRemoval && _table.Window is { } window && AccessibilityPanes.IsWithin(AccessibilityPanes.FocusedView(window), _table);
}
