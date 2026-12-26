using System.Diagnostics;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.Linux.Views.Shell;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Lists;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The accessibility options in the mail list: arrow keys that only move the focus (Space opens and stays, Enter opens), Enter
/// into the message text with the caret at the top, mail keys acting on a focused row outside the selection, Next and
/// Previous message, and the focus staying where it was when the focused row goes away. Every path returns at once when
/// its option is not in effect, so the list keeps its own keys.
/// </summary>
internal sealed partial class MailListView
{
    private const int PageRows = 10;
    private const long RemovalFocusMilliseconds = 2000;

    private uint? _accessibilityFocusPosition;
    private int _accessibilityFocusRowCount;
    private long _removalFocusAt;
    private IDisposable? _removalRetry;

    private AccessibilityBehavior? Accessibility => _navigation.Shell?.Accessibility;

    /// <summary>Loaded and without a row: the shell announces it instead of moving the focus.</summary>
    internal bool IsEmptyForAccessibility => !IsReleased && _folderLoaded && !ViewModel.IsInitializingFolder && RowCount == 0;

    internal bool ContainsFocus(Gtk.Widget? focus) => !IsReleased && ShellView.Contains(List, focus);

    partial void SetUpAccessibility()
    {
        var self = _self;
        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        Bindings.Own(GtkSignals.Connect<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => self.Value?.HandleAccessibilityKey(args.Keyval, args.State) ?? false));
        List.AddController(keys);
        Applied += _ => self.Value?.KeepFocusAfterRemoval();
    }

    /// <summary>The mails of the focused row when it is outside the selection and the arrow keys only move the focus.</summary>
    internal IReadOnlyList<Guid>? AccessibilityFocusedItemIds(Gtk.Widget? focus)
    {
        if (!ContainsFocus(focus) || FocusedPosition() is not { } position || EntryAt(position) is not { } entry) return null;
        RememberFocus(position);
        if (Accessibility?.ArrowKeysMoveFocusOnly != true || IsEntrySelected(entry)) return null;
        var row = entry.Row;
        if (row.IsThreadHead) return [.. row.LeafItems.OfType<MailItemViewModel>().Select(static item => item.UniqueId)];
        return row.SourceItem is MailItemViewModel item ? [item.UniqueId] : null;
    }

    /// <summary>Next message and Previous message: the adjacent row opens; focus in the text stays in the new message's text.</summary>
    internal bool OpenAdjacentMessage(int delta, bool keepTextFocus)
    {
        if (IsReleased || !MoveItem(delta)) return false;
        if (keepTextFocus && SelectedEntries() is [{ Row.SourceItem: MailItemViewModel { IsDraft: false } item }])
            _navigation.Shell?.FocusMessageTextWhenLoaded(item.UniqueId);
        return true;
    }

    /// <summary>The row the focus goes back to after the focused row was removed (delete, archive, move).</summary>
    private uint? PendingRemovalFocus()
    {
        if (_removalFocusAt == 0 || Stopwatch.GetElapsedTime(_removalFocusAt).TotalMilliseconds > RemovalFocusMilliseconds || RowCount == 0) return null;
        _removalFocusAt = 0;
        return _accessibilityFocusPosition is { } position ? Math.Min(position, (uint)RowCount - 1) : null;
    }

    private bool HandleAccessibilityKey(uint keyval, Gdk.ModifierType state)
    {
        if (IsReleased || Accessibility is not { } accessibility) return false;
        if ((state & (Gdk.ModifierType.ControlMask | Gdk.ModifierType.ShiftMask | Gdk.ModifierType.AltMask | Gdk.ModifierType.SuperMask)) != 0) return false;
        if (FocusedPosition() is { } current) RememberFocus(current);

        if (accessibility.ArrowKeysMoveFocusOnly && !_selectionMode)
        {
            switch (keyval)
            {
                case Gdk.Constants.KEY_Up or Gdk.Constants.KEY_KP_Up: return MoveFocus(-1);
                case Gdk.Constants.KEY_Down or Gdk.Constants.KEY_KP_Down: return MoveFocus(1);
                case Gdk.Constants.KEY_Page_Up or Gdk.Constants.KEY_KP_Page_Up: return MoveFocus(-PageRows);
                case Gdk.Constants.KEY_Page_Down or Gdk.Constants.KEY_KP_Page_Down: return MoveFocus(PageRows);
                case Gdk.Constants.KEY_Home or Gdk.Constants.KEY_KP_Home: return FocusAt(0);
                case Gdk.Constants.KEY_End or Gdk.Constants.KEY_KP_End: return FocusAt(RowCount - 1);
                case Gdk.Constants.KEY_space or Gdk.Constants.KEY_KP_Space: return OpenFocusedRow(intoText: false);
            }
        }

        if (keyval is Gdk.Constants.KEY_Return or Gdk.Constants.KEY_KP_Enter or Gdk.Constants.KEY_ISO_Enter
            && accessibility.KeysActOnFocusedItem)
            return OpenFocusedRow(accessibility.EnterOpensMessageText);
        return false;
    }

    private bool MoveFocus(int delta)
    {
        if (RowCount == 0) return true;
        long start = FocusedPosition() is { } focused ? focused
            : ListViews.SelectedPositions(Selection) is [var first, ..] ? first
            : delta > 0 ? -1 : RowCount;
        return FocusAt((int)Math.Clamp(start + delta, 0, RowCount - 1));
    }

    private bool FocusAt(int position)
    {
        if (RowCount == 0 || position < 0) return true;
        var target = (uint)Math.Min(position, RowCount - 1);
        FocusRow(target);
        RememberFocus(target);
        return true;
    }

    /// <summary>
    /// Space and Enter on the focused row: it opens (the selection moves to it) and the focus stays on it; with
    /// <paramref name="intoText"/> the message text takes the focus once it has rendered. Several selected rows, select
    /// mode, drafts and thread heads keep the list's own Enter after the row was opened.
    /// </summary>
    private bool OpenFocusedRow(bool intoText)
    {
        if (_selectionMode || FocusedPosition() is not { } position || EntryAt(position) is not { } entry) return false;
        if (SelectedRowCount > 1 && IsEntrySelected(entry)) return false;
        if (SelectedRowCount != 1 || !IsEntrySelected(entry))
        {
            SelectEntries([entry], scrollToFirst: false);
            FocusRow(position);
        }
        RememberFocus(position);
        if (!intoText) return true;
        if (entry.Row.IsThreadHead || entry.Row.SourceItem is not MailItemViewModel { IsDraft: false } item) return false;
        _navigation.Shell?.FocusMessageTextWhenLoaded(item.UniqueId);
        return true;
    }

    private void RememberFocus(uint position)
    {
        _accessibilityFocusPosition = position;
        _accessibilityFocusRowCount = RowCount;
    }

    /// <summary>
    /// "Stay in place after delete": the focused row went away, so the row now at its place takes the focus. GTK moves a
    /// focus that it loses with a recycled row on its own, sometimes to the first row a moment later, so the place is
    /// taken at once and checked again once GTK is done.
    /// </summary>
    private void KeepFocusAfterRemoval()
    {
        if (IsReleased || Accessibility?.KeepFocusAfterRemoval != true || _accessibilityFocusPosition is null) return;
        var removed = RowCount < _accessibilityFocusRowCount;
        _accessibilityFocusRowCount = RowCount;
        if (!removed || RowCount == 0 || List.GetRoot() is not Gtk.Window window || !IsListFocusOrLost(window.GetFocus())) return;
        _removalFocusAt = Stopwatch.GetTimestamp();
        var target = (int)Math.Min(_accessibilityFocusPosition.Value, (uint)RowCount - 1);
        FocusAt(target);
        _removalFocusAt = Stopwatch.GetTimestamp();
        var self = _self;
        _removalRetry?.Dispose();
        _removalRetry = MainLoop.Delay(150, () => self.Value?.ApplyRemovalFocus(target));
    }

    private void ApplyRemovalFocus(int target)
    {
        _removalRetry = null;
        if (IsReleased || target >= RowCount || List.GetRoot() is not Gtk.Window window || !IsListFocusOrLost(window.GetFocus())) return;
        if (FocusedPosition() != (uint)target) FocusAt(target);
        _removalFocusAt = 0;
        Serilog.Log.Debug("Accessibility: focus kept at row {Position} after a removal.", target);
    }

    // A focus on a row widget GTK has taken out of the list counts as lost.
    private bool IsListFocusOrLost(Gtk.Widget? focus)
        => focus is null or Gtk.Paned || ContainsFocus(focus) || !focus.GetMapped();
}
