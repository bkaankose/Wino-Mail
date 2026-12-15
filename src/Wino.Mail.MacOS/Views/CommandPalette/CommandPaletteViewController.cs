using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.CommandPalette;

/// <summary>
/// The command palette (Windows CommandPaletteView): a search field that keeps the keyboard, the grouped results and
/// a footer with the key hints or the reason a row cannot run. Every decision is the shared
/// <see cref="CommandPaletteViewModel"/>'s; this view forwards keys and clicks and mirrors its rows and selection.
/// </summary>
internal sealed partial class CommandPaletteViewController : NSViewController
{
    public const double PanelWidth = 620;
    private const double CornerRadius = 12;
    private const double SearchHeight = 52;
    private const double MaxListHeight = 340;
    private const double EmptyHeight = 56;
    private const double ListTopInset = 4;
    private const double ListBottomInset = 6;
    private const double FooterVerticalPadding = 8;
    private const double FooterHorizontalPadding = 14;

    private readonly CommandPaletteViewModel _viewModel;
    private readonly PaletteTableView _table = new();
    private readonly PaletteSource _source;
    private readonly List<CommandPaletteRowViewModel> _rows = [];
    private NSTextField _search = null!;
    private WinoSurfaceView _scope = null!;
    private NSTextField _scopeLabel = null!;
    private NSScrollView _scroll = null!;
    private NSTextField _empty = null!;
    private NSTextField _footer = null!;
    private bool _reloadPending;
    private bool _syncingSelection;
    private string? _applyingChoiceId;
    private NSMenu? _trackedMenu;

    public CommandPaletteViewController(CommandPaletteViewModel viewModel)
    {
        _viewModel = viewModel;
        _source = new PaletteSource(this);
    }

    /// <summary>The panel height for the current rows changed.</summary>
    public event EventHandler? PreferredHeightChanged;

    public override void LoadView()
    {
        var root = new NSVisualEffectView
        {
            Material = NSVisualEffectMaterial.Popover,
            BlendingMode = NSVisualEffectBlendingMode.BehindWindow,
            State = NSVisualEffectState.Active,
            WantsLayer = true
        };
        root.Layer!.CornerRadius = (nfloat)CornerRadius;
        root.Layer.MasksToBounds = true;
        root.Layer.BorderWidth = 0.5f;
        root.Layer.BorderColor = NSColor.Separator.CGColor;
        root.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        WinoAccessibility.Label(root, Translator.CommandPalette_Title);

        var glass = WinoStyle.SymbolView("magnifyingglass", null, 17, WinoStyle.SecondaryText);

        _scopeLabel = WinoStyle.Label(string.Empty, WinoStyle.CaptionStrong, WinoStyle.Accent);
        _scope = new WinoSurfaceView { Fill = WinoStyle.Accent.ColorWithAlphaComponent(0.14f), CornerRadius = 9, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_scopeLabel, _scope, 2, 8, 2, 8);
        _scope.SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Horizontal);

        _search = new NSTextField
        {
            Bordered = false,
            Bezeled = false,
            DrawsBackground = false,
            FocusRingType = NSFocusRingType.None,
            Font = NSFont.SystemFontOfSize(17),
            PlaceholderString = _viewModel.Placeholder,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _search.Cell.Scrollable = true;
        _search.Cell.UsesSingleLineMode = true;
        _search.Cell.Wraps = false;
        _search.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        WinoAccessibility.Label(_search, Translator.CommandPalette_Title);
        WinoAccessibility.Help(_search, _viewModel.Placeholder);
        _search.Changed += SearchChanged;
        _search.DoCommandBySelector = (_, _, selector) => SearchCommand(selector.Name);

        var searchRow = WinoLayout.HStack(10, glass, _scope, _search);
        searchRow.DetachesHiddenViews = true;
        searchRow.Alignment = NSLayoutAttribute.CenterY;

        var column = new NSTableColumn("palette") { ResizingMask = NSTableColumnResizing.Autoresizing };
        _table.AddColumn(column);
        _table.HeaderView = null;
        _table.Style = NSTableViewStyle.FullWidth;
        _table.RowSizeStyle = NSTableViewRowSizeStyle.Custom;
        _table.BackgroundColor = NSColor.Clear;
        _table.IntercellSpacing = new CGSize(0, 0);
        _table.FloatsGroupRows = false;
        _table.AllowsEmptySelection = true;
        _table.AllowsMultipleSelection = false;
        _table.RefusesFirstResponder = true;
        _table.Delegate = _source;
        _table.DataSource = _source;
        _table.Target = this;
        _table.Action = new Selector("paletteRowClicked:");
        WinoAccessibility.Label(_table, Translator.CommandPalette_ResultsName);

        _scroll = new NSScrollView
        {
            DocumentView = _table,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            BorderType = NSBorderType.NoBorder,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _scroll.AutomaticallyAdjustsContentInsets = false;
        _scroll.ContentInsets = new NSEdgeInsets((nfloat)ListTopInset, 0, (nfloat)ListBottomInset, 0);

        _empty = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.SecondaryText);
        _empty.Hidden = true;

        _footer = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, maximumLines: 2);
        _footer.PreferredMaxLayoutWidth = (nfloat)(PanelWidth - (2 * FooterHorizontalPadding));
        _footer.AccessibilityRole = NSAccessibilityRoles.StaticTextRole;

        var topRule = Rule();
        var bottomRule = Rule();
        foreach (var view in new NSView[] { searchRow, topRule, _scroll, _empty, bottomRule, _footer })
            root.AddSubview(view);

        NSLayoutConstraint.ActivateConstraints(
        [
            searchRow.TopAnchor.ConstraintEqualTo(root.TopAnchor),
            searchRow.HeightAnchor.ConstraintEqualTo((nfloat)SearchHeight),
            searchRow.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor, 16),
            searchRow.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor, -16),
            topRule.TopAnchor.ConstraintEqualTo(searchRow.BottomAnchor),
            topRule.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            topRule.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            _scroll.TopAnchor.ConstraintEqualTo(topRule.BottomAnchor),
            _scroll.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            _scroll.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            _scroll.BottomAnchor.ConstraintEqualTo(bottomRule.TopAnchor),
            _empty.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor, 18),
            _empty.TrailingAnchor.ConstraintLessThanOrEqualTo(root.TrailingAnchor, -18),
            _empty.CenterYAnchor.ConstraintEqualTo(_scroll.CenterYAnchor),
            bottomRule.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            bottomRule.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            _footer.TopAnchor.ConstraintEqualTo(bottomRule.BottomAnchor, (nfloat)FooterVerticalPadding),
            _footer.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor, (nfloat)FooterHorizontalPadding),
            _footer.TrailingAnchor.ConstraintLessThanOrEqualTo(root.TrailingAnchor, -(nfloat)FooterHorizontalPadding),
            _footer.BottomAnchor.ConstraintEqualTo(root.BottomAnchor, -(nfloat)FooterVerticalPadding)
        ]);
        _footer.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Vertical);

        View = root;

        _viewModel.PropertyChanged += ViewModelPropertyChanged;
        _viewModel.Rows.CollectionChanged += RowsChanged;
        _viewModel.ChoiceEditRequested += ChoiceEditRequested;
        _viewModel.FocusSearchRequested += FocusSearchRequested;
        ApplyQuery();
        ApplyScope();
        ApplyFooter();
        ReloadRows();
    }

    /// <summary>The height the panel needs for the search row, the visible rows and the footer.</summary>
    public double PreferredHeight
    {
        get
        {
            var list = _viewModel.IsEmpty ? EmptyHeight : Math.Min(MaxListHeight, _rows.Sum(RowHeight) + ListTopInset + ListBottomInset);
            if (_rows.Count == 0 && !_viewModel.IsEmpty) list = 0;
            var footer = Math.Ceiling(_footer.FittingSize.Height) + (2 * FooterVerticalPadding);
            return SearchHeight + 1 + list + 1 + footer;
        }
    }

    /// <summary>Brings the view up to date with the view model before the panel appears.</summary>
    public void PrepareToShow()
    {
        _ = View;
        FlushReload();
        ApplyQuery();
        ApplyScope();
        ApplyFooter();
        SyncSelection();
    }

    public void FocusSearch()
    {
        if (View.Window is not { } window) return;
        window.MakeFirstResponder(_search);
        if (_search.CurrentEditor is { } editor) editor.SelectedRange = new NSRange(_search.StringValue.Length, 0);
    }

    /// <summary>The panel's key filter: ⌘P pins, ⌥↑ and ⌥↓ move a pin. Everything else reaches the search field.</summary>
    public bool HandleKeyDown(NSEvent theEvent)
    {
        const NSEventModifierMask relevant = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask |
                                             NSEventModifierMask.AlternateKeyMask | NSEventModifierMask.ShiftKeyMask;
        var modifiers = theEvent.ModifierFlags & relevant;
        if (modifiers == NSEventModifierMask.CommandKeyMask && string.Equals(theEvent.CharactersIgnoringModifiers, "p", StringComparison.OrdinalIgnoreCase))
            return _viewModel.HandleKey(CommandPaletteKey.TogglePin);

        if (modifiers == NSEventModifierMask.AlternateKeyMask && !_viewModel.IsEditingChoice)
        {
            if (theEvent.KeyCode == 126) return _viewModel.HandleKey(CommandPaletteKey.MovePinUp);
            if (theEvent.KeyCode == 125) return _viewModel.HandleKey(CommandPaletteKey.MovePinDown);
        }

        return false;
    }

    private bool SearchCommand(string selector)
    {
        if (_viewModel.IsEditingChoice && selector is "moveUp:" or "moveDown:")
        {
            OpenChoiceMenu(_viewModel.Selected);
            return true;
        }

        CommandPaletteKey? key = selector switch
        {
            "moveUp:" => CommandPaletteKey.Up,
            "moveDown:" => CommandPaletteKey.Down,
            "pageUp:" or "scrollPageUp:" => CommandPaletteKey.PageUp,
            "pageDown:" or "scrollPageDown:" => CommandPaletteKey.PageDown,
            "insertNewline:" or "insertLineBreak:" => CommandPaletteKey.Enter,
            "cancelOperation:" => CommandPaletteKey.Escape,
            "insertTab:" => CommandPaletteKey.Tab,
            _ => null
        };
        return key is { } value && _viewModel.HandleKey(value);
    }

    private void SearchChanged(object? sender, EventArgs e)
    {
        var text = _search.StringValue ?? string.Empty;
        if (text != _viewModel.Query) _viewModel.Query = text;
    }

    private void ApplyQuery()
    {
        if ((_search.StringValue ?? string.Empty) == _viewModel.Query) return;
        _search.StringValue = _viewModel.Query;
        if (_search.CurrentEditor is { } editor) editor.SelectedRange = new NSRange(_viewModel.Query.Length, 0);
    }

    private void ApplyScope()
    {
        _scopeLabel.StringValue = _viewModel.ScopeLabel;
        _scope.Hidden = !_viewModel.HasScope;
    }

    private void ApplyFooter()
    {
        var isWarning = _viewModel.HasFooterWarning;
        _footer.MaximumNumberOfLines = isWarning ? 2 : 1;
        _footer.LineBreakMode = isWarning ? NSLineBreakMode.ByWordWrapping : NSLineBreakMode.TruncatingTail;
        _footer.StringValue = _viewModel.FooterText;
        _footer.TextColor = isWarning ? NSColor.SystemOrange : WinoStyle.SecondaryText;
        _empty.StringValue = _viewModel.EmptyText;
        _empty.Hidden = !_viewModel.IsEmpty;
        _scroll.Hidden = _viewModel.IsEmpty;
        PreferredHeightChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!NSThread.IsMain)
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => ViewModelPropertyChanged(sender, e));
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(CommandPaletteViewModel.Query):
                ApplyQuery();
                break;
            case nameof(CommandPaletteViewModel.ScopeLabel):
            case nameof(CommandPaletteViewModel.HasScope):
                ApplyScope();
                break;
            case nameof(CommandPaletteViewModel.FooterText):
            case nameof(CommandPaletteViewModel.HasFooterWarning):
            case nameof(CommandPaletteViewModel.IsEmpty):
            case nameof(CommandPaletteViewModel.EmptyText):
                ApplyFooter();
                break;
            case nameof(CommandPaletteViewModel.IsEditingChoice):
                if (!_viewModel.IsEditingChoice) CancelChoiceMenu();
                break;
            case nameof(CommandPaletteViewModel.Selected):
                FlushReload();
                SyncSelection();
                break;
            case nameof(CommandPaletteViewModel.Placeholder):
            case "":
            case null:
                _search.PlaceholderString = _viewModel.Placeholder;
                WinoAccessibility.Help(_search, _viewModel.Placeholder);
                ApplyQuery();
                ApplyScope();
                ApplyFooter();
                break;
        }
    }

    private void RowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_reloadPending) return;
        _reloadPending = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(FlushReload);
    }

    private void FlushReload()
    {
        if (!_reloadPending) return;
        _reloadPending = false;
        ReloadRows();
    }

    private void ReloadRows()
    {
        foreach (var row in _rows) row.PropertyChanged -= RowPropertyChanged;
        _rows.Clear();
        _rows.AddRange(_viewModel.Rows);
        foreach (var row in _rows) row.PropertyChanged += RowPropertyChanged;

        _syncingSelection = true;
        try { _table.ReloadData(); }
        finally { _syncingSelection = false; }

        SyncSelection();
        PreferredHeightChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncSelection()
    {
        var index = _viewModel.Selected is { } selected ? _rows.IndexOf(selected) : -1;
        _syncingSelection = true;
        try
        {
            if (index < 0)
            {
                _table.DeselectAll(this);
            }
            else
            {
                if (_table.SelectedRow != index) _table.SelectRow(index, false);
                if (index > 0 && !_rows[index - 1].IsItem) _table.ScrollRowToVisible(index - 1);
                _table.ScrollRowToVisible(index);
            }
        }
        finally { _syncingSelection = false; }

        RefreshVisibleCells();
        if (index >= 0) NSAccessibility.PostNotification(_table, new NSString("AXSelectedRowsChanged"));
    }

    private void RefreshVisibleCells()
    {
        var range = _table.RowsInRect(_table.VisibleRect());
        for (var row = range.Location; row < range.Location + range.Length; row++)
            if (_table.GetView(0, row, false) is PaletteItemCell cell) cell.Refresh();
    }

    private void RowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not CommandPaletteRowViewModel row || e.PropertyName == nameof(CommandPaletteRowViewModel.IsSelected)) return;
        if (NSThread.IsMain) CellFor(row)?.Refresh();
        else NSApplication.SharedApplication.BeginInvokeOnMainThread(() => CellFor(row)?.Refresh());
    }

    private PaletteItemCell? CellFor(CommandPaletteRowViewModel? row)
    {
        var index = row is null ? -1 : _rows.IndexOf(row);
        return index < 0 ? null : _table.GetView(0, index, false) as PaletteItemCell;
    }

    private void ChoiceEditRequested(object? sender, CommandPaletteRowViewModel row)
    {
        var openMenu = row.Id != _applyingChoiceId;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            FlushReload();
            CellFor(row)?.Refresh();
            if (openMenu) OpenChoiceMenu(row);
        });
    }

    private void OpenChoiceMenu(CommandPaletteRowViewModel? row)
    {
        if (row is not { IsEditingChoice: true } || CellFor(row) is not { } cell) return;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            // The menu tracks in its own loop until it closes; a reload may take its cell away meanwhile.
            _trackedMenu = cell.ChoiceMenu;
            try { cell.OpenChoiceMenu(); }
            finally { _trackedMenu = null; }
        });
    }

    /// <summary>Closes an inline list's menu that is still open, when editing ends or the palette hides.</summary>
    public void CancelChoiceMenu() => _trackedMenu?.CancelTracking();

    private void FocusSearchRequested(object? sender, EventArgs e) => FocusSearch();

    internal async void ApplyChoice(CommandPaletteRowViewModel row, string value)
    {
        _applyingChoiceId = row.Id;
        try { await _viewModel.ApplyChoiceAsync(row, value); }
        catch (Exception exception) { Serilog.Log.Error(exception, "The command palette could not apply a choice."); }
        finally
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _applyingChoiceId = null);
        }
    }

    internal async void Activate(CommandPaletteRowViewModel row)
    {
        try { await _viewModel.ActivateAsync(row); }
        catch (Exception exception) { Serilog.Log.Error(exception, "A command palette row failed."); }
        CellFor(row)?.Refresh();
    }

    internal async void TogglePin(CommandPaletteRowViewModel row)
    {
        try { await _viewModel.TogglePinAsync(row); }
        catch (Exception exception) { Serilog.Log.Error(exception, "The command palette could not pin a row."); }
    }

    [Export("paletteRowClicked:")]
    private void PaletteRowClicked(NSObject sender)
    {
        var index = (int)_table.ClickedRow;
        if (index < 0 || index >= _rows.Count || !_rows[index].IsItem) return;
        Activate(_rows[index]);
    }

    private void TableSelectionChanged()
    {
        if (_syncingSelection) return;
        var index = (int)_table.SelectedRow;
        if (index >= 0 && index < _rows.Count && _rows[index].IsItem && _viewModel.Selected != _rows[index])
            _viewModel.Selected = _rows[index];
    }

    private void HoverChanged(NSTableRowView rowView, bool hovered)
    {
        var row = _table.RowForView(rowView);
        if (row >= 0 && _table.GetView(0, row, false) is PaletteItemCell cell) cell.IsHovered = hovered;
    }

    private static double RowHeight(CommandPaletteRowViewModel row)
        => row.IsSectionHeader ? PaletteHeaderCell.SectionHeight
            : row.IsAccountHeader ? PaletteHeaderCell.AccountHeaderHeight
            : row.IsHeader ? PaletteHeaderCell.HeaderHeight
            : PaletteItemCell.Height;

    private static NSView Rule()
    {
        var rule = new NSBox { BoxType = NSBoxType.NSBoxSeparator, TranslatesAutoresizingMaskIntoConstraints = false };
        rule.HeightAnchor.ConstraintEqualTo(1).Active = true;
        return rule;
    }

    private sealed class PaletteTableView : NSTableView
    {
        public override bool AcceptsFirstResponder() => false;
    }

    private sealed class PaletteSource(CommandPaletteViewController owner) : NSTableViewDelegate, INSTableViewDataSource
    {
        [Export("numberOfRowsInTableView:")]
        public nint GetRowCount(NSTableView tableView) => owner._rows.Count;

        public override bool IsGroupRow(NSTableView tableView, nint row) => false;

        public override bool ShouldSelectRow(NSTableView tableView, nint row) => row >= 0 && row < owner._rows.Count && owner._rows[(int)row].IsItem;

        public override nfloat GetRowHeight(NSTableView tableView, nint row)
            => row >= 0 && row < owner._rows.Count ? (nfloat)RowHeight(owner._rows[(int)row]) : (nfloat)PaletteItemCell.Height;

        public override NSTableRowView CoreGetRowView(NSTableView tableView, nint row) => new PaletteRowView(owner.HoverChanged);

        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn tableColumn, nint row)
        {
            var model = owner._rows[(int)row];
            if (!model.IsItem)
            {
                var header = tableView.MakeView(PaletteHeaderCell.CellIdentifier, this) as PaletteHeaderCell ?? new PaletteHeaderCell();
                header.Configure(model);
                return header;
            }

            var cell = tableView.MakeView(PaletteItemCell.CellIdentifier, this) as PaletteItemCell ?? new PaletteItemCell(owner);
            cell.Configure(model);
            return cell;
        }

        public override void SelectionDidChange(NSNotification notification) => owner.TableSelectionChanged();
    }

    /// <summary>Draws the selected row as a soft fill with the 3pt accent pipe, also while the search field has focus.</summary>
    private sealed class PaletteRowView(Action<NSTableRowView, bool> hoverChanged) : NSTableRowView
    {
        private NSTrackingArea? _tracking;

        public override void DrawSelection(CGRect dirtyRect)
        {
            var bounds = Bounds.Inset(6, 1);
            WinoStyle.Dynamic(WinoStyle.Hex(0x000000, 0.07), WinoStyle.Hex(0xFFFFFF, 0.10)).SetFill();
            NSBezierPath.FromRoundedRect(bounds, 6, 6).Fill();
            WinoStyle.Accent.SetFill();
            NSBezierPath.FromRoundedRect(new CGRect(bounds.X, bounds.Y + 11, 3, Math.Max(0, bounds.Height - 22)), 1.5f, 1.5f).Fill();
        }

        public override void UpdateTrackingAreas()
        {
            base.UpdateTrackingAreas();
            if (_tracking is not null) return;
            _tracking = new NSTrackingArea(CGRect.Empty,
                NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveAlways | NSTrackingAreaOptions.InVisibleRect, this, null);
            AddTrackingArea(_tracking);
        }

        public override void MouseEntered(NSEvent theEvent) => hoverChanged(this, true);

        public override void MouseExited(NSEvent theEvent) => hoverChanged(this, false);
    }
}
