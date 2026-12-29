using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.MailList;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.Core.HoverActions;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Mail.Controls.Core.MailRow;

namespace Wino.Mail.MacOS.Views.Mail;

public sealed partial class MailListPageViewController
{
    /// <summary>A table row: either a date group header or a projected mail row.</summary>
    private sealed record ListEntry(MailListRow? Row, string Title, bool IsBackFromSnooze = false);

    private readonly List<ListEntry> _entries = new();
    private readonly HashSet<string> _selectionKeys = new(StringComparer.Ordinal);
    private MailTableView _table = null!;
    private NSScrollView _scroll = null!;
    private MailListProjection? _projection;
    private MailListTableDataSource? _dataSource;
    private MailListTableDelegate? _delegate;
    private NSMenu? _contextMenu;
    private MailContextMenuDelegate? _contextMenuDelegate;
    private NSObject? _boundsObserver;
    private NSButton _selectAllCheckbox = null!;
    private WinoPivotBar _pivotBar = null!;
    private WinoIconView _onlineGlyph = null!;
    private NSButton _emptyFolderButton = null!;
    private NSButton _selectModeButton = null!;
    private NSPopUpButton _filterButton = null!;
    private NSMenu _filterMenu = null!;
    private WinoInfoBar _infoBar = null!;
    private WinoSurfaceView _infoBarHost = null!;
    private double _tileLayoutWidth;
    private int _tileRelayoutScheduled;
    private WinoMailRowDensity? _densityOverride;
    private bool? _singleLineOverride;
    private bool _syncingSelectAll;
    private NSView _onlineSearchPanel = null!;
    private NSTextField _emptyLabel = null!;
    private NSTextField _emptyDescription = null!;
    private WinoIconView _emptyIcon = null!;
    private NSStackView _emptyState = null!;
    private NSProgressIndicator _listProgress = null!;
    private static readonly TimeSpan ProjectionThrottle = TimeSpan.FromMilliseconds(120);
    private int _projectionApplyScheduled;
    private long _lastProjectionApply;
    private bool _restoringSelection;
    private bool _dragBeganInClick;
    private bool _listBound;
    private bool _selectionMode;
    private string _lastPublishedSelection = string.Empty;
    private int _lastRowCount;

    private NSView BuildListPane()
    {
        var pane = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };

        // Header (Windows MailListPage "Pivot + Sync + Multi Select"): select-all checkbox, folder
        // pivot, online-search glyph, Empty folder, the multi-select toggle and the filter pull-down.
        _selectAllCheckbox = WinoCheckbox.Create(null, SelectAllToggled);
        _selectAllCheckbox.TranslatesAutoresizingMaskIntoConstraints = false;
        _selectAllCheckbox.ToolTip = Translator.Accessibility_SelectAllMessages;
        WinoAccessibility.Label(_selectAllCheckbox, Translator.Accessibility_SelectAllMessages);

        _pivotBar = new WinoPivotBar();
        _pivotBar.SelectionChanged += (_, index) => PivotClicked(index);

        _onlineGlyph = new WinoIconView(WinoIconGlyph.GlobeSearch, 16, WinoStyle.SecondaryText) { Hidden = true, ToolTip = Translator.SettingsAppPreferences_SearchMode_Online };

        _emptyFolderButton = GlyphButton(WinoIconGlyph.EmptyFolder, 18, Translator.FolderOperation_Empty, () => Observe(ViewModel.EmptyFolderCommand.ExecuteAsync(null)));
        _emptyFolderButton.Hidden = true;
        _selectModeButton = GlyphButton(WinoIconGlyph.MultiSelect, 16, Translator.Buttons_Multiselect, () => ViewModel.IsMultiSelectionModeEnabled = !ViewModel.IsMultiSelectionModeEnabled);
        _selectModeButton.SetButtonType(NSButtonType.PushOnPushOff);

        _filterMenu = new NSMenu { AutoEnablesItems = false };
        foreach (var option in ViewModel.FilterOptions)
        {
            var captured = option;
            _filterMenu.AddItem(new NSMenuItem(option.Title, (_, _) => Observe(ViewModel.SelectedFilterChangedCommand.ExecuteAsync(captured))));
        }
        _filterMenu.AddItem(NSMenuItem.SeparatorItem);
        foreach (var option in ViewModel.SortingOptions)
        {
            var captured = option;
            _filterMenu.AddItem(new NSMenuItem(option.Title, (_, _) => Observe(ViewModel.SelectedSortingChangedCommand.ExecuteAsync(captured))));
        }
        // Opens the search filter editor, so a filtered search can start without typing a query.
        _filterMenu.AddItem(NSMenuItem.SeparatorItem);
        _filterMenu.AddItem(new NSMenuItem(Translator.MacOS_MailList_SearchFilters, (_, _) => ShowSearchFilters(_filterButton))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Filter, 16)
        });
        _filterButton = CreateFilterButton(ViewModel.SelectedFilterOption?.Title ?? string.Empty, WinoIcons.Image(WinoIconGlyph.Filter, 14), _filterMenu);
        _filterButton.TranslatesAutoresizingMaskIntoConstraints = false;
        _filterButton.ControlSize = NSControlSize.Regular;
        _filterButton.Font = WinoStyle.Body;
        _filterButton.ImagePosition = NSCellImagePosition.ImageLeading;
        _filterButton.ToolTip = Translator.Accessibility_FilterMessages;
        WinoAccessibility.Label(_filterButton, Translator.Accessibility_FilterMessages);
        _filterButton.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);

        var header = WinoLayout.HStack(8, _selectAllCheckbox, _pivotBar, _onlineGlyph, _emptyFolderButton, _selectModeButton, _filterButton);
        header.Distribution = NSStackViewDistribution.Fill;
        header.SetCustomSpacing(4, _emptyFolderButton);
        header.SetCustomSpacing(4, _selectModeButton);
        header.EdgeInsets = new NSEdgeInsets(6, 10, 6, 6);
        header.SetClippingResistancePriority(200, NSLayoutConstraintOrientation.Horizontal);

        // Windows "Update Info Bar": IsClosable="False", DismissInterval="2", IsOpen bound two-way.
        // It floats over the bottom of the list (added to listHost below) so showing it never moves the
        // rows or the scroll position; it dismisses itself after two seconds, so it needs no content inset.
        _infoBar = new WinoInfoBar { Hidden = true, IsClosable = false, AutoDismissInterval = TimeSpan.FromSeconds(2) };
        _infoBar.Closed += (_, _) => ViewModel.IsBarOpen = false;
        // The bar's severity tint is translucent; an opaque, shadowed base keeps it readable over the rows
        // (the same treatment as the window-level InlineInfoBarPresenter).
        _infoBarHost = new WinoSurfaceView { Fill = NSColor.WindowBackground, CornerRadius = WinoStyle.GroupRadius, Hidden = true };
        _infoBarHost.Shadow = new NSShadow { ShadowColor = NSColor.Black.ColorWithAlphaComponent(0.22f), ShadowBlurRadius = 12, ShadowOffset = new CGSize(0, -3) };
        WinoLayout.Fill(_infoBar, _infoBarHost);

        _table = new MailTableView(this)
        {
            HeaderView = null,
            Style = NSTableViewStyle.Plain,
            IntercellSpacing = new CGSize(0, 0),
            AllowsMultipleSelection = true,
            AllowsEmptySelection = true,
            AllowsTypeSelect = false,
            FloatsGroupRows = true,
            BackgroundColor = NSColor.Clear,
            ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.FirstColumnOnly,
            UsesAutomaticRowHeights = false
        };
        var column = new NSTableColumn("mail") { ResizingMask = NSTableColumnResizing.Autoresizing, Width = 380, MinWidth = 100, MaxWidth = 10000 };
        _table.AddColumn(column);
        WinoAccessibility.Label(_table, Translator.SettingsMessageList_Title);
        _dataSource = new MailListTableDataSource(this);
        _delegate = new MailListTableDelegate(this);
        _table.DataSource = _dataSource;
        _table.Delegate = _delegate;
        _contextMenuDelegate = new MailContextMenuDelegate(this);
        _contextMenu = new NSMenu { Delegate = _contextMenuDelegate, AutoEnablesItems = false };
        _table.Menu = _contextMenu;

        _scroll = new NSScrollView
        {
            DocumentView = _table,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _scroll.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        _scroll.ContentView.PostsBoundsChangedNotifications = true;

        _emptyIcon = new WinoIconView(WinoIconGlyph.Inbox, 48, WinoStyle.TertiaryText);
        _emptyLabel = WinoStyle.Label(Translator.NoMessageEmptyFolder, WinoStyle.BodyStrong, maximumLines: 0);
        _emptyLabel.Alignment = NSTextAlignment.Center;
        _emptyDescription = WinoStyle.Label(Translator.MailSnooze_EmptyDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        _emptyDescription.Alignment = NSTextAlignment.Center;
        _emptyDescription.Hidden = true;
        _emptyDescription.PreferredMaxLayoutWidth = 280;
        _emptyState = WinoLayout.VStack(10, _emptyIcon, _emptyLabel, _emptyDescription, BuildVirtualEmptyButtons());
        _emptyState.Alignment = NSLayoutAttribute.CenterX;
        _emptyState.Hidden = true;
        _listProgress = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        var listHost = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_scroll, listHost);
        listHost.AddSubview(_emptyState);
        listHost.AddSubview(_listProgress);
        // The undo bar stacks above the update bar; both float over the bottom of the list.
        var bottomBars = WinoLayout.VStack(4, BuildUndoBar(), _infoBarHost);
        foreach (var bar in bottomBars.ArrangedSubviews) bar.WidthAnchor.ConstraintEqualTo(bottomBars.WidthAnchor).Active = true;
        listHost.AddSubview(bottomBars, NSWindowOrderingMode.Above, null);
        BuildDragBanner(listHost);
        listHost.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        NSLayoutConstraint.ActivateConstraints(
        [
            bottomBars.LeadingAnchor.ConstraintEqualTo(listHost.LeadingAnchor, 8),
            bottomBars.TrailingAnchor.ConstraintEqualTo(listHost.TrailingAnchor, -8),
            bottomBars.BottomAnchor.ConstraintEqualTo(listHost.BottomAnchor, -8),
            _emptyState.CenterXAnchor.ConstraintEqualTo(listHost.CenterXAnchor),
            _emptyState.CenterYAnchor.ConstraintEqualTo(listHost.CenterYAnchor),
            _emptyState.WidthAnchor.ConstraintLessThanOrEqualTo(listHost.WidthAnchor, 1, -40),
            _listProgress.CenterXAnchor.ConstraintEqualTo(listHost.CenterXAnchor),
            _listProgress.CenterYAnchor.ConstraintEqualTo(listHost.CenterYAnchor)
        ]);

        _onlineSearchPanel = BuildOnlineSearchPanel();
        _onlineSearchPanel.Hidden = true;

        var stack = new NSStackView
        {
            Orientation = NSUserInterfaceLayoutOrientation.Vertical,
            Spacing = 0,
            Alignment = NSLayoutAttribute.Leading,
            Distribution = NSStackViewDistribution.Fill,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        foreach (var view in new NSView[] { BuildActionBar(), header, BuildMissingSourceBar(), BuildAutomaticRepliesBar(), BuildSyncBar(), BuildOtherInboxLink(), BuildScopeBar(), BuildSmartSearchCard(), listHost, _onlineSearchPanel })
        {
            stack.AddArrangedSubview(view);
            view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        }
        // Windows: the zone pads 5 on the sides and top; the rows carry the remaining 4pt gutter.
        WinoLayout.Fill(stack, pane, 5, 5, 0, 5);
        return pane;
    }

    private NSView BuildOnlineSearchPanel()
    {
        var host = new WinoSurfaceView { Fill = WinoStyle.SubtleFill, CornerRadius = WinoStyle.GroupRadius };
        var glyph = new WinoIconView(WinoIconGlyph.GlobeSearch, 18, WinoStyle.Accent);
        var text = WinoLayout.VStack(2,
            WinoStyle.Label(Translator.OnlineSearchTry_Line1, WinoStyle.BodyStrong),
            WinoStyle.Label(Translator.OnlineSearchTry_Line2, WinoStyle.Caption, WinoStyle.SecondaryText));
        var row = WinoLayout.HStack(10, glyph, text);
        row.EdgeInsets = new NSEdgeInsets(10, 12, 10, 12);
        WinoLayout.Fill(row, host);
        var button = new NSButton { Bordered = false, Title = string.Empty, Transparent = true, TranslatesAutoresizingMaskIntoConstraints = false };
        button.Activated += (_, _) => Observe(RunOnlineSearchAsync());
        WinoLayout.Fill(button, host);
        WinoAccessibility.Label(button, $"{Translator.OnlineSearchTry_Line1} {Translator.OnlineSearchTry_Line2}");
        var outer = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(host, outer, 8, 12, 12, 12);
        return outer;
    }

    private NSButton GlyphButton(WinoIconGlyph glyph, double size, string label, Action action)
    {
        var button = new NSButton
        {
            Bordered = true,
            BezelStyle = NSBezelStyle.Recessed,
            ShowsBorderOnlyWhileMouseInside = true,
            Title = string.Empty,
            Image = WinoIcons.Image(glyph, size),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ContentTintColor = WinoStyle.PrimaryText,
            ToolTip = label,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        button.SetButtonType(NSButtonType.MomentaryPushIn);
        WinoAccessibility.Label(button, label);
        WinoLayout.Size(button, 32, 30);
        button.Activated += (_, _) => action();
        return button;
    }

    private void BindList()
    {
        if (_listBound) return;
        _listBound = true;
        _projection = new MailListProjection(ViewModel.MailCollection.Items, ViewModel.MailListOptions ?? new MailListProjectionOptions());
        _projection.ProjectionChanged += ProjectionChanged;
        ReloadNow();

        Bind(nameof(ViewModel.ActiveFolder), vm => vm.ActiveFolder?.FolderName ?? string.Empty, _ => UpdatePivots());
        Bind(nameof(ViewModel.SelectedFolderPivot), vm => vm.SelectedFolderPivot, _ => UpdatePivots());
        Bind(nameof(ViewModel.AreSearchResultsOnline), vm => vm.AreSearchResultsOnline, online => _onlineGlyph.Hidden = !online);
        Bind(nameof(ViewModel.IsEmptyFolderButtonVisible), vm => vm.IsEmptyFolderButtonVisible, visible => _emptyFolderButton.Hidden = !visible);
        Bind(nameof(ViewModel.SelectedFilterOption), vm => vm.SelectedFilterOption, _ => UpdateFilterMenu());
        Bind(nameof(ViewModel.SelectedSortingOption), vm => vm.SelectedSortingOption, _ => UpdateFilterMenu());
        ViewModel.PivotFolders.CollectionChanged += PivotFoldersChanged;
        Bind(nameof(ViewModel.MailListOptions), vm => vm.MailListOptions, options => _projection?.SetOptions(options ?? new MailListProjectionOptions()));
        Bind(nameof(ViewModel.IsMultiSelectionModeEnabled), vm => vm.IsMultiSelectionModeEnabled, ApplySelectionMode);
        Bind(nameof(ViewModel.IsInitializingFolder), vm => vm.IsInitializingFolder, _ => UpdateOverlays());
        Bind(nameof(ViewModel.IsEmpty), vm => vm.IsEmpty, _ => UpdateOverlays());
        Bind(nameof(ViewModel.IsFolderEmpty), vm => vm.IsFolderEmpty, _ => UpdateOverlays());
        Bind(nameof(ViewModel.IsInSearchMode), vm => vm.IsInSearchMode, _ => UpdateOverlays());
        Bind(nameof(ViewModel.IsOnlineSearchButtonVisible), vm => vm.IsOnlineSearchButtonVisible, visible => _onlineSearchPanel.Hidden = !visible);
        Bind(nameof(ViewModel.IsBarOpen), vm => vm.IsBarOpen, _ => UpdateInfoBar());
        Bind(nameof(ViewModel.BarMessage), vm => vm.BarMessage, _ => UpdateInfoBar());
        Bind(nameof(ViewModel.BarTitle), vm => vm.BarTitle, _ => UpdateInfoBar());
        Bind(nameof(ViewModel.SelectedItemsCount), vm => vm.SelectedItemsCount, count =>
        {
            // A reader kept under the multi-selection overlay must not reappear once nothing is selected.
            if (count == 0 && _paneChild is MailRenderingPageViewController && !_detachedComposerActive) ShowIdleContent();
            // The view model sets the pivot's selected count after it raises SelectedItemsCount.
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => { if (!_released) UpdatePivots(); });
            UpdateSelectAllCheckbox();
            UpdateMultiSelectionOverlay();
            CommandStateChanged?.Invoke(this, EventArgs.Empty);
        });
        Bind(nameof(ViewModel.MailActionResolver), vm => vm.MailActionResolver, _ => RefreshHoverActions());
        BindBars();

        _preferences.PreferenceChanged += PreferenceChanged;
        _pictures.PictureChanged += SenderPictureChanged;
        WinoStyle.AccentChanged += AccentChanged;
        WinoStyle.BackdropChanged += AccentChanged;
        RegisterDebugCommands();
        RegisterParityDebugCommands();
        BindDrag();
        _boundsObserver = NSNotificationCenter.DefaultCenter.AddObserver(NSView.BoundsChangedNotification, _ => ListScrolled(), _scroll.ContentView);
    }

    private bool _scrolledFromTop;

    private void ListScrolled()
    {
        CheckLoadMore();
        // The pinned date header hides the rows beneath it only once rows scroll under it (WinoMailGroupRowView).
        bool scrolled = _scroll.ContentView.Bounds.Y > 0.5;
        if (scrolled == _scrolledFromTop) return;
        _scrolledFromTop = scrolled;
        _table.EnumerateAvailableRowViews((rowView, _) => { if (rowView is WinoMailGroupRowView group) group.CoversRows = scrolled; });
    }

    private void ReleaseList()
    {
        if (!_listBound) return;
        _listBound = false;
        _preferences.PreferenceChanged -= PreferenceChanged;
        _pictures.PictureChanged -= SenderPictureChanged;
        WinoStyle.AccentChanged -= AccentChanged;
        WinoStyle.BackdropChanged -= AccentChanged;
        ViewModel.PivotFolders.CollectionChanged -= PivotFoldersChanged;
        if (_boundsObserver is not null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(_boundsObserver);
            _boundsObserver = null;
        }
        if (_projection is not null)
        {
            _projection.ProjectionChanged -= ProjectionChanged;
            _projection.Dispose();
            _projection = null;
        }
        _entries.Clear();
        if (_table is not null)
        {
            _table.EnumerateAvailableRowViews((rowView, _) =>
            {
                if (rowView.NumberOfColumns > 0 && rowView.ViewAtColumn(0) is WinoMailRowView cell) cell.Subscription = null;
            });
            _table.Menu = null;
            _table.DataSource = null!;
            _table.Delegate = null!;
            _table.ReloadData();
        }
        _contextMenuDelegate?.Dispose();
        _contextMenuDelegate = null;
        _dataSource?.Dispose();
        _dataSource = null;
        _delegate?.Dispose();
        _delegate = null;
    }

    private void PreferenceChanged(object? sender, string name)
        => OnUI(() =>
        {
            if (name is nameof(_preferences.MailItemDisplayMode) or nameof(_preferences.IsShowPreviewEnabled)
                or nameof(_preferences.IsShowSenderPicturesEnabled) or nameof(_preferences.IsHoverActionsEnabled)
                or nameof(_preferences.HoverActionButtonSize) or nameof(_preferences.HoverActionPosition)
                or nameof(_preferences.HoverActionAnimation) or nameof(_preferences.AccountNicknamePosition)
                or nameof(_preferences.AlwaysShowSenderAddress) or nameof(_preferences.MailTimeFormatPreference))
                ReloadNow();
            else BarsPreferenceChanged(name);
        });

    private void AccentChanged(object? sender, EventArgs args) => OnUI(() =>
    {
        if (!_listBound) return;
        ReloadNow();
        RefreshBarsAccent();
    });

    private void PivotFoldersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => OnUI(UpdatePivots);

    private void UpdatePivots()
    {
        var pivots = ViewModel.PivotFolders.ToArray();
        var items = pivots.Select(static pivot => new WinoPivotItem(pivot.FolderTitle, pivot.ShouldDisplaySelectedItemCount ? pivot.SelectedItemCount : 0)).ToArray();
        _pivotBar.SetItems(items, Array.IndexOf(pivots, ViewModel.SelectedFolderPivot));
    }

    /// <summary>Windows FolderPivotChanged: flag the pivots, clear the selection and run the pivot command.</summary>
    private void PivotClicked(int index)
    {
        var pivots = ViewModel.PivotFolders.ToArray();
        if (index < 0 || index >= pivots.Length || ReferenceEquals(pivots[index], ViewModel.SelectedFolderPivot)) return;
        foreach (var pivot in pivots) pivot.IsSelected = false;
        pivots[index].IsSelected = true;
        ViewModel.IsMultiSelectionModeEnabled = false;
        _table.DeselectAll(null);
        ViewModel.SelectedFolderPivot = pivots[index];
        _pivotBar.SelectedIndex = index;
        Observe(ViewModel.SelectedPivotChangedCommand.ExecuteAsync(pivots[index]));
    }

    private static NSPopUpButton CreateFilterButton(string title, NSImage image, NSMenu menu)
    {
        if (OperatingSystem.IsMacOSVersionAtLeast(15)) return NSPopUpButton.CreatePullDownButton(title, image, menu);
        // macOS 14 has no pullDownButtonWithTitle; the cell's own menu item draws the title so the menu keeps only the commands.
        var button = new NSPopUpButton(CGRect.Empty, true) { Menu = menu };
        if (button.Cell is NSPopUpButtonCell cell)
        {
            cell.UsesItemFromMenu = false;
            cell.MenuItem = new NSMenuItem(title) { Image = image };
        }
        return button;
    }

    private void UpdateFilterMenu()
    {
        _filterButton.Title = ViewModel.SelectedFilterOption?.Title ?? string.Empty;
        var items = _filterMenu.Items;
        int filters = ViewModel.FilterOptions.Count;
        for (int index = 0; index < filters && index < items.Length; index++)
            items[index].State = ReferenceEquals(ViewModel.FilterOptions[index], ViewModel.SelectedFilterOption) ? NSCellStateValue.On : NSCellStateValue.Off;
        for (int index = 0; index < ViewModel.SortingOptions.Count && filters + 1 + index < items.Length; index++)
            items[filters + 1 + index].State = ReferenceEquals(ViewModel.SortingOptions[index], ViewModel.SelectedSortingOption) ? NSCellStateValue.On : NSCellStateValue.Off;
    }

    private void SelectAllToggled()
    {
        if (_syncingSelectAll) return;
        if (_selectAllCheckbox.State == NSCellStateValue.On) SelectAllRows();
        else _table.DeselectAll(null);
    }

    private void UpdateSelectAllCheckbox()
    {
        _syncingSelectAll = true;
        _selectAllCheckbox.State = ViewModel.IsAllItemsSelected ? NSCellStateValue.On : NSCellStateValue.Off;
        _syncingSelectAll = false;
    }

    private void UpdateInfoBar()
    {
        bool open = ViewModel.IsBarOpen && !string.IsNullOrWhiteSpace(ViewModel.BarMessage);
        _infoBar.Title = ViewModel.BarTitle;
        _infoBar.Message = ViewModel.BarMessage;
        _infoBar.Severity = MapSeverity(ViewModel.BarSeverity);
        // Host first: the bar starts its auto-dismiss countdown only when it is really visible.
        _infoBarHost.Hidden = !open;
        _infoBar.Hidden = !open;
    }

    private void UpdateOverlays()
    {
        bool empty = _entries.Count == 0;
        // The Smart Search card says what happens; a spinner or "no results" under it would say it twice.
        bool card = ViewModel.IsSmartSearchCardVisible;
        bool loading = ViewModel.IsInitializingFolder && empty && !card;
        _listProgress.Hidden = !loading;
        if (loading) _listProgress.StartAnimation(null);
        else _listProgress.StopAnimation(null);
        bool searching = ViewModel.IsInSearchMode;
        _emptyLabel.StringValue = searching ? Translator.NoMessageCrieteria : ViewModel.EmptyFolderText;
        _emptyIcon.Icon = searching ? WinoIconGlyph.Find : ViewModel.IsSnoozedView ? WinoIconGlyph.Clock : WinoIconGlyph.Inbox;
        bool virtualEmpty = !searching && ViewModel.IsVirtualFolderView;
        _emptyDescription.StringValue = virtualEmpty
            ? $"{ViewModel.VirtualFolderDescription}\n\n{Translator.VirtualFolderList_LocalOnly}"
            : Translator.MailSnooze_EmptyDescription;
        _emptyDescription.Hidden = searching || !(ViewModel.IsSnoozedView || virtualEmpty);
        if (_virtualEmptyButtons is not null) _virtualEmptyButtons.Hidden = !virtualEmpty;
        _emptyState.Hidden = card || !(empty && !ViewModel.IsInitializingFolder);
    }

    private void ApplySelectionMode(bool enabled)
    {
        _selectionMode = enabled;
        _selectModeButton.State = enabled ? NSCellStateValue.On : NSCellStateValue.Off;
        _selectModeButton.ContentTintColor = enabled ? WinoStyle.Accent : WinoStyle.PrimaryText;
        // The checkbox narrows the text column, which can wrap the tile row onto another line.
        ScheduleTileRelayout(force: true);
        _table.EnumerateAvailableRowViews((rowView, _) =>
        {
            if (rowView is WinoMailTableRowView mailRow)
            {
                mailRow.IsSelectionMode = enabled;
                mailRow.NeedsDisplay = true;
                if (mailRow.NumberOfColumns > 0 && mailRow.ViewAtColumn(0) is WinoMailRowView cell)
                {
                    cell.IsSelectionMode = enabled;
                    cell.BackgroundStyle = mailRow.InteriorBackgroundStyle;
                }
            }
        });
    }

    private void SelectAllRows()
    {
        var indexes = new NSMutableIndexSet();
        for (int index = 0; index < _entries.Count; index++)
            if (_entries[index].Row is not null) indexes.Add((nuint)index);
        _table.SelectRows(indexes, false);
    }

    // ---- Projection to table ----

    /// <summary>
    /// Coalesces projection changes. Synchronization publishes many small batches; each one used to
    /// rebuild every entry and reload the whole table. The first change after a quiet period applies
    /// on the next run-loop turn, later ones in a burst wait until the throttle window has passed,
    /// so a burst costs a handful of table updates instead of one per batch.
    /// The projection may raise from any thread, hence the interlocked flag.
    /// </summary>
    private void ProjectionChanged(object? sender, EventArgs args)
    {
        if (_released || Interlocked.Exchange(ref _projectionApplyScheduled, 1) == 1) return;
        var sinceLast = System.Diagnostics.Stopwatch.GetElapsedTime(Interlocked.Read(ref _lastProjectionApply));
        var delay = sinceLast >= ProjectionThrottle ? TimeSpan.Zero : ProjectionThrottle - sinceLast;
        CoreFoundation.DispatchQueue.MainQueue.DispatchAfter(new CoreFoundation.DispatchTime(CoreFoundation.DispatchTime.Now, delay), () =>
        {
            Interlocked.Exchange(ref _projectionApplyScheduled, 0);
            if (_released || !_listBound) return;
            Interlocked.Exchange(ref _lastProjectionApply, System.Diagnostics.Stopwatch.GetTimestamp());
            ApplyEntries(forceReload: false);
        });
    }

    private void RebuildEntries()
    {
        _entries.Clear();
        if (_projection is null) return;
        bool grouped = (ViewModel.MailListOptions?.GroupMode ?? MailListGroupMode.Date) != MailListGroupMode.None;
        foreach (var group in _projection.Groups)
        {
            if (group.Count == 0) continue;
            if (grouped)
            {
                var title = MailRowMapper.GroupTitle(group.Key);
                if (!string.IsNullOrEmpty(title))
                    _entries.Add(new ListEntry(null, title, group.Key is MailListProjectionGroupKey { IsBackFromSnooze: true }));
            }
            foreach (var row in group) _entries.Add(new ListEntry(row, string.Empty));
        }
    }

    /// <summary>Rebuilds every row; used when the row appearance changes (preferences, theme, density).</summary>
    private void ReloadNow() => ApplyEntries(forceReload: true);

    private void ApplyEntries(bool forceReload)
    {
        if (_projection is null) return;
        int previousFirst = _table.SelectedRows.Count > 0 ? (int)_table.SelectedRows.FirstIndex : -1;
        int previousRowCount = _lastRowCount;
        int highlightAfterRemoval = -1;
        int previousSelectionCount = _selectionKeys.Count;
        var previousEntries = forceReload ? null : _entries.ToArray();
        RebuildEntries();
        _lastRowCount = _entries.Count(static entry => entry.Row is not null);

        _restoringSelection = true;
        try
        {
            if (previousEntries is null || !TryApplyIncrementally(previousEntries)) _table.ReloadData();
            var indexes = new NSMutableIndexSet();
            for (int index = 0; index < _entries.Count; index++)
                if (_entries[index].Row is { } row && _selectionKeys.Contains(SelectionKey(row))) indexes.Add((nuint)index);

            // Removing the shown message selects its neighbour when the preference asks for it.
            bool smallRemoval = previousRowCount - _lastRowCount is > 0 && previousRowCount - _lastRowCount <= previousSelectionCount + 1;
            if (indexes.Count == 0 && previousSelectionCount > 0 && previousFirst >= 0 && smallRemoval
                && (_preferences.AutoSelectNextItem || ShouldHighlightAfterRemoval()) && !ViewModel.IsInitializingFolder && !_selectionMode)
            {
                int candidate = Math.Min(previousFirst, _entries.Count - 1);
                while (candidate >= 0 && candidate < _entries.Count && _entries[candidate].Row is null) candidate++;
                if (candidate >= _entries.Count) candidate = _entries.FindLastIndex(static entry => entry.Row is not null);
                if (candidate >= 0 && _preferences.AutoSelectNextItem) indexes.Add((nuint)candidate);
                else if (candidate >= 0) highlightAfterRemoval = candidate;
            }
            _table.SelectRows(indexes, false);
        }
        finally { _restoringSelection = false; }

        _animateThreadChange = false;
        SyncSelectionFromTable();
        if (highlightAfterRemoval >= 0) Highlight(highlightAfterRemoval);
        UpdateOverlays();
        CheckLoadMore();
    }

    /// <summary>
    /// Applies a projection change as one batched insert or remove when the new entries only add
    /// to, or only drop from, the shown ones in the same order (the usual synchronization and
    /// delete cases). Existing row views stay realized, so the table neither re-measures every row
    /// nor rebinds every visible cell. Anything else (re-sorts, moves) falls back to a full reload.
    /// </summary>
    private const double ThreadAnimationDuration = 0.22;
    private bool _animateThreadChange;

    private bool TryApplyIncrementally(ListEntry[] previous)
    {
        if (previous.Length == 0 || _entries.Count == 0 || (nint)previous.Length != _table.RowCount) return false;
        if (previous.Length == _entries.Count)
        {
            for (int index = 0; index < previous.Length; index++)
                if (!Equals(previous[index], _entries[index])) return false;
            // Single messages update through their own property subscriptions; only thread heads
            // summarise leaves that may have changed inside an unchanged entry list.
            RefreshVisibleCells(threadHeadsOnly: true);
            return true;
        }

        bool inserting = _entries.Count > previous.Length;
        IReadOnlyList<ListEntry> longer = inserting ? _entries : previous;
        IReadOnlyList<ListEntry> shorter = inserting ? previous : _entries;
        var changed = new NSMutableIndexSet();
        int matched = 0;
        for (int index = 0; index < longer.Count; index++)
        {
            if (matched < shorter.Count && Equals(longer[index], shorter[matched])) matched++;
            else changed.Add((nuint)index);
        }
        if (matched != shorter.Count) return false;

        // A thread the user opens or closes slides its messages in or out, timed like the pane's calendar groups;
        // synchronization and deletes stay instant.
        bool animate = _animateThreadChange && !NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion;
        var animation = !animate ? NSTableViewAnimation.None
            : (inserting ? NSTableViewAnimation.SlideDown : NSTableViewAnimation.SlideUp) | NSTableViewAnimation.Fade;
        if (animate)
        {
            NSAnimationContext.BeginGrouping();
            NSAnimationContext.CurrentContext.Duration = ThreadAnimationDuration;
            NSAnimationContext.CurrentContext.TimingFunction = CoreAnimation.CAMediaTimingFunction.FromName(CoreAnimation.CAMediaTimingFunction.EaseInEaseOut);
        }
        _table.BeginUpdates();
        try
        {
            if (inserting) _table.InsertRows(changed, animation);
            else _table.RemoveRows(changed, animation);
        }
        finally
        {
            _table.EndUpdates();
            if (animate) NSAnimationContext.EndGrouping();
        }
        RefreshVisibleCells();
        return true;
    }

    /// <summary>Rebinds the realized mail cells so thread heads pick up new leaves and counts.</summary>
    private void RefreshVisibleCells(bool threadHeadsOnly = false)
    {
        var visible = _table.RowsInRect(_table.VisibleRect());
        var heights = new NSMutableIndexSet();
        for (nint index = visible.Location; index < visible.Location + visible.Length; index++)
        {
            if (RowAt(index) is not { } row || _table.GetView(0, index, false) is not WinoMailRowView cell) continue;
            if (threadHeadsOnly && !row.IsThreadHead) continue;
            var before = cell.Model;
            BindCell(cell, row);
            if (TileLayoutChanged(before, cell.Model)) heights.Add((nuint)index);
        }
        if (heights.Count > 0) NoteHeightsChanged(heights);
    }

    /// <summary>True when the row's tile line appeared, disappeared or got other tiles (which can wrap differently).</summary>
    private static bool TileLayoutChanged(WinoMailRowModel before, WinoMailRowModel after)
        => before.HasTileLine != after.HasTileLine
            || (after.HasTileLine && !WinoMailRowMeasure.SameTileLayout(before.Tiles, after.Tiles));

    /// <summary>Re-measures rows without the default height animation.</summary>
    private void NoteHeightsChanged(NSIndexSet indexes)
    {
        NSAnimationContext.BeginGrouping();
        NSAnimationContext.CurrentContext.Duration = 0;
        _table.NoteHeightOfRowsWithIndexesChanged(indexes);
        NSAnimationContext.EndGrouping();
    }

    /// <summary>
    /// The tile row wraps by width, so rows with tiles change height when the list is resized or the
    /// select-mode checkbox appears. Coalesced to one re-measure per run-loop turn, and only for those rows.
    /// </summary>
    private void ScheduleTileRelayout(bool force = false)
    {
        if (!_listBound || Density == WinoMailRowDensity.Compact) return;
        double width = TableRowWidth;
        if (!force && Math.Abs(width - _tileLayoutWidth) < 0.5) return;
        if (Interlocked.Exchange(ref _tileRelayoutScheduled, 1) == 1) return;
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            Interlocked.Exchange(ref _tileRelayoutScheduled, 0);
            if (_released || !_listBound) return;
            _tileLayoutWidth = TableRowWidth;
            var indexes = new NSMutableIndexSet();
            for (int index = 0; index < _entries.Count; index++)
                if (_entries[index].Row is { } row && MailRowMapper.HasTiles(row)) indexes.Add((nuint)index);
            if (indexes.Count > 0) NoteHeightsChanged(indexes);
        });
    }

    private double TableRowWidth
    {
        get
        {
            var columns = _table.TableColumns();
            double width = columns.Length > 0 ? (double)columns[0].Width : 0;
            return width > 0 ? width : (double)_scroll.ContentView.Bounds.Width;
        }
    }

    private static string SelectionKey(MailListRow row)
        => row.IsThreadHead ? "T:" + row.ThreadKey : "I:" + row.SourceItem.StableId.ToString("N");

    private MailListRow? RowAt(nint index)
        => index >= 0 && index < _entries.Count ? _entries[(int)index].Row : null;

    private void SyncSelectionFromTable()
    {
        if (_projection is null) return;
        var selectedRows = new List<MailListRow>();
        foreach (var index in _table.SelectedRows.ToArray())
            if (RowAt((nint)index) is { } row) selectedRows.Add(row);

        _selectionKeys.Clear();
        foreach (var row in selectedRows) _selectionKeys.Add(SelectionKey(row));
        if (_highlightPending) return;

        var result = MailListSelectionSnapshotBuilder.Build(selectedRows, _projection, RowAt(_table.SelectedRow));
        if (result.Signature == _lastPublishedSelection) return;
        _lastPublishedSelection = result.Signature;
        ViewModel.ApplyMailSelectionSnapshot(result.Snapshot);
    }

    private void ToggleThread(MailListRow row)
    {
        if (_projection is null || row.Thread is null) return;
        _animateThreadChange = true;
        if (row.IsExpanded) _projection.CollapseThread(row.Thread.Key);
        else _projection.ExpandThread(row.Thread.Key);
    }

    /// <summary>
    /// Windows thread click: a collapsed thread expands and selects its ordered representative message
    /// (newest or oldest first, per the thread order preference); an expanded one collapses.
    /// </summary>
    private void ThreadHeadClicked(nint index)
    {
        if (_projection is null || RowAt(index) is not { IsThreadHead: true, Thread: { Count: > 1 } thread } row) return;
        _animateThreadChange = true;
        if (row.IsExpanded)
        {
            _projection.CollapseThread(thread.Key);
            return;
        }
        _selectionKeys.Clear();
        _selectionKeys.Add("I:" + thread.RepresentativeItem.StableId.ToString("N"));
        _projection.ExpandThread(thread.Key);
        ApplyEntries(forceReload: false);
    }

    private void CheckLoadMore()
    {
        if (!_listBound || _entries.Count == 0) return;
        var visible = _scroll.ContentView.Bounds;
        var documentHeight = _table.Frame.Height;
        if (documentHeight - (visible.Y + visible.Height) > 600) return;
        var command = ViewModel.LoadMoreItemsCommand;
        if (command.CanExecute(null)) Observe(command.ExecuteAsync(null));
    }

    // ---- Cells ----

    private WinoMailRowDensity Density => RowDensityOverride ?? MailRowMapper.Density(_preferences);

    /// <summary>Compact and single-line rows have no preview line, so an answer lists its mails with medium rows that show the reason.</summary>
    private WinoMailRowDensity? RowDensityOverride => _densityOverride
        ?? (ViewModel.IsSmartSearchAnswer && MailRowMapper.Density(_preferences) == WinoMailRowDensity.Compact ? WinoMailRowDensity.Medium : null);

    private bool IsSingleLine => _singleLineOverride ?? (RowDensityOverride is null && MailRowMapper.IsSingleLine(_preferences));

    private nfloat RowHeight(nint index)
    {
        if (RowAt(index) is not { } row) return (nfloat)WinoMailRowMeasure.GroupRowHeight;
        if (IsSingleLine) return (nfloat)WinoMailRowModel.SingleLineHeight;
        var density = Density;
        if (density == WinoMailRowDensity.Compact || !MailRowMapper.HasTiles(row))
            return (nfloat)WinoMailRowModel.HeightFor(density, [], 0);
        var kind = row.Kind == MailListRowKind.ThreadChild ? WinoMailRowKind.ThreadChild : WinoMailRowKind.Single;
        _tileLayoutWidth = TableRowWidth;
        var textWidth = WinoMailRowMetrics.TextWidth(_tileLayoutWidth, density, kind, _preferences.IsShowSenderPicturesEnabled, _selectionMode);
        return (nfloat)WinoMailRowModel.HeightFor(density, MailRowMapper.Tiles(row), textWidth);
    }

    private NSView CreateCell(NSTableView tableView, nint index)
    {
        var entry = _entries[(int)index];
        if (entry.Row is null)
        {
            var header = tableView.MakeView(WinoMailGroupHeaderView.ReuseIdentifier, this) as WinoMailGroupHeaderView ?? new WinoMailGroupHeaderView();
            header.Title = entry.Title;
            header.SetAction(entry.IsBackFromSnooze ? Translator.MailListGroup_BackFromSnoozeHide : null,
                entry.IsBackFromSnooze ? () => ViewModel.HideBackFromSnoozeCommand.Execute(null) : null);
            header.RefreshTheme();
            return header;
        }

        if (tableView.MakeView(WinoMailRowView.ReuseIdentifier, this) is not WinoMailRowView cell)
        {
            cell = new WinoMailRowView();
            cell.SetLabels(Translator.MailOperation_Archive, Translator.MailOperation_Delete, Translator.MailOperation_SetFlag,
                Translator.MailOperation_ClearFlag, Translator.MailOperation_MarkAsRead, Translator.MailOperation_MarkAsUnread, Translator.MailOperation_MoveJunk);
            cell.HoverActionInvoked += (sender, kind) =>
            {
                if ((sender as WinoMailRowView)?.Item is MailListRow hovered)
                    Observe(ViewModel.ExecuteHoverActionCommand.ExecuteAsync(new HoverActionCommandRequest(kind, hovered)));
            };
            cell.ThreadToggleRequested += (sender, _) =>
            {
                if ((sender as WinoMailRowView)?.Item is MailListRow toggled) ToggleThread(toggled);
            };
            cell.CheckboxToggled += (sender, _) =>
            {
                if (sender is not WinoMailRowView toggledCell) return;
                nint row = _table.RowForView(toggledCell);
                if (row < 0) return;
                if (_table.IsRowSelected(row)) _table.DeselectRow(row);
                else _table.SelectRow(row, true);
            };
        }

        BindCell(cell, entry.Row);
        return cell;
    }

    /// <summary>The row snapshot with the sender's Gravatar or favicon when one is cached.</summary>
    private WinoMailRowModel MapRow(MailListRow row)
    {
        var model = MailRowMapper.Map(row, _preferences, ViewModel.IsMergedAccountView, RowDensityOverride, ViewModel.ActiveFolder is Wino.Mail.ViewModels.MenuItems.VirtualFolderMenuItem { SpansSeveralFolders: true }, _singleLineOverride);
        return model.ShowPicture ? model with { Picture = _pictures.Get(model.SenderAddress, Wino.Mail.ViewModels.Data.SenderPictureMessages.For(row.SourceItem, model.SenderAddress)) } : model;
    }

    /// <summary>A sender picture arrived or changed: re-apply the visible rows from that sender (all rows when null).</summary>
    private void SenderPictureChanged(object? sender, string? address) => OnUI(() =>
    {
        if (!_listBound) return;
        var visible = _table.RowsInRect(_table.VisibleRect());
        for (nint index = visible.Location; index < visible.Location + visible.Length; index++)
        {
            if (RowAt(index) is not { } row || _table.GetView(0, index, false) is not WinoMailRowView cell) continue;
            if (address is not null && !string.Equals(cell.Model.SenderAddress?.Trim(), address, StringComparison.OrdinalIgnoreCase)) continue;
            cell.Apply(MapRow(row));
        }
        UpdateMultiSelectionOverlay();
    });

    private HoverActionSet ResolveHoverActions(MailListRow row)
    {
        if (ViewModel.MailActionResolver is { } resolver) return resolver.ResolveHoverActions(row);
        var defaults = MailListActionPreferences.GetDefaultHoverActions(_preferences);
        return new HoverActionSet(MailListActionResolver.ToHoverActionKind(defaults.Left),
            MailListActionResolver.ToHoverActionKind(defaults.Center), MailListActionResolver.ToHoverActionKind(defaults.Right));
    }

    private void RefreshHoverActions()
    {
        if (!_listBound) return;
        var visible = _table.RowsInRect(_table.VisibleRect());
        for (nint index = visible.Location; index < visible.Location + visible.Length; index++)
        {
            if (RowAt(index) is { } row && _table.GetView(0, index, false) is WinoMailRowView cell)
                cell.HoverActions = ResolveHoverActions(row);
        }
    }

    private void BindCell(WinoMailRowView cell, MailListRow row)
    {
        cell.Item = row;
        cell.IsSelectionMode = _selectionMode;
        cell.HoverActionsEnabled = _preferences.IsHoverActionsEnabled;
        cell.HoverActions = ResolveHoverActions(row);
        cell.HoverButtonSize = _preferences.HoverActionButtonSize;
        cell.HoverPosition = _preferences.HoverActionPosition switch
        {
            MailHoverActionPosition.RightTop => HoverActionPosition.RightTop,
            MailHoverActionPosition.RightBottom => HoverActionPosition.RightBottom,
            MailHoverActionPosition.TopCenter => HoverActionPosition.TopCenter,
            MailHoverActionPosition.BottomCenter => HoverActionPosition.BottomCenter,
            _ => HoverActionPosition.RightCenter,
        };
        cell.HoverAnimation = _preferences.HoverActionAnimation switch
        {
            MailHoverActionAnimation.Slide => HoverActionAnimation.Slide,
            MailHoverActionAnimation.NoAnimation => HoverActionAnimation.NoAnimation,
            _ => HoverActionAnimation.Popup,
        };
        cell.Apply(MapRow(row));

        var leaves = (row.IsThreadHead ? row.LeafItems : [row.SourceItem]).OfType<INotifyPropertyChanged>().ToArray();
        var shown = cell.Model;
        // A synchronized mail raises many property changes in a row (and a thread head hears all of
        // its leaves). Coalesce them into one re-map per run-loop turn instead of one per property.
        int pending = 0;
        bool rebind = false;
        bool commandState = false;
        bool active = true;
        void Schedule(bool leavesChanged, bool commandStateChanged = false)
        {
            if (leavesChanged) rebind = true;
            if (commandStateChanged) commandState = true;
            if (Interlocked.Exchange(ref pending, 1) == 1) return;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                Interlocked.Exchange(ref pending, 0);
                if (!active || _released || !ReferenceEquals(cell.Item, row)) return;
                // Read and flag state of the selection drives the toolbar's Mark as read/unread and Flag/Unflag.
                if (commandState)
                {
                    commandState = false;
                    if (leaves.OfType<MailItemViewModel>().Any(leaf => ViewModel.SelectedItems.Contains(leaf)))
                    {
                        UpdateMultiSelectionOverlay();
                        CommandStateChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
                // The thread gained or lost leaves: subscribe to the new set.
                if (rebind) BindCell(cell, row);
                else cell.Apply(MapRow(row));
                if (TileLayoutChanged(shown, cell.Model))
                {
                    nint index = _table.RowForView(cell);
                    if (index >= 0) NoteHeightsChanged(new NSIndexSet((nuint)index));
                }
                shown = cell.Model;
            });
        }
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName is nameof(MailItemViewModel.IsSelected) or nameof(MailItemViewModel.ThumbnailUpdatedEvent)) return;
            Schedule(false, args.PropertyName is nameof(MailItemViewModel.IsRead) or nameof(MailItemViewModel.IsFlagged) or nameof(MailItemViewModel.IsServerScheduledSend));
        };
        foreach (var leaf in leaves) leaf.PropertyChanged += handler;
        PropertyChangedEventHandler rowHandler = (_, args) =>
            Schedule(args.PropertyName is nameof(MailListRow.Thread) or nameof(MailListRow.LeafItems));
        row.PropertyChanged += rowHandler;
        cell.Subscription = new ActionDisposable(() =>
        {
            active = false;
            foreach (var leaf in leaves) leaf.PropertyChanged -= handler;
            row.PropertyChanged -= rowHandler;
        });
    }

    private NSTableRowView CreateRowView(NSTableView tableView, nint index)
    {
        if (RowAt(index) is null)
        {
            var groupRow = tableView.MakeView(WinoMailGroupRowView.ReuseIdentifier, this) as WinoMailGroupRowView ?? new WinoMailGroupRowView();
            groupRow.CoversRows = _scrolledFromTop;
            return groupRow;
        }
        var rowView = tableView.MakeView(WinoMailTableRowView.ReuseIdentifier, this) as WinoMailTableRowView ?? new WinoMailTableRowView();
        rowView.IsSelectionMode = _selectionMode;
        return rowView;
    }

    private NSIndexSet ProposeSelection(NSIndexSet proposed)
    {
        var filtered = new NSMutableIndexSet();
        foreach (var index in proposed.ToArray())
            if (RowAt((nint)index) is not null) filtered.Add(index);
        return filtered;
    }

    private void TableSelectionChanged()
    {
        if (_restoringSelection) return;
        AccessibilitySelectionChanging();
        SyncSelectionFromTable();
    }

    /// <summary>
    /// Debug bridge commands for screenshots: selectmail N · density compact|medium|spacious|auto ·
    /// multiselect on|off · hover N|off · listwidth W.
    /// </summary>
    private void RegisterDebugCommands()
    {
#if DEBUG
        int MailRowIndex(int ordinal)
        {
            int seen = -1;
            for (int index = 0; index < _entries.Count; index++)
                if (_entries[index].Row is not null && ++seen == ordinal) return index;
            return -1;
        }
        MacDebugBridge.Register("selectmail", args =>
        {
            if (_released) return Task.FromResult("released");
            var indexes = new NSMutableIndexSet();
            foreach (var arg in args.Length == 0 ? ["0"] : args)
            {
                int index = MailRowIndex(int.Parse(arg));
                if (index >= 0) indexes.Add((nuint)index);
            }
            if (indexes.Count == 0) return Task.FromResult("no such row");
            _table.SelectRows(indexes, false);
            _table.ScrollRowToVisible((nint)indexes.FirstIndex);
            return Task.FromResult("ok");
        });
        // "mail-menu N" prints the context menu the list builds for row N (titles, separators, submenus, [off] disabled, [red] destructive).
        MacDebugBridge.Register("mail-menu", async args =>
        {
            if (_released || _contextMenu is null) return "released";
            int index = MailRowIndex(int.Parse(args[0]));
            if (index < 0) return "no such row";
            BuildContextMenu(_contextMenu, index);
            await Task.Delay(1500);
            return DescribeMenu(_contextMenu);
        });
        // "mail-rightclick N" right-clicks row N through the table's own right-mouse path, which opens the menu; "mail-menu-close" ends the tracking.
        MacDebugBridge.Register("mail-rightclick", args =>
        {
            if (_released || _table.Window is not { } window) return Task.FromResult("released");
            int index = MailRowIndex(int.Parse(args[0]));
            if (index < 0) return Task.FromResult("no such row");
            if (_table.GetRowView(index, false) is not { } rowView) return Task.FromResult("row not visible");
            var location = rowView.ConvertPointToView(new CoreGraphics.CGPoint(rowView.Bounds.GetMidX(), rowView.Bounds.GetMidY()), null);
            var click = NSEvent.MouseEvent(NSEventType.RightMouseDown, location, (NSEventModifierMask)0, NSProcessInfo.ProcessInfo.SystemUptime,
                window.WindowNumber, null, 0, 1, 1f);
            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() => _table.RightMouseDown(click));
            return Task.FromResult("opened");
        });
        MacDebugBridge.Register("mail-menu-close", _ => Task.FromResult(_contextMenu is null ? "released" : Close(_contextMenu)));
        // "swipe N leading|trailing [run]" prints the resolved swipe operation for mail row N and optionally runs it.
        MacDebugBridge.Register("swipe", async args =>
        {
            int index = MailRowIndex(int.Parse(args[0]));
            if (index < 0 || RowAt(index) is not { } row) return "no such row";
            bool leading = args.Length < 2 || args[1] == "leading";
            var operation = ViewModel.ResolveSwipeOperation(row, leading);
            if (args.Length > 2 && args[2] == "run") await ViewModel.ExecuteSwipeAsync(row, leading);
            return operation.ToString();
        });
        // "search TEXT" submits a shell search; "search" alone clears it.
        MacDebugBridge.Register("search", async args =>
        {
            if (args.Length == 0) await SearchClearedAsync();
            else await SearchSubmittedAsync(string.Join(' ', args));
            await Task.Delay(1500);
            return $"rows={_entries.Count(static entry => entry.Row is not null)} searching={ViewModel.IsInSearchMode}";
        });
        // "rowrect N" prints the screen centre of mail row N in top-left screen coordinates, for synthetic clicks.
        MacDebugBridge.Register("rowrect", args =>
        {
            int index = MailRowIndex(int.Parse(args[0]));
            if (index < 0 || _table.Window is not { } window || window.Screen is not { } screen) return Task.FromResult("no such row");
            var inWindow = _table.ConvertRectToView(_table.RectForRow(index), null);
            var onScreen = window.ConvertRectToScreen(inWindow);
            return Task.FromResult($"{onScreen.GetMidX():0} {screen.Frame.Height - onScreen.GetMidY():0}");
        });
        // "mailop OPERATION" runs a MailOperation on the selection, as the reading-pane bar does.
        MacDebugBridge.Register("mailop", args =>
        {
            if (_released) return Task.FromResult("released");
            if (ViewModel.SelectedItemsCount == 0) return Task.FromResult("no selection");
            RunSelectionOperation(Enum.Parse<MailOperation>(args[0], true));
            return Task.FromResult("ok");
        });
        // "thread-toggle [N]" expands or collapses the Nth thread head in the list (default the first).
        MacDebugBridge.Register("thread-toggle", args =>
        {
            if (_released) return Task.FromResult("released");
            var heads = _entries.Select(entry => entry.Row).OfType<MailListRow>().Where(row => row.IsThreadHead).ToList();
            int index = args.Length > 0 ? int.Parse(args[0]) : 0;
            if (index >= heads.Count) return Task.FromResult($"threads={heads.Count}");
            if (args.Length > 1 && args[1] == "show")
            {
                _table.ScrollRowToVisible(_entries.FindIndex(entry => ReferenceEquals(entry.Row, heads[index])));
                return Task.FromResult("shown");
            }
            ToggleThread(heads[index]);
            return Task.FromResult($"toggled {index} of {heads.Count}");
        });
        // "mailinfo" reports the selection's state and the list size.
        MacDebugBridge.Register("mailinfo", _ => Task.FromResult(_released ? "released" :
            $"rows={_entries.Count(entry => entry.Row is not null)} selected={ViewModel.SelectedItemsCount} " +
            string.Join(" | ", ViewModel.SelectedItems.Take(3).Select(item => $"'{item.Subject}' read={item.IsRead} flagged={item.IsFlagged} folder={item.MailCopy.FolderId}"))));
        // "listbar" opens the list's own status InfoBar, as a finished synchronization does.
        MacDebugBridge.Register("listbar", _ =>
        {
            ViewModel.BarSeverity = InfoBarMessageType.Success;
            ViewModel.BarTitle = "Inbox";
            ViewModel.BarMessage = "up to date";
            ViewModel.IsBarOpen = true;
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("density", args =>
        {
            _singleLineOverride = args.Length == 0 ? null : args[0].Equals("singleline", StringComparison.OrdinalIgnoreCase);
            _densityOverride = args.Length == 0 ? null : args[0].ToLowerInvariant() switch
            {
                "compact" or "singleline" => WinoMailRowDensity.Compact,
                "spacious" => WinoMailRowDensity.Spacious,
                "medium" => WinoMailRowDensity.Medium,
                _ => null
            };
            if (!_released) ReloadNow();
            return Task.FromResult("ok " + (IsSingleLine ? "SingleLine" : Density.ToString()));
        });
        MacDebugBridge.Register("multiselect", args =>
        {
            ViewModel.IsMultiSelectionModeEnabled = args.Length == 0 || args[0].StartsWith("on", StringComparison.OrdinalIgnoreCase) || args[0] == "1";
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("hover", args =>
        {
            _table.EnumerateAvailableRowViews((rowView, _) => (rowView as WinoMailTableRowView)?.SetHovered(false));
            if (args.Length > 0 && !args[0].StartsWith("off", StringComparison.OrdinalIgnoreCase))
            {
                int index = MailRowIndex(int.Parse(args[0]));
                if (index >= 0 && _table.GetRowView(index, false) is WinoMailTableRowView row) row.SetHovered(true);
            }
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("listwidth", args => { SetListWidth(double.Parse(args[0])); return Task.FromResult("ok"); });
        MacDebugBridge.Register("snapzone", args =>
        {
            // Renders one zone on its own for close inspection: snapzone list|reader NAME.
            var view = args.Length > 0 && args[0].StartsWith("r", StringComparison.OrdinalIgnoreCase) ? (NSView)_readerZone : _listZone;
            view.LayoutSubtreeIfNeeded();
            var rep = view.BitmapImageRepForCachingDisplayInRect(view.Bounds);
            if (rep is null) return Task.FromResult("no rep");
            view.CacheDisplay(view.Bounds, rep);
            using var data = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary());
            var file = Path.Combine(Path.GetTempPath(), "wino-debug", (args.Length > 1 ? args[1] : "zone") + ".png");
            data?.Save(NSUrl.FromFilename(file), true);
            return Task.FromResult(Path.GetFileName(file));
        });
        MacDebugBridge.Register("sheet-confirm", _ =>
        {
            foreach (var window in AppWindows.All())
            {
                if (!window.IsVisible || window.SheetParent is null || window.ContentView is null) continue;
                var button = FindDefaultButton(window.ContentView);
                if (button is null) continue;
                button.PerformClick(button);
                return Task.FromResult("confirmed " + button.Title);
            }
            return Task.FromResult("no sheet with a default button");
        });
        MacDebugBridge.Register("dismiss", _ =>
        {
            int closed = 0;
            foreach (var window in AppWindows.All())
            {
                if (!window.IsVisible || (window is not NSPanel && window.SheetParent is null)) continue;
                if (window.SheetParent is { } parent) parent.EndSheet(window);
                else window.Close();
                closed++;
            }
            if (NSApplication.SharedApplication.ModalWindow is not null) NSApplication.SharedApplication.StopModal();
            return Task.FromResult("closed " + closed);
        });
#endif
    }

#if DEBUG
    private static NSButton? FindDefaultButton(NSView view)
    {
        if (view is NSButton { KeyEquivalent: "\r" } button) return button;
        foreach (var child in view.Subviews)
            if (FindDefaultButton(child) is { } found) return found;
        return null;
    }
#endif

    private sealed class MailListTableDataSource(MailListPageViewController owner) : NSTableViewDataSource
    {
        public override nint GetRowCount(NSTableView tableView) => owner._entries.Count;

        public override INSPasteboardWriting? GetPasteboardWriterForRow(NSTableView tableView, nint row) => owner.PasteboardWriterForRow(row);

        public override void DraggingSessionWillBegin(NSTableView tableView, NSDraggingSession draggingSession, CGPoint willBeginAtScreenPoint, NSIndexSet rowIndexes)
            => owner.DragWillBegin(draggingSession, willBeginAtScreenPoint, rowIndexes);

        public override void DraggingSessionEnded(NSTableView tableView, NSDraggingSession draggingSession, CGPoint endedAtScreenPoint, NSDragOperation operation)
            => owner.DragEnded();
    }

    private sealed class MailListTableDelegate(MailListPageViewController owner) : NSTableViewDelegate
    {
        public override NSView GetViewForItem(NSTableView tableView, NSTableColumn? tableColumn, nint row) => owner.CreateCell(tableView, row);
        public override NSTableRowView CoreGetRowView(NSTableView tableView, nint row) => owner.CreateRowView(tableView, row);
        public override nfloat GetRowHeight(NSTableView tableView, nint row) => owner.RowHeight(row);
        public override bool IsGroupRow(NSTableView tableView, nint row) => owner.RowAt(row) is null;
        public override bool ShouldSelectRow(NSTableView tableView, nint row) => owner.RowAt(row) is not null;
        public override NSIndexSet GetSelectionIndexes(NSTableView tableView, NSIndexSet proposedSelectionIndexes) => owner.ProposeSelection(proposedSelectionIndexes);
        public override void SelectionDidChange(NSNotification notification) => owner.TableSelectionChanged();
        public override NSTableViewRowAction[] RowActions(NSTableView tableView, nint row, NSTableRowActionEdge edge) => owner.SwipeActions(row, edge);

        /// <summary>Rows scrolled out or reloaded go to the reuse queue: drop their item subscriptions now.</summary>
        public override void DidRemoveRowView(NSTableView tableView, NSTableRowView rowView, nint row)
        {
            if (rowView.NumberOfColumns > 0 && rowView.ViewAtColumn(0) is WinoMailRowView cell)
            {
                cell.Subscription = null;
                cell.Item = null;
            }
        }
    }

    /// <summary>
    /// Table subclass: keeps its one column as wide as the table so rows stretch to the trailing
    /// edge, and handles keys (arrows open and close threads, Delete removes the selection).
    /// </summary>
    private sealed class MailTableView(MailListPageViewController owner) : NSTableView
    {
        public override void Layout()
        {
            var columns = TableColumns();
            var width = EnclosingScrollView?.ContentView.Bounds.Width ?? Bounds.Width;
            if (columns.Length > 0 && width > 0 && Math.Abs(columns[0].Width - width) > 0.5)
            {
                columns[0].Width = width;
                owner.ScheduleTileRelayout();
            }
            base.Layout();
        }

        /// <summary>
        /// In select mode a plain click toggles the clicked row: the table gets it as a ⌘-click. Rewriting the
        /// proposed selection instead depended on the current event type, which trackpad pressure and small
        /// drags change mid-click, and then the click replaced the whole selection.
        /// </summary>
        public override void MouseDown(NSEvent theEvent)
        {
            if (owner._selectionMode && (theEvent.ModifierFlags & (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask)) == 0
                && NSEvent.MouseEvent(theEvent.Type, theEvent.LocationInWindow, theEvent.ModifierFlags | NSEventModifierMask.CommandKeyMask,
                    theEvent.Timestamp, theEvent.WindowNumber, null, theEvent.EventNumber, theEvent.ClickCount, theEvent.Pressure) is { } toggle)
            {
                base.MouseDown(toggle);
                return;
            }
            owner._dragBeganInClick = false;
            var row = GetRow(ConvertPointFromView(theEvent.LocationInWindow, null));
            base.MouseDown(theEvent);
            // A click on the highlighted row changes no selection, so it opens the row here.
            owner.PublishHighlight();
            if (!owner._selectionMode && theEvent.ClickCount == 1 && !owner._dragBeganInClick
                && (theEvent.ModifierFlags & (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask)) == 0)
                owner.ThreadHeadClicked(row);
        }

        public override void KeyDown(NSEvent theEvent)
        {
            var key = theEvent.CharactersIgnoringModifiers;
            // Esc clears the selection (Windows list accelerator); with nothing selected it keeps propagating.
            if (theEvent.KeyCode == EscapeKeyCode && SelectedRowCount > 0) { DeselectAll(null); return; }
            if (owner.AccessibilityTableKeyDown(theEvent, base.KeyDown)) return;
            if (!string.IsNullOrEmpty(key) && owner.RowAt(SelectedRow) is { } row)
            {
                char character = key[0];
                if (character == (char)NSFunctionKey.RightArrow && row.IsThreadHead && !row.IsExpanded) { owner.ToggleThread(row); return; }
                if (character == (char)NSFunctionKey.LeftArrow && row.IsThreadHead && row.IsExpanded) { owner.ToggleThread(row); return; }
                // The built-in Delete and Backspace keys stay (Windows hard-codes Delete in the list too); a
                // customised Mail Delete shortcut without Command or Control (the menu bar owns those) also deletes.
                if (character is (char)127 or (char)NSFunctionKey.Delete || owner.IsCustomDeleteShortcut(theEvent))
                {
                    owner.Execute(Wino.Mail.MacOS.Infrastructure.ShellCommand.Delete, null);
                    return;
                }
            }
            base.KeyDown(theEvent);
        }

        private const ushort EscapeKeyCode = 53;

        public override NSMenu? MenuForEvent(NSEvent theEvent)
        {
            var point = ConvertPointFromView(theEvent.LocationInWindow, null);
            return GetRow(point) is var row && row >= 0 && owner.RowAt(row) is { } listRow && owner.OffersContextMenu(listRow) ? base.MenuForEvent(theEvent) : null;
        }
    }
}
