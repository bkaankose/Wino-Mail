using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Shell;
using Wino.Presentation.AppKit;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.MacOS.Views.Shell;

/// <summary>
/// The shell pane: the current mode's menu rendered with the Windows row anatomy (New item,
/// accounts, folders, section headers, calendars, task lists, contact filters) over the blurred
/// theme backdrop, and the mode switcher card at the bottom. The shell owns the ViewModel
/// lifetime; this controller only presents and forwards clicks.
/// </summary>
internal sealed partial class ShellSidebarViewController : NSViewController
{
    /// <summary>Extra height above the first virtual folder of the block over More, holding its separator (the separator row's height).</summary>
    private const double VirtualFolderSeparatorHeight = 9;

    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly Action<IMenuItem> _invoke;
    private readonly Action<WinoApplicationMode> _selectMode;
    private readonly Action<IMenuItem> _attention;
    private readonly ShellPaneContext _context;
    private readonly ShellSidebarMenuContext? _menus;
    private readonly ShellOutlineView _outline = new();
    private readonly NSMenu _contextMenu = new() { AutoEnablesItems = false };
    private readonly Rows _rows;
    private readonly Selection _selection;
    private readonly WinoModeSwitcher _switcher = new();
    private bool _applyingSelection;
    private bool _handlesSelection;
    private IMenuItem? _selectedItem;
    private nint _selectionHandledRow = -1;

    public ShellSidebarViewController(IDispatcher dispatcher, Action<Exception> error, Action<IMenuItem> invoke,
        Action<WinoApplicationMode> selectMode, Action<IMenuItem> attention, ShellPaneContext context, ShellSidebarMenuContext? menus = null)
    {
        _menus = menus;
        _dispatcher = dispatcher;
        _error = error;
        _invoke = invoke;
        _selectMode = selectMode;
        _attention = attention;
        _context = context;
        _rows = new Rows(this);
        _selection = new Selection(this);
    }

    /// <summary>
    /// Return or Space on the selected row (Accessibility mode, "Go to the list after choosing a folder or list"). Returns
    /// whether the key was used; otherwise the outline handles it as before.
    /// </summary>
    public Func<IMenuItem, bool>? KeyboardChoice { get; set; }

    /// <summary>The pane as a stop of the Accessibility mode pane keys: the outline, on its selected row.</summary>
    internal bool FocusForAccessibility()
    {
        if (!ViewLoaded || _outline.Window is not { } window || !window.MakeFirstResponder(_outline)) return false;
        if (_outline.SelectedRow >= 0) _outline.ScrollRowToVisible(_outline.SelectedRow);
        return true;
    }

    private bool ChooseSelectedRowFromKeyboard()
    {
        if (KeyboardChoice is not { } choice || _outline.SelectedRow < 0 || _outline.ItemAtRow(_outline.SelectedRow) is not Node node) return false;
        try { return choice(node.Item); }
        catch (Exception exception) { _error(exception); return true; }
    }

    public override void LoadView()
    {
        var column = new NSTableColumn("menu") { ResizingMask = NSTableColumnResizing.Autoresizing };
        _outline.AddColumn(column);
        _outline.OutlineTableColumn = column;
        _outline.HeaderView = null;
        _outline.Style = NSTableViewStyle.Plain;
        _outline.SelectionHighlightStyle = NSTableViewSelectionHighlightStyle.Regular;
        _outline.BackgroundColor = NSColor.Clear;
        _outline.RowSizeStyle = NSTableViewRowSizeStyle.Custom;
        _outline.RowHeight = 36;
        _outline.IntercellSpacing = new CoreGraphics.CGSize(0, 2);
        _outline.FloatsGroupRows = false;
        _outline.IndentationPerLevel = (nfloat)ShellPaneRows.ChildIndent;
        _outline.IndentationMarkerFollowsCell = false;
        _outline.AutoresizesOutlineColumn = true;
        _outline.ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.FirstColumnOnly;
        _outline.AllowsEmptySelection = true;
        _outline.AllowsMultipleSelection = false;
        _outline.FocusRingType = NSFocusRingType.None;
        _outline.DataSource = _rows;
        _outline.Delegate = _selection;
        _outline.Activated += Clicked;
        _outline.KeyboardChoice = ChooseSelectedRowFromKeyboard;
        // Right clicks build the row's context menu; NSTableView then outlines the clicked row natively.
        _outline.Menu = _contextMenu;
        _outline.PrepareMenu = PrepareContextMenu;
        WinoAccessibility.Label(_outline, Translator.KeyboardShortcuts_ModeMail);
        SetUpMailDrop();

        var scroll = new NSScrollView
        {
            DocumentView = _outline,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            BorderType = NSBorderType.NoBorder,
            TranslatesAutoresizingMaskIntoConstraints = false
        };

        var root = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(new WinoPaneBackdropView(), root);
        WinoLayout.Fill(new WinoSurfaceView { Fill = WinoThemeSurfaces.NavigationFill }, root);
        root.AddSubview(scroll);
        root.AddSubview(_switcher);
        _switcher.ModeSelected += (_, mode) => _selectMode(mode);
        NSLayoutConstraint.ActivateConstraints(
        [
            scroll.TopAnchor.ConstraintEqualTo(root.SafeAreaLayoutGuide.TopAnchor, 4),
            scroll.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            scroll.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            scroll.BottomAnchor.ConstraintEqualTo(_switcher.TopAnchor),
            _switcher.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            _switcher.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            _switcher.BottomAnchor.ConstraintEqualTo(root.BottomAnchor)
        ]);
        View = root;
        WinoStyle.AccentChanged += AccentChanged;
#if DEBUG
        RegisterDebugCommands();
#endif
    }

    /// <summary>Selected titles and the selection fill use the accent colour, so visible rows are redrawn when it changes.</summary>
    private void AccentChanged(object? sender, EventArgs args) => NSApplication.SharedApplication.BeginInvokeOnMainThread(ReconfigureVisibleRows);

    /// <summary>
    /// Re-applies every visible row's text and state in place, for a new language or accent. ReloadData would
    /// bypass the row bookkeeping and break the inserts of a menu rebuild that lands right after it.
    /// </summary>
    public void ReconfigureVisibleRows()
    {
        if (!ViewLoaded) return;
        var visible = _outline.RowsInRect(_outline.VisibleRect());
        for (nint row = visible.Location; row < visible.Location + visible.Length; row++)
        {
            if (_outline.ItemAtRow(row) is Node node) _selection.Configure(_outline.GetView(0, row, false), node.Item, row);
            if (_outline.GetRowView(row, false) is { } rowView) rowView.NeedsDisplay = true;
        }
    }

    /// <summary>Replaces the menu shown in the pane.</summary>
    public void Bind(ShellMenu? menu)
    {
        _handlesSelection = menu?.HandlesSelection == true;
        _rows.Bind(menu?.Items);
    }

    /// <summary>Re-lays every row after a setting that changes row content or height.</summary>
    public void ReloadRows()
    {
        if (!ViewLoaded) return;
        _outline.ReloadData();
        ApplySelection();
    }

    /// <summary>Highlights the mode segment; the switch itself goes through the shell.</summary>
    public void SetMode(WinoApplicationMode mode)
    {
        if (_switcher.Selected == mode) return;
        _switcher.Selected = mode;
        AccentChanged(null, EventArgs.Empty);
    }

    /// <summary>
    /// Outside Mail an account row only scopes the pane (People lists that account's address books), so the
    /// browsed account is marked by weight instead of a second accent selection beside the selected row.
    /// </summary>
    private bool AccountRowsScopeThePane => _switcher.Selected != WinoApplicationMode.Mail;

    /// <summary>Offers only the modes the accounts provide and the user kept (Windows AppModeFooterSwitcherControl).</summary>
    public void SetModeVisibility(AppModeVisibility? visibility) => _switcher.SetVisibleModes(visibility?.VisibleModes);

    public void SetModeSwitcherStyle(ModeSwitcherStyle style) => _switcher.SelectionStyle = style;

    /// <summary>Reflects the ViewModel's selected menu item without re-invoking it.</summary>
    public void SetSelectedItem(IMenuItem? item)
    {
        _selectedItem = item;
        ApplySelection();
    }

    private void ApplySelection()
    {
        if (!ViewLoaded) return;
        _applyingSelection = true;
        try
        {
            if (_selectedItem is null || !_handlesSelection || !_rows.TryGetNode(_selectedItem, out var node))
            {
                _outline.DeselectAll(null);
                return;
            }
            // A group keeps the expansion its user chose (MenuItemBase.Expand skips groups too).
            for (var parent = _selectedItem.ParentMenuItem; parent is not null; parent = parent.ParentMenuItem)
                if (parent is not (MergedAccountMenuItem or AccountGroupMenuItem) && _rows.TryGetNode(parent, out var parentNode)) _outline.ExpandItem(parentNode);
            var row = _outline.RowForItem(node);
            if (row >= 0) _outline.SelectRow(row, false);
            else _outline.DeselectAll(null);
        }
        finally { _applyingSelection = false; }
    }

    private bool IsSelectable(IMenuItem item)
        => _handlesSelection && ShellMenuItemRules.IsInteractive(item) && ShellMenuItemRules.SelectsOnInvoked(item) && ShellMenuItemRules.IsEnabled(item);

    /// <summary>Mouse clicks: rows that do not select still invoke, and parents toggle their children.</summary>
    private void Clicked(object? sender, EventArgs args)
    {
        var row = _outline.ClickedRow;
        if (row < 0 || _outline.ItemAtRow(row) is not Node node) return;
        var item = node.Item;
        if (!ShellMenuItemRules.IsInteractive(item) || !ShellMenuItemRules.IsEnabled(item)) return;
        if (IsSelectable(item))
        {
            // A selection change for this click was already handled; a click on the selected row re-invokes.
            if (_selectionHandledRow == row) { _selectionHandledRow = -1; return; }
            Invoke(item);
            return;
        }
        _selectionHandledRow = -1;
        // The mail mode owns the expansion of a merged account and of a tree account on click; its model change moves the outline.
        if (_rows.HasChildren(item) && item is not (IMergedAccountMenuItem or AccountMenuItem { IsTreeNode: true }))
        {
            if (_outline.IsItemExpanded(node)) _outline.CollapseItem(node);
            else _outline.ExpandItem(node);
        }
        Invoke(item);
    }

    private void Invoke(IMenuItem item)
    {
        try { _invoke(item); }
        catch (Exception exception) { _error(exception); }
    }

    private void ToggleExpansion(Node node)
    {
        if (_outline.IsItemExpanded(node)) _outline.CollapseItem(node);
        else _outline.ExpandItem(node);
    }

    #region Context menus

    /// <summary>Fills the shared context menu for the row under <paramref name="point"/>; false when it has no actions.</summary>
    private bool PrepareContextMenu(CGPoint point)
    {
        _contextMenu.RemoveAllItems();
        if (_menus is null || TargetAt(_outline.GetRow(point), point) is not { } target) return false;
        try { ShellSidebarContextMenus.Populate(_contextMenu, target, _menus); }
        catch (Exception exception) { _error(exception); return false; }
        return _contextMenu.Count > 0;
    }

    /// <summary>
    /// The model a right click targets. An account's calendar group draws its calendars inside one
    /// row (<see cref="ShellCalendarGroupCell"/>), so the pointer's offset below the header picks the calendar.
    /// </summary>
    private ShellSidebarMenuTarget? TargetAt(nint row, CGPoint point)
    {
        if (row < 0 || _outline.ItemAtRow(row) is not Node node) return null;
        var item = node.Item;
        if (!ShellMenuItemRules.IsEnabled(item)) return null;
        object? part = null;
        if (item is AccountCalendarGroupMenuItem { Parameter: { IsExpanded: true } group })
        {
            // The cell's column starts 2pt below the row top (ShellCalendarGroupCell).
            var offset = point.Y - _outline.RectForRow(row).Y - 2 - ShellCalendarGroupCell.HeaderHeight;
            if (offset >= 0)
            {
                var index = (int)(offset / ShellCalendarGroupCell.CalendarRowHeight);
                if (index < group.AccountCalendars.Count) part = group.AccountCalendars[index];
            }
        }
        return new ShellSidebarMenuTarget(item, part);
    }

    /// <summary>The pane's outline view: hands right clicks to the owner so menus follow the clicked row.</summary>
    private sealed class ShellOutlineView : NSOutlineView
    {
        public Func<CGPoint, bool>? PrepareMenu { get; set; }

        public Func<bool>? KeyboardChoice { get; set; }

        public override void KeyDown(NSEvent theEvent)
        {
            const NSEventModifierMask modifiers = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask |
                                                  NSEventModifierMask.AlternateKeyMask | NSEventModifierMask.ShiftKeyMask;
            // Return, keypad Enter and Space.
            if (theEvent.KeyCode is 36 or 76 or 49 && (theEvent.ModifierFlags & modifiers) == 0 && KeyboardChoice?.Invoke() == true) return;
            base.KeyDown(theEvent);
        }

        /// <summary>Raised when a drag leaves the pane or ends, to clear the drop highlight.</summary>
        public Action? DragFinished { get; set; }

        public override void DraggingExited(INSDraggingInfo? sender)
        {
            base.DraggingExited(sender);
            DragFinished?.Invoke();
        }

        // NSTableView does not implement the optional draggingEnded:; calling base sends an unrecognized selector and
        // terminates the app when a drag over the pane ends without a drop.
        public override void DraggingEnded(INSDraggingInfo sender) => DragFinished?.Invoke();

        /// <summary>
        /// The disclosure triangle gets no frame; the cell's trailing chevron is the pane's control.
        /// The delegate still reports the outline cell as shown, because AppKit refuses to collapse
        /// items otherwise.
        /// </summary>
        public override CGRect FrameOfOutlineCellAtRow(nint row) => CGRect.Empty;

        /// <summary>Rows opened during a drag stay open, like the Windows pane; the expansion is also saved to the model.</summary>
        public override bool ShouldCollapseAutoExpandedItems(bool forDeposited) => false;

        /// <summary>
        /// AppKit reserves an 18pt disclosure gutter before every outline cell even though the pane
        /// never draws the triangle (expansion uses the trailing chevron). Dropping it puts root
        /// rows right beside the selection pipe, like the Windows NavigationView, and leaves only
        /// <see cref="NSOutlineView.IndentationPerLevel"/> per nesting level.
        /// </summary>
        public override CGRect GetCellFrame(nint column, nint row)
        {
            var frame = base.GetCellFrame(column, row);
            if (row < 0 || column != 0) return frame;
            var x = Math.Min(frame.X, (nfloat)(LevelForRow(row) * IndentationPerLevel));
            return new CGRect(x, frame.Y, frame.Right - x, frame.Height);
        }

        public override NSMenu? MenuForEvent(NSEvent theEvent)
        {
            var point = ConvertPointFromView(theEvent.LocationInWindow, null);
            return PrepareMenu?.Invoke(point) == true ? base.MenuForEvent(theEvent) : null;
        }
    }

    /// <summary>
    /// The To Do view model lists the selected account's task lists flat below the account rows (Windows
    /// pane); the account row's own sub-items would show them a second time as an expandable tree.
    /// </summary>
    private static IEnumerable<IMenuItem> PaneChildren(IMenuItem item)
        => item is AccountTaskListAccountMenuItem ? Array.Empty<IMenuItem>() : ShellMenuItemRules.Children(item);

#if DEBUG
    /// <summary>
    /// Debug bridge: "sidebar-menu ROW" lists the context menu of a visible pane row,
    /// "sidebar-menu-run ROW INDEX" runs an entry (INDEX "2.1" picks a submenu entry) and
    /// "sidebar-popup ROW [NAME]" opens the menu at the row, snapshots and dismisses it.
    /// ROW "4.1" targets the second calendar inside the calendar group on row 4.
    /// </summary>
    private void RegisterDebugCommands()
    {
        Infrastructure.MacDebugBridge.Register("sidebar-menu", args =>
        {
            if (DebugMenu(args) is not { } menu) return Task.FromResult("no menu");
            var lines = new List<string>();
            Describe(menu, string.Empty, lines);
            return Task.FromResult(string.Join(" | ", lines));
        });
        Infrastructure.MacDebugBridge.Register("sidebar-menu-run", args =>
        {
            if (args.Length < 2 || DebugMenu(args) is not { } menu) return Task.FromResult("usage: sidebar-menu-run ROW INDEX");
            var path = args[1].Split('.').Select(int.Parse).ToArray();
            for (int level = 0; level < path.Length; level++)
            {
                var entries = ShellSidebarContextMenus.Entries(menu);
                if (path[level] < 0 || path[level] >= entries.Count) return Task.FromResult($"only {entries.Count} entries");
                var entry = entries[path[level]];
                if (level < path.Length - 1)
                {
                    if (entry.Submenu is not { } submenu) return Task.FromResult($"'{entry.Title}' has no submenu");
                    menu = submenu;
                    continue;
                }
                if (!entry.Enabled) return Task.FromResult($"'{entry.Title}' is disabled");
                menu.PerformActionForItem(menu.IndexOf(entry));
                return Task.FromResult("ran " + entry.Title);
            }
            return Task.FromResult("nothing ran");
        });
        // "sidebar-syncdemo [row]" plays a fake synchronization on an account row: 2 s indeterminate, then 0→100 in steps.
        Infrastructure.MacDebugBridge.Register("sidebar-syncdemo", async args =>
        {
            nint row = args.Length > 0 && int.TryParse(args[0], out var index) ? index : 1;
            if (_outline.ItemAtRow(row) is not Node { Item: AccountMenuItem account }) return "not an account row";
            account.TotalItemsToSync = 0;
            account.IsSynchronizationInProgress = true;
            await Task.Delay(2000);
            account.TotalItemsToSync = 100;
            for (int remaining = 100; remaining >= 0; remaining -= 20)
            {
                account.RemainingItemsToSync = remaining;
                await Task.Delay(600);
            }
            account.IsSynchronizationInProgress = false;
            return "done " + account.AccountName;
        });
        // "sidebar-rows" lists each visible row: index, type, title, enabled/selectable/selected and its screen centre (top-left origin).
        Infrastructure.MacDebugBridge.Register("sidebar-rows", _ =>
        {
            var lines = new List<string>();
            var screen = _outline.Window?.Screen;
            for (nint row = 0; row < _outline.RowCount; row++)
            {
                if (_outline.ItemAtRow(row) is not Node node) continue;
                var item = node.Item;
                var rect = _outline.Window?.ConvertRectToScreen(_outline.ConvertRectToView(_outline.RectForRow(row), null)) ?? CGRect.Empty;
                var title = item switch { VirtualFolderMenuItem virtualFolder => virtualFolder.FolderName, AccountGroupMenuItem group => group.Name, MergedAccountMenuItem merged => merged.MergedAccountName, IAccountNavigationMenuItem account => account.AccountName, IBaseFolderMenuItem folder => folder.FolderName, _ => string.Empty };
                lines.Add($"{row}:{item.GetType().Name} '{title}' enabled={ShellMenuItemRules.IsEnabled(item)} selectable={IsSelectable(item)} " +
                    $"selected={(item as IAccountMenuItem)?.IsSelected} expanded={_outline.IsItemExpanded(node)} model={item.IsExpanded} at {rect.GetMidX():0},{(screen?.Frame.Height ?? 0) - rect.GetMidY():0}" +
                    (_outline.GetView(0, row, false) is NSTableCellView { TextField: { } field } ? $" font={field.Font?.FontName} accent={field.TextColor?.Equals(WinoStyle.Accent)}" : string.Empty));
            }
            return Task.FromResult(string.Join(" | ", lines));
        });
        // "sidebar-geom" prints the pane's view geometry, for rows that do not show.
        Infrastructure.MacDebugBridge.Register("sidebar-geom", _ =>
        {
            var scroll = _outline.EnclosingScrollView;
            var rows = string.Join(" ", Enumerable.Range(0, (int)Math.Min(_outline.RowCount, 4)).Select(index => _outline.RectForRow(index).ToString()));
            return Task.FromResult($"view={View.Frame} hidden={View.Hidden} window={View.Window?.Title} scroll={scroll?.Frame} clip={scroll?.ContentView.Bounds} outline={_outline.Frame} rows={_outline.RowCount} {rows}");
        });
        Infrastructure.MacDebugBridge.Register("sidebar-popup", args =>
        {
            if (!TryDebugRow(args, out _, out var point) || !PrepareContextMenu(point)) return Task.FromResult("no menu");
            var name = args.Length > 1 ? args[1] : "sidebar-popup";
            string snapshot = string.Empty;
            // The menu runs its own tracking loop; a common-mode timer snapshots and dismisses it.
            var timer = NSTimer.CreateTimer(0.8, _ =>
            {
                snapshot = Infrastructure.MacDebugBridge.Snap(name);
                _contextMenu.CancelTracking();
            });
            NSRunLoop.Main.AddTimer(timer, NSRunLoopMode.Common);
            _contextMenu.PopUpMenu(null, point, _outline);
            timer.Invalidate();
            return Task.FromResult($"{ShellSidebarContextMenus.Entries(_contextMenu).Count} entries; {snapshot}");
        });
    }

    private NSMenu? DebugMenu(string[] args)
        => TryDebugRow(args, out _, out var point) && PrepareContextMenu(point) ? _contextMenu : null;

    /// <summary>Parses "ROW" or "ROW.CALENDAR" into a visible row and a point inside it.</summary>
    private bool TryDebugRow(string[] args, out nint row, out CGPoint point)
    {
        row = -1; point = CGPoint.Empty;
        if (args.Length == 0) return false;
        var parts = args[0].Split('.');
        if (!int.TryParse(parts[0], out var index) || index < 0 || index >= _outline.RowCount) return false;
        row = index;
        var rect = _outline.RectForRow(row);
        var y = rect.Y + Math.Min(rect.Height / 2, ShellCalendarGroupCell.HeaderHeight / 2);
        if (parts.Length > 1 && int.TryParse(parts[1], out var calendar))
            y = rect.Y + 2 + ShellCalendarGroupCell.HeaderHeight + (calendar + 0.5) * ShellCalendarGroupCell.CalendarRowHeight;
        point = new CGPoint(rect.X + rect.Width / 2, y);
        return true;
    }

    private static void Describe(NSMenu menu, string prefix, List<string> lines)
    {
        var entries = ShellSidebarContextMenus.Entries(menu);
        for (int index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            lines.Add($"{prefix}{index}:{entry.Title}{(entry.Enabled ? string.Empty : " [disabled]")}");
            if (entry.Submenu is { } submenu) Describe(submenu, $"{prefix}{index}.", lines);
        }
    }
#endif

    #endregion

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            WinoStyle.AccentChanged -= AccentChanged;
            _outline.Activated -= Clicked;
            _outline.PrepareMenu = null;
            _outline.DragFinished = null;
            StopDropExpand();
            _outline.Menu = null;
            _contextMenu.RemoveAllItems();
            _outline.DataSource = null;
            _outline.Delegate = null;
            _rows.Dispose();
            _selection.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class Node(IMenuItem item) : NSObject
    {
        public IMenuItem Item { get; } = item;
    }

    private sealed class Rows(ShellSidebarViewController owner) : NSOutlineViewDataSource
    {
        private readonly Dictionary<IMenuItem, Node> _nodes = new();
        private readonly List<INotifyCollectionChanged> _collections = new();
        private readonly List<INotifyPropertyChanged> _properties = new();
        private IList<IMenuItem>? _items;
        private bool _disposed;
        private bool _reloadQueued;
        private bool _nestedChangeQueued;
        private List<IMenuItem> _shownRoots = new();

        public bool TryGetNode(IMenuItem item, out Node node) => _nodes.TryGetValue(item, out node!);

        public bool HasChildren(IMenuItem item) => PaneChildren(item).Any(ShellMenuItemRules.IsShown);

        /// <summary>
        /// True for the first row of the block of virtual folders above More (one account at a time, design board 1):
        /// a virtual folder right after a folder row of the same list. Folders moved into the account's folder list
        /// sit among its folders and get no separator; the tree's top block follows nothing and keeps its own separator row.
        /// </summary>
        public bool StartsVirtualFolderBlock(IMenuItem item)
        {
            if (item is not VirtualFolderMenuItem virtualFolder || IsPlacedInFolderList(virtualFolder)) return false;
            var siblings = Items(null);
            var index = siblings.IndexOf(item);
            if (index < 0 && virtualFolder.ParentMenuItem is { } parent && _nodes.TryGetValue(parent, out var parentNode))
            {
                siblings = Items(parentNode);
                index = siblings.IndexOf(item);
            }
            // A folder moved into the list counts as one of its folders: the block still starts after it.
            return index > 0 && siblings[index - 1] switch
            {
                VirtualFolderMenuItem previous => IsPlacedInFolderList(previous),
                IBaseFolderMenuItem or MailCategoryMenuItem => true,
                _ => false
            };
        }

        private static bool IsPlacedInFolderList(VirtualFolderMenuItem item)
            => item.ParentMenuItem is AccountMenuItem account
               && item.Definition.GetAccountState(account.AccountId) is { IsInFolderList: true, IsHidden: false };

        /// <summary>True while an outline notification writes IsExpanded back to the model.</summary>
        public bool SuppressOutlineSync { get; set; }

        public void Bind(IList<IMenuItem>? items)
        {
            Detach();
            lock (_children) _children.Clear();
            _items = items;
            Observe(items);
            owner._outline.ReloadData();
            _shownRoots = Items(null).ToList();
            PruneNodes();
            ExpandFromModel(items);
            owner.ApplySelection();
        }

        /// <summary>
        /// Applies a change of the top-level list (an account switch replaces the folders below the
        /// accounts) as row removals and insertions, so the rows that stay are not redrawn.
        /// </summary>
        private void SyncRoots()
        {
            var previous = _shownRoots;
            var current = Items(null).ToList();
            int prefix = 0;
            while (prefix < previous.Count && prefix < current.Count && ReferenceEquals(previous[prefix], current[prefix])) prefix++;
            int suffix = 0;
            while (suffix < previous.Count - prefix && suffix < current.Count - prefix
                && ReferenceEquals(previous[^(suffix + 1)], current[^(suffix + 1)])) suffix++;
            int removed = previous.Count - prefix - suffix;
            int added = current.Count - prefix - suffix;

            Detach();
            Observe(_items);
            _shownRoots = current;
            if (removed == 0 && added == 0) return;

            owner._outline.BeginUpdates();
            if (removed > 0) owner._outline.RemoveItems(NSIndexSet.FromNSRange(new NSRange(prefix, removed)), null, NSTableViewAnimation.None);
            if (added > 0) owner._outline.InsertItems(NSIndexSet.FromNSRange(new NSRange(prefix, added)), null, NSTableViewAnimation.None);
            owner._outline.EndUpdates();
            PruneNodes();
            ExpandFromModel(current.GetRange(prefix, added));
            owner.ApplySelection();
            RefreshVirtualFolderSeparators();
        }

        /// <summary>
        /// In-place root changes keep the rows that stay, so a virtual folder whose neighbour changed is
        /// re-measured and redrawn when it gains or loses the block separator.
        /// </summary>
        private void RefreshVirtualFolderSeparators()
        {
            for (nint row = 0; row < owner._outline.RowCount; row++)
            {
                if (owner._outline.ItemAtRow(row) is not Node node) continue;
                var height = StartsVirtualFolderBlock(node.Item) ? VirtualFolderSeparatorHeight : 0;
                if (owner._outline.GetRowView(row, false) is not WinoShellRowView rowView || rowView.SeparatorHeight == height) continue;
                rowView.SeparatorHeight = height;
                owner._outline.NoteHeightOfRowsWithIndexesChanged(NSIndexSet.FromIndex(row));
                owner._selection.Configure(owner._outline.GetView(0, row, false), node.Item, row);
            }
        }

        private void PruneNodes()
        {
            var live = new HashSet<IMenuItem>(_properties.OfType<IMenuItem>());
            foreach (var stale in _nodes.Keys.Where(key => !live.Contains(key)).ToList())
            {
                _nodes[stale].Dispose();
                _nodes.Remove(stale);
            }
        }

        private void ExpandFromModel(IEnumerable<IMenuItem>? items)
        {
            foreach (var item in items ?? Array.Empty<IMenuItem>())
            {
                if (!ShellMenuItemRules.IsShown(item) || !_nodes.TryGetValue(item, out var node)) continue;
                // Accounts start expanded like the Windows pane; account groups (combined or not) and folders
                // follow their model state. Expanding a collapsed group here would also save it as expanded.
                if (item.IsExpanded || item is IAccountMenuItem and not (IMergedAccountMenuItem or AccountMenuItem { IsTreeNode: true })) owner._outline.ExpandItem(node);
                else owner._outline.CollapseItem(node);
                ExpandFromModel(PaneChildren(item));
            }
        }

        private void Observe(IEnumerable<IMenuItem>? items)
        {
            if (items is INotifyCollectionChanged changed) { _collections.Add(changed); changed.CollectionChanged += CollectionChanged; }
            foreach (var item in items ?? Array.Empty<IMenuItem>())
            {
                if (!_nodes.ContainsKey(item)) _nodes.Add(item, new Node(item));
                if (item is INotifyPropertyChanged property) { _properties.Add(property); property.PropertyChanged += PropertyChanged; }
                // A tree account's children are a concatenation, which raises nothing; its two lists do.
                if (item is AccountMenuItem { IsTreeNode: true } treeAccount)
                {
                    Observe(treeAccount.SubMenuItems);
                    Observe(treeAccount.TreeItems);
                }
                else Observe(PaneChildren(item));
            }
        }

        private void Detach()
        {
            foreach (var collection in _collections) collection.CollectionChanged -= CollectionChanged;
            foreach (var property in _properties) property.PropertyChanged -= PropertyChanged;
            _collections.Clear();
            _properties.Clear();
        }

        private void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            // Menus are rebuilt in bursts, usually on the main thread already. The dispatcher runs inline
            // there, which would reload once per event; a posted block coalesces a burst into one reload.
            lock (_children) _children.Clear();
            // Only top-level changes are applied in place; a nested list (a folder's children) still reloads the outline.
            if (!ReferenceEquals(sender, _items)) _nestedChangeQueued = true;
            if (_reloadQueued) return;
            _reloadQueued = true;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                _reloadQueued = false;
                bool nested = _nestedChangeQueued;
                _nestedChangeQueued = false;
                if (_disposed) return;
                try
                {
                    if (nested) Bind(_items);
                    else SyncRoots();
                }
                catch (Exception exception) { owner._error(exception); }
            });
        }

        private async void PropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            try
            {
                await owner._dispatcher.ExecuteOnUIThread(() =>
                {
                    if (_disposed || sender is not IMenuItem item || !_nodes.TryGetValue(item, out var node)) return;
                    switch (args.PropertyName)
                    {
                        case nameof(IMenuItem.IsExpanded):
                            if (SuppressOutlineSync)
                            {
                                // Raised from the outline's own notification: only the chevron needs updating, after the outline finishes.
                                NSApplication.SharedApplication.BeginInvokeOnMainThread(() => { if (!_disposed) Refresh(item, node, remeasure: false); });
                                return;
                            }
                            if (item.IsExpanded) owner._outline.ExpandItem(node);
                            else owner._outline.CollapseItem(node);
                            Refresh(item, node, remeasure: false);
                            return;
                        case nameof(MenuItemBase.IsEnabled) when item is NewContactMenuItem or NewAddressListMenuItem or NewAddressBookMenuItem:
                            Bind(_items);
                            return;
                        case nameof(CalendarDatePickerMenuItem.IsCalendarExpanded):
                            Refresh(item, node, remeasure: true);
                            return;
                        default:
                            Refresh(item, node, remeasure: false);
                            return;
                    }
                });
            }
            catch (Exception exception) { if (!_disposed) owner._error(exception); }
        }

        private void Refresh(IMenuItem item, Node node, bool remeasure)
        {
            var row = owner._outline.RowForItem(node);
            if (row < 0) return;
            if (remeasure) owner._outline.NoteHeightOfRowsWithIndexesChanged(NSIndexSet.FromIndex(row));
            if (owner._outline.GetRowView(row, false) is WinoShellRowView rowView) rowView.ShowsIndicator = ShellMenuItemRules.ShowsIndicator(item);
            owner._selection.Configure(owner._outline.GetView(0, row, false), item, row);
        }

        public void Remeasure(NSView cell)
        {
            var row = owner._outline.RowForView(cell);
            if (row >= 0) owner._outline.NoteHeightOfRowsWithIndexesChanged(NSIndexSet.FromIndex(row));
        }

        private readonly Dictionary<object, List<IMenuItem>> _children = new();
        private static readonly object RootKey = new();

        /// <summary>
        /// The shown children of a node, cached until the menu changes: AppKit asks for the count, each
        /// child and the expandability separately, and a fresh filtered list per call made expanding a
        /// folder with k children cost k² work.
        /// </summary>
        private IList<IMenuItem> Items(NSObject? item)
        {
            var key = item is Node node ? node.Item : RootKey;
            lock (_children)
            {
                if (_children.TryGetValue(key, out var cached)) return cached;
                var items = item is Node n ? PaneChildren(n.Item) : _items ?? (IEnumerable<IMenuItem>)Array.Empty<IMenuItem>();
                var list = items.Where(ShellMenuItemRules.IsShown).ToList();
                _children[key] = list;
                return list;
            }
        }

        public override nint GetChildrenCount(NSOutlineView outlineView, NSObject? item) => Items(item).Count;

        public override NSObject GetChild(NSOutlineView outlineView, nint childIndex, NSObject? item)
        {
            var child = Items(item)[(int)childIndex];
            if (!_nodes.TryGetValue(child, out var node)) _nodes[child] = node = new Node(child);
            return node;
        }

        public override bool ItemExpandable(NSOutlineView outlineView, NSObject item) => Items(item).Count > 0;

        public override NSDragOperation ValidateDrop(NSOutlineView outlineView, INSDraggingInfo info, NSObject? item, nint index)
            => owner.ValidateMailDrop(info);

        public override bool AcceptDrop(NSOutlineView outlineView, INSDraggingInfo info, NSObject? item, nint index)
            => owner.AcceptMailDrop(info);

        /// <summary>Exported directly (not the binding's non-nullable override) because nil means "not draggable".</summary>
        [Export("outlineView:pasteboardWriterForItem:")]
        public INSPasteboardWriting? WriterForItem(NSOutlineView outlineView, NSObject item)
            => item is Node node ? (INSPasteboardWriting?)owner.TaskListPasteboardWriter(node.Item) ?? owner.FolderPasteboardWriter(node.Item) : null;

        public override void DraggingSessionEnded(NSOutlineView outlineView, NSDraggingSession session, CGPoint screenPoint, NSDragOperation operation)
            => owner.FolderDragEnded();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _disposed = true;
                Detach();
                foreach (var node in _nodes.Values) node.Dispose();
                _nodes.Clear();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class Selection(ShellSidebarViewController owner) : NSOutlineViewDelegate
    {
        public override NSView GetView(NSOutlineView outlineView, NSTableColumn? tableColumn, NSObject item)
        {
            var menuItem = ((Node)item).Item;
            var row = outlineView.RowForItem(item);
            NSView view = menuItem switch
            {
                ShellSectionHeaderMenuItem => outlineView.MakeView(ShellSectionHeaderCell.ReuseIdentifier, this) as ShellSectionHeaderCell ?? new ShellSectionHeaderCell(),
                SeperatorItem => outlineView.MakeView(ShellSeparatorCell.ReuseIdentifier, this) as ShellSeparatorCell ?? new ShellSeparatorCell(),
                FixAccountIssuesMenuItem => outlineView.MakeView(ShellFixAccountCell.ReuseIdentifier, this) as ShellFixAccountCell ?? new ShellFixAccountCell(),
                CalendarDatePickerMenuItem => outlineView.MakeView(ShellDatePickerCell.ReuseIdentifier, this) as ShellDatePickerCell ?? new ShellDatePickerCell(owner._context),
                AccountCalendarGroupMenuItem => outlineView.MakeView(ShellCalendarGroupCell.ReuseIdentifier, this) as ShellCalendarGroupCell ?? CreateGroupCell(),
                _ => outlineView.MakeView(ShellPaneCell.ReuseIdentifier, this) as ShellPaneCell ?? CreatePaneCell()
            };
            Configure(view, menuItem, row);
            return view;
        }

        private ShellPaneCell CreatePaneCell()
        {
            var cell = new ShellPaneCell(owner._context);
            cell.AttentionClicked += item => owner._attention(item);
            cell.ActionClicked += item =>
            {
                if (item is NewTaskListMenuItem { NewGroupRequested: { } request }) _ = Observe(request());
            };
            return cell;
        }

        private async Task Observe(Task task)
        {
            try { await task; }
            catch (Exception exception) { owner._error(exception); }
        }

        private ShellCalendarGroupCell CreateGroupCell()
        {
            var cell = new ShellCalendarGroupCell();
            cell.HeightChanged += owner._rows.Remeasure;
            return cell;
        }

        public void Configure(NSView? view, IMenuItem item, nint row)
        {
            switch (view)
            {
                case ShellPaneCell cell:
                    cell.TopInset = owner._rows.StartsVirtualFolderBlock(item) ? VirtualFolderSeparatorHeight : 0;
                    cell.Configure(item, owner._outline.SelectedRow == row && row >= 0, owner._rows.HasChildren(item), owner.AccountRowsScopeThePane);
                    break;
                case ShellSectionHeaderCell header when item is ShellSectionHeaderMenuItem section:
                    header.Configure(section.Title);
                    break;
                case ShellFixAccountCell fix when item is FixAccountIssuesMenuItem issue:
                    fix.Configure(issue);
                    break;
                case ShellDatePickerCell picker when item is CalendarDatePickerMenuItem date:
                    picker.Configure(date);
                    break;
                case ShellCalendarGroupCell group when item is AccountCalendarGroupMenuItem calendars:
                    group.Configure(calendars);
                    break;
            }
        }

        public override NSTableRowView RowViewForItem(NSOutlineView outlineView, NSObject item)
        {
            var menuItem = ((Node)item).Item;
            var row = outlineView.MakeView("WinoShellRow", this) as WinoShellRowView ?? new WinoShellRowView { Identifier = "WinoShellRow" };
            row.Highlightable = ShellMenuItemRules.IsHighlightable(menuItem);
            row.IsDropTarget = false;
            row.ShowsIndicator = ShellMenuItemRules.ShowsIndicator(menuItem);
            row.SeparatorHeight = owner._rows.StartsVirtualFolderBlock(menuItem) ? VirtualFolderSeparatorHeight : 0;
            return row;
        }

        public override nfloat GetRowHeight(NSOutlineView outlineView, NSObject item)
        {
            var menuItem = ((Node)item).Item;
            return (nfloat)(ShellPaneRows.Height(menuItem, owner._context.CompactAccounts())
                + (owner._rows.StartsVirtualFolderBlock(menuItem) ? VirtualFolderSeparatorHeight : 0));
        }

        /// <summary>
        /// Stays true even though the pane never shows the disclosure triangle (the outline subclass
        /// gives it an empty frame): with false, AppKit's collapseItem: is a no-op and expanded rows
        /// such as More can never be collapsed again.
        /// </summary>
        public override bool ShouldShowOutlineCell(NSOutlineView outlineView, NSObject item) => true;

        public override bool ShouldSelectItem(NSOutlineView outlineView, NSObject item)
        {
            var node = (Node)item;
            if (!owner.IsSelectable(node.Item)) return false;
            // A click on the chevron of an expandable folder toggles it instead of selecting. The
            // outline is a drag source, so AppKit may defer the selection to the mouse up.
            if (owner._rows.HasChildren(node.Item) && NSApplication.SharedApplication.CurrentEvent is { Type: NSEventType.LeftMouseDown or NSEventType.LeftMouseUp } click)
            {
                var row = outlineView.RowForItem(item);
                if (row >= 0 && outlineView.GetView(0, row, false) is ShellPaneCell cell && cell.IsInChevronArea(cell.ConvertPointFromView(click.LocationInWindow, null)))
                {
                    owner.ToggleExpansion(node);
                    owner._selectionHandledRow = row;
                    return false;
                }
            }
            return true;
        }

        public override void SelectionDidChange(NSNotification notification)
        {
            var previous = owner._selectedItem;
            if (previous is not null && owner._rows.TryGetNode(previous, out var previousNode))
            {
                var previousRow = owner._outline.RowForItem(previousNode);
                if (previousRow >= 0) Configure(owner._outline.GetView(0, previousRow, false), previous, previousRow);
            }
            var row = owner._outline.SelectedRow;
            if (row < 0 || owner._outline.ItemAtRow(row) is not Node node) return;
            Configure(owner._outline.GetView(0, row, false), node.Item, row);
            if (owner._applyingSelection) return;
            owner._selectedItem = node.Item;
            owner._selectionHandledRow = row;
            owner.Invoke(node.Item);
        }

        public override void ItemDidExpand(NSNotification notification) => SyncModel(notification, true);

        public override void ItemDidCollapse(NSNotification notification) => SyncModel(notification, false);

        /// <summary>
        /// Mirrors the outline's expansion into the model. The model change must not call back into
        /// ExpandItem/CollapseItem: the notification arrives while NSOutlineView is still inside its
        /// own expand or collapse, and a re-entrant call leaves the outline unable to collapse later.
        /// </summary>
        private void SyncModel(NSNotification notification, bool expanded)
        {
            if (notification.UserInfo?["NSObject"] is not Node node || node.Item.IsExpanded == expanded || node.Item is not MenuItemBase menu) return;
            owner._rows.SuppressOutlineSync = true;
            try { menu.IsExpanded = expanded; }
            finally { owner._rows.SuppressOutlineSync = false; }
        }
    }
}
