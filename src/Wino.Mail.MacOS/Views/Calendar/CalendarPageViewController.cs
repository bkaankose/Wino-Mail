using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using CoreGraphics;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Calendar;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;
using Wino.Core.Domain.Presentation;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.Calendar.Messages;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// Calendar mode content (Windows CalendarPage): the title bar content row (previous/next, range
/// text, Today and the type selector) above the period surface in a 7pt Wino zone (the year view takes the
/// surface's place while Year is selected), plus the
/// 320pt event details zone on the right that hosts <see cref="EventDetailsPageViewController"/>.
/// The event composer, also routed to the rendering frame, opens as a sheet.
/// </summary>
public sealed partial class CalendarPageViewController : WinoViewController<CalendarPageViewModel>, IRenderingFrameHost
{
    private const double DetailsWidth = 320;
    private readonly AppKitNavigationService _navigation;
    private readonly CalendarAppShellViewModel _shell;
    private readonly IContextMenuItemService _contextMenus;
    private readonly INotificationBuilder _notifications;
    private readonly IDateContextProvider _dateContext;
    private readonly IMailDialogService _dialogs;
    private readonly SemaphoreSlim _paneGate = new(1, 1);
    // Every display type change and Today navigate to a new page and toolbar, so the week view last shown outlives
    // them here. Today on a weekend shows Week without changing the saved Work Week choice.
    private static CalendarDisplayType? _lastShownWeekType;
    private CalendarToolbarView _toolbar = null!;
    private WinoZoneView _zone = null!;
    private WinoCalendarSurfaceView _surface = null!;
    private WinoCalendarYearView _yearView = null!;
    private bool _showsYear;
    private CalendarReadinessView _readiness = null!;
    private WinoZoneView _detailsZone = null!;
    private NSView _detailsContent = null!;
    private NSLayoutConstraint _detailsWidth = null!;
    private NSViewController? _detailsChild;
    private CalendarEventComposePageViewController? _composer;
    private NSWindow? _composerSheet;
    private QuickEventPopover? _quickEvent;
    private CalendarItemViewModel? _selected;
    private bool _released;

    public CalendarPageViewController(CalendarPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger,
        AppKitNavigationService navigation, CalendarAppShellViewModel shell, IContextMenuItemService contextMenus, IDateContextProvider dateContext,
        IMailDialogService dialogs, INotificationBuilder notifications)
        : base(viewModel, dispatcher, logger)
    {
        _notifications = notifications;
        _dialogs = dialogs;
        _navigation = navigation;
        _shell = shell;
        _contextMenus = contextMenus;
        _dateContext = dateContext;
    }

    public override void LoadView()
    {
        var root = new WinoSurfaceView { Fill = null, AccessibilityElement = false };

        _toolbar = new CalendarToolbarView();
        // The arrows glide the rail by a period; it asks for the period once it settles (Windows CalendarPage).
        _toolbar.PreviousRequested += (_, _) => NavigatePeriods(-1);
        _toolbar.NextRequested += (_, _) => NavigatePeriods(1);
        _toolbar.TodayRequested += (_, _) => RequestToday();
        _toolbar.DisplayTypeRequested += (_, type) => ViewModel.StatePersistanceService.CalendarDisplayType = type;
        _toolbar.WeekViewTypeRequested += (_, type) => ViewModel.WeekViewType = type;

        _zone = new WinoZoneView { FloatingRadius = 7 };
        _surface = new WinoCalendarSurfaceView
        {
            TileFactory = (item, date) => CalendarTileMapper.Map(item, date, ViewModel.CurrentSettings),
            Today = () => _dateContext.GetToday(),
            CanDragItem = CalendarTileMapper.CanDrag
        };
        _surface.ItemDragRefused += SurfaceItemDragRefused;
        _surface.ItemMoveRequested += SurfaceItemMoveRequested;
        _surface.ItemResizeRequested += SurfaceItemResizeRequested;
        _surface.ItemClicked += SurfaceItemClicked;
        _surface.ItemDoubleClicked += SurfaceItemDoubleClicked;
        _surface.MonthDayDoubleClicked += SurfaceMonthDayDoubleClicked;
        _surface.ItemRightClicked += SurfaceItemRightClicked;
        _surface.EmptyAreaContextRequested += SurfaceEmptyAreaContextRequested;
        _surface.SlotClicked += SurfaceSlotClicked;
        _surface.PeriodSettled += SurfacePeriodSettled;
        _surface.ViewportPeriodChanged += SurfaceViewportPeriodChanged;
        _surface.TodayRequested += (_, _) => RequestToday();
        WinoLayout.Fill(_surface, _zone.ContentView);
        _yearView = new WinoCalendarYearView { Hidden = true };
        _yearView.DateInvoked += YearDateInvoked;
        _yearView.MonthInvoked += YearMonthInvoked;
        WinoLayout.Fill(_yearView, _zone.ContentView);
        _readiness = new CalendarReadinessView { Hidden = true };
        WinoLayout.Fill(_readiness, _zone.ContentView);

        _detailsZone = new WinoZoneView { Hidden = true, FloatingRadius = 7 };
        _detailsContent = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_detailsContent, _detailsZone.ContentView);
        _detailsWidth = _detailsZone.WidthAnchor.ConstraintEqualTo((nfloat)DetailsWidth);
        _detailsWidth.Active = true;

        var dueStrip = BuildDueTasksStrip();
        root.AddSubview(_toolbar);
        root.AddSubview(dueStrip);
        root.AddSubview(_zone);
        root.AddSubview(_detailsZone);
        var zoneTrailing = WinoZoneInsets.Track(_zone.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor), -7);
        zoneTrailing.Priority = 700;
        NSLayoutConstraint.ActivateConstraints(
        [
            _toolbar.TopAnchor.ConstraintEqualTo(root.TopAnchor),
            _toolbar.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            _toolbar.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            // The gap between the date row and the calendar surface.
            _zone.TopAnchor.ConstraintEqualTo(dueStrip.BottomAnchor, 12),
            dueStrip.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor, 4),
            dueStrip.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor, -7),
            _dueStripTop,
            WinoZoneInsets.Track(_zone.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor), 4),
            WinoZoneInsets.Track(_zone.BottomAnchor.ConstraintEqualTo(root.BottomAnchor), -7),
            zoneTrailing,
            _detailsZone.TopAnchor.ConstraintEqualTo(_zone.TopAnchor),
            _detailsZone.BottomAnchor.ConstraintEqualTo(_zone.BottomAnchor),
            WinoZoneInsets.Track(_detailsZone.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor), -7)
        ]);
        _detailsLeading = WinoZoneInsets.Track(_detailsZone.LeadingAnchor.ConstraintEqualTo(_zone.TrailingAnchor), 7);
        View = root;
    }

    private NSLayoutConstraint _detailsLeading = null!;
    private bool _detailsOverlay;

    /// <summary>Below this page width the details zone floats over the grid instead of squeezing its columns.</summary>
    private const double DetailsOverlayBelowWidth = DetailsWidth + 560;

    private static readonly NSShadow DetailsOverlayShadow = new()
    {
        ShadowBlurRadius = 14,
        ShadowOffset = new CGSize(-2, -2),
        ShadowColor = NSColor.Black.ColorWithAlphaComponent(0.22f)
    };

    public override void ViewDidLayout()
    {
        base.ViewDidLayout();
        UpdateDetailsPlacement();
    }

    private void UpdateDetailsPlacement()
    {
        bool show = !_detailsZone.Hidden;
        bool overlay = show && View.Bounds.Width > 0 && View.Bounds.Width < DetailsOverlayBelowWidth;
        if (_detailsLeading.Active != (show && !overlay)) _detailsLeading.Active = show && !overlay;
        if (overlay == _detailsOverlay) return;
        _detailsOverlay = overlay;
        // A flat zone's fill lets the window material through, so the floating pane needs an opaque one.
        _detailsZone.Fill = overlay ? NSColor.WindowBackground : WinoStyle.ZoneFill;
        _detailsZone.FlatShadow = overlay ? DetailsOverlayShadow : null;
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        _navigation.AttachRenderingHost(this);
        ViewModel.OnNavigatedTo(mode, parameter!);
        BindAll();
        RegisterCalendarListChanges();

        // Windows CalendarPage.OnNavigatedTo: resolve the anchor date from the navigation args and load (shared rule).
        WeakReferenceMessenger.Default.Send(CalendarPageActivation.CreateLoadMessage(parameter,
            ViewModel.StatePersistanceService.CalendarDisplayType, _dateContext.GetToday()));

#if DEBUG
        RegisterDebugCommands();
        RegisterSearchDebugCommands();
        // Until the shell switches modes, "page CalendarPage" in the debug bridge lands here without
        // the calendar shell having loaded account calendars; run its activation like Windows does.
        if (parameter is null && !_shell.AccountCalendarStateService.GroupedAccountCalendars.Any())
        {
            ViewModel.StatePersistanceService.ApplicationMode = WinoApplicationMode.Calendar;
            _shell.Dispatcher ??= Dispatcher;
            _shell.AccountCalendarStateService.Dispatcher ??= Dispatcher;
            _shell.OnNavigatedTo(NavigationMode.New, new ShellModeActivationContext { IsInitialActivation = true });
        }
#endif
        return Task.CompletedTask;
    }

    private void BindAll()
    {
        BindDueTasks();
        BindPrint();
        _toolbar.WeekViewType = _lastShownWeekType ?? ViewModel.WeekViewType;
        Bind(nameof(ViewModel.VisibleDateRangeText), vm => vm.VisibleDateRangeText, text => _toolbar.RangeText = text);
        Bind(nameof(ViewModel.VisibleWeekNumberText), vm => vm.VisibleWeekNumberText, text => _toolbar.WeekNumberText = text);
        Bind(nameof(ViewModel.CurrentVisibleRange), vm => vm.CurrentVisibleRange, ApplyVisibleRange);
        Bind(nameof(ViewModel.CurrentSettings), vm => vm.CurrentSettings, settings => { _surface.Settings = settings; ApplyYear(); });
        Bind(nameof(ViewModel.CalendarItems), vm => vm.CalendarItems, items => _surface.Items = items);
        Bind(nameof(ViewModel.IsCalendarEnabled), vm => vm.IsCalendarEnabled, enabled => _surface.AlphaValue = enabled ? 1 : (nfloat)0.6);
        Bind(nameof(ViewModel.DisplayDetailsCalendarItemViewModel), vm => vm.DisplayDetailsCalendarItemViewModel, DetailsItemChanged);
        // The quick event's range stays highlighted while its popover is open (Windows SelectedDateTime/SelectedEndDateTime).
        Bind(nameof(ViewModel.QuickEventSelectionEnd), vm => vm.QuickEventSelectionEnd, _ => ApplySelectionRange());
        Bind(nameof(ViewModel.SelectedStartTimeString), vm => vm.SelectedStartTimeString, _ => ApplySelectionRange());
        Bindings.Own(new PropertyBinding<IStatePersistanceService, CalendarDisplayType>(ViewModel.StatePersistanceService,
            nameof(IStatePersistanceService.CalendarDisplayType), state => state.CalendarDisplayType, ApplyDisplayType, Dispatcher, ReportError));
        Bindings.Own(new PropertyBinding<ModeReadinessViewModel, bool>(ViewModel.Readiness, nameof(ModeReadinessViewModel.IsBlocked),
            readiness => readiness.IsBlocked, _ => ApplyReadiness(), Dispatcher, ReportError));
        Bindings.Own(new PropertyBinding<ModeReadinessViewModel, string>(ViewModel.Readiness, nameof(ModeReadinessViewModel.Message),
            readiness => readiness.Message, _ => ApplyReadiness(), Dispatcher, ReportError));
    }

    private void ApplyDisplayType(CalendarDisplayType type)
    {
        if (type is CalendarDisplayType.Week or CalendarDisplayType.WorkWeek) _lastShownWeekType = type;
        _toolbar.SelectedType = type;
    }

    private void ApplySelectionRange()
    {
        CalendarSelectionRange? range = null;
        bool month = ViewModel.CurrentVisibleRange?.DisplayType == CalendarDisplayType.Month;
        if (ViewModel.SelectedQuickEventDate is { } date && ViewModel.QuickEventSelectionEnd is { } end && (month || !ViewModel.IsAllDay))
        {
            var start = ViewModel.IsAllDay ? date.Date
                : ViewModel.CurrentSettings?.GetTimeSpan(ViewModel.SelectedStartTimeString) is TimeSpan time ? date.Date.Add(time) : date;
            if (end > start) range = new CalendarSelectionRange(start, end);
        }
        _surface.SelectionRange = range;
    }

    private void Bind<TValue>(string property, Func<CalendarPageViewModel, TValue> read, Action<TValue> apply)
        => Bindings.Own(new PropertyBinding<CalendarPageViewModel, TValue>(ViewModel, property, read, apply, Dispatcher, ReportError));

    private void ApplyReadiness()
    {
        var readiness = ViewModel.Readiness;
        _readiness.Hidden = !readiness.IsBlocked;
        _surface.Hidden = readiness.IsBlocked || _showsYear;
        _yearView.Hidden = readiness.IsBlocked || !_showsYear;
        if (readiness.IsBlocked) _readiness.Update(readiness.Title, readiness.Message, readiness.IsProgressVisible);
    }

    /// <summary>
    /// The surface ignores a Year range; the year view shows it instead. Leaving the year view rebuilds the rail on the
    /// new period, so it does not glide from the period it kept while hidden.
    /// </summary>
    private void ApplyVisibleRange(VisibleDateRange? range)
    {
        bool year = range?.DisplayType == CalendarDisplayType.Year;
        if (year != _showsYear)
        {
            if (year) CloseQuickEvent();
            else _surface.VisibleRange = null;
            _showsYear = year;
            ApplyReadiness();
        }
        _surface.VisibleRange = range;
        ApplyYear();
    }

    private void ApplyYear()
    {
        if (ViewModel.CurrentVisibleRange is not { DisplayType: CalendarDisplayType.Year } range || ViewModel.CurrentSettings is not { } settings) return;
        _yearView.Update(range.StartDate.Year, settings.FirstDayOfWeek, settings.CultureInfo, _dateContext.GetToday());
    }

    private void YearDateInvoked(object? sender, DateOnly date)
    {
        CloseQuickEvent();
        _shell.OpenDayView(date);
    }

    private void YearMonthInvoked(object? sender, DateOnly firstOfMonth)
    {
        CloseQuickEvent();
        _shell.OpenMonthView(firstOfMonth);
    }

    private void DetailsItemChanged(CalendarItemViewModel? item)
    {
        if (!ReferenceEquals(_selected, item))
        {
            if (_selected is not null) _selected.IsSelected = false;
            _selected = item;
            if (item is not null) item.IsSelected = true;
            _surface.RefreshTiles();
        }
        if (item is null) Observe(ClearAsync());
        else ViewModel.NavigateEventDetailsCommand.Execute(null);
    }

    // ------------------------------------------------------------ rail navigation

    /// <summary>Glides the rail by whole periods; the year view and a surface that shows no period yet step through the shell.</summary>
    private void NavigatePeriods(int direction)
    {
        if (!_showsYear && _surface.NavigatePeriods(direction)) return;
        var command = direction < 0 ? _shell.PreviousDateRangeCommand : _shell.NextDateRangeCommand;
        if (command.CanExecute(null)) command.Execute(null);
    }

    /// <summary>Today (toolbar or Home): the view model publishes today's period and the rail glides there.</summary>
    private void RequestToday()
    {
        if (_shell.TodayClickedCommand.CanExecute(null)) _shell.TodayClickedCommand.Execute(null);
    }

    /// <summary>
    /// The rail settled on a period the view model has not loaded; the view model answers through
    /// CurrentVisibleRange, which confirms the position without moving the rail again.
    /// </summary>
    private void SurfacePeriodSettled(object? sender, CalendarPeriodEventArgs args)
    {
        CloseQuickEvent();
        WeakReferenceMessenger.Default.Send(new LoadCalendarMessage(new CalendarDisplayRequest(args.DisplayType, args.AnchorDate)));
    }

    /// <summary>While the rail moves the title names the period nearest to the viewport; the view model writes the same text once it loads.</summary>
    private void SurfaceViewportPeriodChanged(object? sender, CalendarPeriodEventArgs args)
    {
        _toolbar.RangeText = ViewModel.FormatRangeText(args.DisplayType, args.AnchorDate);
        _toolbar.WeekNumberText = ViewModel.FormatWeekNumberText(args.DisplayType, args.AnchorDate);
    }

    // ------------------------------------------------------------ surface interaction

    private void SurfaceItemClicked(object? sender, CalendarItemClickedEventArgs args)
    {
        CloseQuickEvent();
        if (args.Item is CalendarItemViewModel item) WeakReferenceMessenger.Default.Send(new CalendarItemTappedMessage(item));
    }

    private void SurfaceMonthDayDoubleClicked(object? sender, DateTime day)
    {
        CloseQuickEvent();
        _shell.OpenDayView(DateOnly.FromDateTime(day));
    }

    private void SurfaceItemDoubleClicked(object? sender, CalendarItemClickedEventArgs args)
    {
        CloseQuickEvent();
        if (args.Item is CalendarItemViewModel item) WeakReferenceMessenger.Default.Send(new CalendarItemDoubleTappedMessage(item));
    }

    private void SurfaceItemRightClicked(object? sender, CalendarItemClickedEventArgs args)
    {
        CloseQuickEvent();
        if (args.Item is not CalendarItemViewModel item) return;
        WeakReferenceMessenger.Default.Send(new CalendarItemRightTappedMessage(item));
        var menu = new NSMenu { AutoEnablesItems = false };
        foreach (var entry in _contextMenus.GetCalendarItemContextMenuItems(item.CalendarItem)) menu.AddItem(MenuItem(entry, item));
        EventDetailsWindow.AppendMenuItem(menu, item);
#if DEBUG
        // Windows CalendarItemControl: shows the real reminder notification for this event.
        menu.AddItem(NSMenuItem.SeparatorItem);
        var calendarItem = item.CalendarItem;
        menu.AddItem(new NSMenuItem(Wino.Core.Domain.Translator.Buttons_TestNotification, (_, _) => Observe(_notifications.CreateTestCalendarReminderNotificationAsync(calendarItem)))
        {
            Image = WinoIcons.Image(WinoIconGlyph.Reminder, 14)
        });
#endif
        if (args.NativeEvent is { } native) NSMenu.PopUpContextMenu(menu, native, args.View);
    }

    private static NSMenuItem MenuItem(CalendarContextMenuItem entry, CalendarItemViewModel item)
    {
        var menuItem = new NSMenuItem(CalendarContextMenuLabels.Label(entry.Action)) { Enabled = CalendarContextMenuLabels.IsEnabled(entry, item) };
        var glyph = CalendarContextMenuLabels.Glyph(entry.Action);
        if (glyph != WinoIconGlyph.None) menuItem.Image = WinoIcons.Image(glyph, 14);
        if (entry.HasChildren)
        {
            var submenu = new NSMenu { AutoEnablesItems = false };
            foreach (var child in entry.Children) submenu.AddItem(MenuItem(child, item));
            menuItem.Submenu = submenu;
        }
        else
        {
            var action = entry.Action;
            if (action.ShowAs is { } showAs && item.CalendarItem.ShowAs == showAs) menuItem.State = NSCellStateValue.On;
            menuItem.Activated += (_, _) => WeakReferenceMessenger.Default.Send(new CalendarItemContextActionRequestedMessage(item, action));
        }
        return menuItem;
    }

    // ------------------------------------------------------------ drag to move / resize

    /// <summary>Windows refuses the drag of a locked or read-only event; the Mac also says why.</summary>
    private void SurfaceItemDragRefused(object? sender, CalendarItemClickedEventArgs args)
    {
        CloseQuickEvent();
        switch (CalendarTileMapper.DragRefusal(args.Item))
        {
            case CalendarDragRefusal.ReadOnlyCalendar:
                _dialogs.ShowReadOnlyCalendarMessage();
                break;
            case CalendarDragRefusal.NotAllowed:
                _dialogs.InfoBarMessage(Wino.Core.Domain.Translator.CalendarDragDropMoveNotAllowedTitle,
                    Wino.Core.Domain.Translator.CalendarDragDropMoveNotAllowedMessage, InfoBarMessageType.Warning);
                break;
        }
    }

    private void SurfaceItemMoveRequested(object? sender, CalendarItemMoveRequestedEventArgs args)
    {
        CloseQuickEvent();
        if (args.Item is CalendarItemViewModel item) Observe(ChangeTimesAsync(ViewModel.MoveCalendarItemAsync(item, args.Start)));
    }

    private void SurfaceItemResizeRequested(object? sender, CalendarItemResizeRequestedEventArgs args)
    {
        CloseQuickEvent();
        if (args.Item is CalendarItemViewModel item) Observe(ChangeTimesAsync(ViewModel.ResizeCalendarItemAsync(item, args.End)));
    }

    /// <summary>The ViewModel changes the item in place; lay the tiles out again once it has.</summary>
    private async Task ChangeTimesAsync(Task change)
    {
        try { await change; }
        finally
        {
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                if (_released) return;
                _surface.ReloadLayout();
                _surface.RefreshTiles();
            });
        }
    }

    private void SurfaceSlotClicked(object? sender, CalendarSlotClickedEventArgs args)
    {
        if (ViewModel.DisplayDetailsCalendarItemViewModel is not null)
        {
            ViewModel.DisplayDetailsCalendarItemViewModel = null;
            return;
        }
        if (!ViewModel.CanBeginQuickEvent) return;
        bool isAllDay = ViewModel.CurrentVisibleRange?.DisplayType == CalendarDisplayType.Month;
        _quickEvent?.Dismiss();
        _quickEvent = null;
        ViewModel.BeginQuickEvent(args.Start, args.End, isAllDay);
        _quickEvent = new QuickEventPopover(ViewModel, Dispatcher, ReportError);
        _quickEvent.Closed += (sender, _) => { if (ReferenceEquals(_quickEvent, sender)) _quickEvent = null; };
        var edge = isAllDay ? NSRectEdge.MaxYEdge : NSRectEdge.MaxXEdge;
        if (!isAllDay && args.Anchor.GetMaxX() + 340 > _surface.Bounds.Width) edge = NSRectEdge.MinXEdge;
        _quickEvent.Present(args.Anchor, _surface, edge);
    }

    private void CloseQuickEvent()
    {
        if (_quickEvent is null) return;
        _quickEvent.Dismiss();
        _quickEvent = null;
        ViewModel.SelectedQuickEventDate = null;
    }

    // ------------------------------------------------------------ rendering frame host

    public async Task ShowAsync(NSViewController controller, object? parameter)
    {
        await _paneGate.WaitAsync();
        try
        {
            if (_released) { await Dispatcher.ExecuteOnUIThread(controller.Dispose); return; }
            if (controller is CalendarEventComposePageViewController composer)
            {
                await ReplaceComposerAsync(composer);
                if (!_released) await composer.ActivateAsync(NavigationMode.New, parameter);
                return;
            }
            await ReplaceDetailsAsync(controller);
            if (controller is IWinoViewController next) await next.ActivateAsync(NavigationMode.New, parameter);
        }
        finally { _paneGate.Release(); }
    }

    public async Task ClearAsync()
    {
        await _paneGate.WaitAsync();
        try { await ReplaceDetailsAsync(null); }
        finally { _paneGate.Release(); }
    }

    private async Task ReplaceDetailsAsync(NSViewController? next)
    {
        var previous = _detailsChild;
        if (previous is IWinoViewController old)
        {
            try { await old.ReleaseAsync(); }
            catch (Exception exception) { ReportError(exception); }
        }
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (previous is not null)
            {
                previous.View.RemoveFromSuperview();
                previous.RemoveFromParentViewController();
                previous.Dispose();
            }
            _detailsChild = next;
            bool show = next is not null && !_released;
            _detailsZone.Hidden = !show;
            UpdateDetailsPlacement();
            if (next is null) return;
            AddChildViewController(next);
            WinoLayout.Fill(next.View, _detailsContent);
        });
    }

    private async Task ReplaceComposerAsync(CalendarEventComposePageViewController? next)
    {
        var previous = _composer;
        var sheet = _composerSheet;
        _composer = null; _composerSheet = null;
        if (previous is not null)
        {
            try { await previous.ReleaseAsync(); }
            catch (Exception exception) { ReportError(exception); }
        }
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (sheet is not null)
            {
                View.Window?.EndSheet(sheet);
                sheet.OrderOut(null);
            }
            previous?.Dispose();
            if (next is null || View.Window is not { } window) { next?.Dispose(); return; }
            _composer = next;
            _composerSheet = next.CreateSheetWindow(window.ContentLayoutRect.Size);
            next.CloseRequested += ComposerCloseRequested;
            window.BeginSheet(_composerSheet, _ => { });
        });
    }

    private void ComposerCloseRequested(object? sender, EventArgs args) => Observe(CloseComposerAsync());

    private async Task CloseComposerAsync()
    {
        await _paneGate.WaitAsync();
        try { await ReplaceComposerAsync(null); }
        finally { _paneGate.Release(); }
    }

#if DEBUG
    private string DebugDrag(string[] args, bool resize)
    {
        if (args.Length < 2) return resize ? "usage: cal-resize N MINUTES [commit]" : "usage: cal-move N MINUTES [DAYS] [commit]";
        var visible = VisibleItems();
        int index = int.Parse(args[0]);
        if (index < 0 || index >= visible.Count) return $"only {visible.Count} visible items";
        var item = visible[index];
        double minutes = double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
        int days = !resize && args.Length > 2 && int.TryParse(args[2], out var parsed) ? parsed : 0;
        bool commit = args.Any(arg => arg.Equals("commit", StringComparison.OrdinalIgnoreCase));
        string before = $"{item.StartDate:g}–{item.EndDate:t}";
        if (!_surface.PreviewDrag(item, days, minutes, resize)) return "no tile on screen for " + item.Title;
        if (!_surface.IsDraggingItem) return $"refused '{item.Title}' ({CalendarTileMapper.DragRefusal(item)})";
        var target = _surface.CurrentDragTarget;
        if (commit) _surface.FinishPreviewDrag(true);
        return $"'{item.Title}' {before} -> {target?.Start:g}–{target?.End:t}{(commit ? " committed" : " (preview)")}";
    }

    private List<CalendarItemViewModel> VisibleItems()
        => ViewModel.CalendarItems.Where(item => ViewModel.CurrentVisibleRange?.Contains(item.StartDate) == true).OrderBy(item => item.StartDate).ToList();

    /// <summary>
    /// Debug bridge commands: calprev, calnext, caltoday, caltype Day|Week|WorkWeek|Month|Year, calselect [N], calnew, calslot,
    /// cal-readonly-info (read-only calendars, visible read-only items, quick event and details state), cal-details N.
    /// </summary>
    private void RegisterDebugCommands()
    {
        MacDebugBridge.Register("calprev", _ => { NavigatePeriods(-1); return Task.FromResult("ok"); });
        MacDebugBridge.Register("calnext", _ => { NavigatePeriods(1); return Task.FromResult("ok"); });
        // "calrail" reports the rail; "calrail POSITION" parks it mid-motion (fractional unit index); "calrail settle" snaps it.
        MacDebugBridge.Register("calrail", args =>
        {
            if (args.Length > 0 && args[0].Equals("settle", StringComparison.OrdinalIgnoreCase)) _surface.DebugSettleRail();
            else if (args.Length > 0 && args[0].Length > 1 && (args[0][0] is '+' or '-'))
                // "calrail +0.4" moves relative to the current position (absolute positions are day numbers, never negative).
                _surface.DebugSetRailPosition(_surface.DebugRailPosition + double.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture));
            else if (args.Length > 0) _surface.DebugSetRailPosition(double.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture));
            return Task.FromResult($"{_surface.DescribeRail()} title='{_toolbar.RangeText}' week='{_toolbar.WeekNumberText}' vmRange={ViewModel.CurrentVisibleRange?.StartDate}..{ViewModel.CurrentVisibleRange?.EndDate}");
        });
        MacDebugBridge.Register("caltoday", _ => { _shell.TodayClickedCommand.Execute(null); return Task.FromResult("ok"); });
        MacDebugBridge.Register("caltype", args => { ViewModel.StatePersistanceService.CalendarDisplayType = Enum.Parse<CalendarDisplayType>(args[0], true); return Task.FromResult("ok"); });
        MacDebugBridge.Register("calselect", args =>
        {
            int index = args.Length > 0 ? int.Parse(args[0]) : 0;
            var visible = ViewModel.CalendarItems.Where(item => ViewModel.CurrentVisibleRange?.Contains(item.StartDate) == true).OrderBy(item => item.StartDate).ToList();
            if (index < 0 || index >= visible.Count) return Task.FromResult($"only {visible.Count} visible items");
            WeakReferenceMessenger.Default.Send(new CalendarItemTappedMessage(visible[index]));
            return Task.FromResult("selected " + visible[index].Title);
        });
        MacDebugBridge.Register("calinfo", _ => Task.FromResult(
            $"range={ViewModel.CurrentVisibleRange?.StartDate}..{ViewModel.CurrentVisibleRange?.EndDate} items={ViewModel.CalendarItems.Count} " +
            $"active={_shell.AccountCalendarStateService.ActiveCalendars.Count()} groups={_shell.AccountCalendarStateService.GroupedAccountCalendars.Count} " +
            $"all={_shell.AccountCalendarStateService.AllCalendars.Count()} ready={ViewModel.Readiness.IsReady} surfaceItems={_surface.Items.Count} details={_detailsChild?.GetType().Name}"));
        MacDebugBridge.Register("calnew", args =>
        {
            // The shell's NewEvent needs the calendar picker dialog; open the composer directly for a visual check.
            // "calnew ACCOUNT" picks the first active calendar of the account whose address contains ACCOUNT.
            var start = (ViewModel.CurrentVisibleRange?.Dates.FirstOrDefault() ?? _dateContext.GetToday()).ToDateTime(new TimeOnly(10, 0));
            var calendar = _shell.AccountCalendarStateService.ActiveCalendars.FirstOrDefault(item => args.Length == 0
                || (item.MailAccount?.Address?.Contains(args[0], StringComparison.OrdinalIgnoreCase) ?? false));
            _navigation.Navigate(WinoPage.CalendarEventComposePage, new CalendarEventComposeNavigationArgs
            {
                SelectedCalendarId = calendar?.Id, StartDate = start, EndDate = start.AddMinutes(30), Title = "Design sync · macOS shell", Location = "Microsoft Teams"
            });
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("cal-readonly-info", _ =>
        {
            var calendars = _shell.AccountCalendarStateService.AllCalendars.Where(calendar => calendar.IsReadOnly).Select(calendar => $"{calendar.Name} ({calendar.Id})").ToList();
            var visible = VisibleItems();
            var readOnlyItems = visible.Select((item, index) => (item, index)).Where(pair => CalendarTileMapper.IsReadOnly(pair.item)).Select(pair => $"{pair.index}:{pair.item.Title}").ToList();
            var quick = ViewModel.SelectedQuickEventAccountCalendar;
            return Task.FromResult($"readOnlyCalendars=[{string.Join("; ", calendars)}] visibleReadOnlyItems=[{string.Join("; ", readOnlyItems)}] " +
                $"quickCalendar={quick?.Name} quickReadOnly={quick?.IsReadOnly} canSaveQuick={ViewModel.CanSaveQuickEvent} details={(_detailsChild as EventDetailsPageViewController)?.DescribeReadOnlyState()}");
        });
        MacDebugBridge.Register("cal-details", async args =>
        {
            // "cal-details N" opens the details of the Nth visible item and reports the read-only presentation.
            int index = args.Length > 0 ? int.Parse(args[0]) : 0;
            var visible = VisibleItems();
            if (index < 0 || index >= visible.Count) return $"only {visible.Count} visible items";
            WeakReferenceMessenger.Default.Send(new CalendarItemTappedMessage(visible[index]));
            for (int attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(100);
                if (_detailsChild is EventDetailsPageViewController details && ReferenceEquals(ViewModel.DisplayDetailsCalendarItemViewModel, visible[index]))
                    return details.DescribeReadOnlyState();
            }
            return "details did not open";
        });
        // "cal-move N MINUTES [DAYS] [commit]" drags the Nth visible item (ghost only, unless commit);
        // "cal-resize N MINUTES [commit]" drags its bottom edge; "cal-drag-off" removes a preview ghost.
        MacDebugBridge.Register("cal-move", args => Task.FromResult(DebugDrag(args, resize: false)));
        MacDebugBridge.Register("cal-resize", args => Task.FromResult(DebugDrag(args, resize: true)));
        MacDebugBridge.Register("cal-drag-off", _ => { _surface.FinishPreviewDrag(false); return Task.FromResult("ok"); });
        // "cal-details-showas N VALUE", "cal-details-reminder N MINUTES", "cal-attach-save N" act on the open details.
        MacDebugBridge.Register("cal-details-showas", args => _detailsChild is EventDetailsPageViewController details && args.Length > 0
            ? details.DebugChooseShowAsAsync(args[^1]) : Task.FromResult("open an event's details first (cal-details N)"));
#if DEBUG
        MacDebugBridge.Register("cal-reminder-add", _ => Task.FromResult(Wino.Mail.MacOS.Views.Dialogs.CalendarReminderEditorSheet.DebugAddRow()));
#endif
        MacDebugBridge.Register("cal-details-customize", _ => _detailsChild is EventDetailsPageViewController details
            ? details.DebugCustomizeRemindersAsync() : Task.FromResult("open an event's details first (cal-details N)"));
        MacDebugBridge.Register("cal-details-edit", args => _detailsChild is EventDetailsPageViewController details
            ? details.DebugEditAsync(args.Length > 0 && args[0] == "series") : Task.FromResult("open an event's details first (cal-details N)"));
        MacDebugBridge.Register("cal-details-followup", _ => _detailsChild is EventDetailsPageViewController details
            ? details.DebugFollowUpAsync() : Task.FromResult("open an event's details first (cal-details N)"));
        MacDebugBridge.Register("cal-details-reminder", args => _detailsChild is EventDetailsPageViewController details && args.Length > 0 && int.TryParse(args[^1], out var minutes)
            ? details.DebugToggleReminderAsync(minutes) : Task.FromResult("open an event's details first (cal-details N)"));
        MacDebugBridge.Register("cal-attach-save", args => Task.FromResult(_detailsChild is EventDetailsPageViewController details
            ? details.DebugSaveAttachment(args.Length > 0 ? int.Parse(args[0]) : 0) : "open an event's details first (cal-details N)"));
        // "calnew-notes HTML" opens the composer with imported notes (check with cal-notes).
        MacDebugBridge.Register("calnew-notes", args =>
        {
            var start = (ViewModel.CurrentVisibleRange?.Dates.FirstOrDefault() ?? _dateContext.GetToday()).ToDateTime(new TimeOnly(10, 0));
            var calendar = _shell.AccountCalendarStateService.ActiveCalendars.FirstOrDefault(item => !item.IsReadOnly);
            _navigation.Navigate(WinoPage.CalendarEventComposePage, new CalendarEventComposeNavigationArgs
            {
                SelectedCalendarId = calendar?.Id, StartDate = start, EndDate = start.AddMinutes(30), Title = "Notes check",
                NotesHtml = args.Length > 0 ? string.Join(' ', args) : "<div dir=\"ltr\"><b>Agenda</b>&nbsp;<a href=\"https://example.com\">link</a></div>\r\n"
            });
            return Task.FromResult("ok");
        });
        // "cal-range DAYINDEX HH:MM HH:MM [DAYINDEX2]" simulates a drag selection on the hour grid.
        MacDebugBridge.Register("cal-range", args =>
        {
            if (args.Length < 3) return Task.FromResult("usage: cal-range DAYINDEX HH:MM HH:MM [DAYINDEX2]");
            var dates = ViewModel.CurrentVisibleRange?.Dates ?? [];
            int first = int.Parse(args[0]);
            int last = args.Length > 3 ? int.Parse(args[3]) : first;
            if (first < 0 || last < 0 || first >= dates.Count || last >= dates.Count) return Task.FromResult($"only {dates.Count} visible days");
            var start = dates[first].ToDateTime(TimeOnly.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture));
            var end = dates[last].ToDateTime(TimeOnly.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
            bool month = ViewModel.CurrentVisibleRange?.DisplayType == CalendarDisplayType.Month;
            SurfaceSlotClicked(this, new CalendarSlotClickedEventArgs(start, new CGRect(WinoCalendarSurfaceView.HourColumnWidth, 200, 120, 26), month, end));
            return Task.FromResult($"quick={ViewModel.SelectedQuickEventDate:g} {ViewModel.SelectedStartTimeString}–{ViewModel.SelectedEndTimeString} end={ViewModel.QuickEventSelectionEnd:g} allDay={ViewModel.IsAllDay} highlight={_surface.SelectionRange?.Start:g}..{_surface.SelectionRange?.End:g}");
        });
        MacDebugBridge.Register("quick-type", args => Task.FromResult(_quickEvent?.DebugType(string.Join(' ', args)) ?? "no quick event"));
        MacDebugBridge.Register("quick-pills", args => Task.FromResult(_quickEvent?.DebugPills(args) ?? "no quick event"));
        MacDebugBridge.Register("quick-state", _ => Task.FromResult(_quickEvent?.DebugState() ?? "no quick event"));
        MacDebugBridge.Register("quick-close", _ => { CloseQuickEvent(); return Task.FromResult("ok"); });
        MacDebugBridge.Register("calslot", _ =>
        {
            var date = ViewModel.CurrentVisibleRange?.Dates.FirstOrDefault() ?? _dateContext.GetToday();
            SurfaceSlotClicked(this, new CalendarSlotClickedEventArgs(date.ToDateTime(new TimeOnly(10, 0)), new CGRect(WinoCalendarSurfaceView.HourColumnWidth, 200, 120, 26), false));
            return Task.FromResult("ok");
        });
        // cal-copy TITLE copies a loaded event as its "Copy" menu item does; cal-paste YYYY-MM-DDTHH:mm pastes it at that time
        // as the empty-area "Paste" item does.
        MacDebugBridge.Register("cal-copy", async args =>
        {
            var name = string.Join(' ', args);
            var item = ViewModel.CalendarItems.FirstOrDefault(candidate => candidate.Title.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (item is null) return $"no loaded event matches '{name}'";
            await ViewModel.CopyCalendarItemAsync(item);
            return ViewModel.HasCopiedCalendarItem ? "copied " + item.Title : "nothing copied";
        });
        MacDebugBridge.Register("cal-paste", async args =>
        {
            if (args.Length == 0 || !DateTime.TryParse(args[0], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var target))
                return "usage: cal-paste YYYY-MM-DDTHH:mm";
            if (!ViewModel.HasCopiedCalendarItem) return "nothing copied";
            await ViewModel.PasteCalendarItemAsync(target, true);
            return "pasted at " + target.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        });
    }
#endif

    // ------------------------------------------------------------ lifecycle

    protected override async Task DeactivateAsync()
    {
        _released = true;
        _navigation.DetachRenderingHost(this);
        CloseQuickEvent();
        await Dispatcher.ExecuteOnUIThread(ReleaseSearch);
        await _paneGate.WaitAsync();
        try
        {
            await ReplaceDetailsAsync(null);
            await ReplaceComposerAsync(null);
        }
        finally { _paneGate.Release(); }
        if (_selected is not null) { _selected.IsSelected = false; _selected = null; }
        ViewModel.OnNavigatedFrom(NavigationMode.New, null);
    }

    private async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { ReportError(exception); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _released = true;
            _navigation.DetachRenderingHost(this);
            CloseQuickEvent();
            ReleaseSearch();
            var child = _detailsChild; _detailsChild = null;
            if (child is not null) { child.View.RemoveFromSuperview(); child.RemoveFromParentViewController(); child.Dispose(); }
            if (_composerSheet is not null) { View.Window?.EndSheet(_composerSheet); _composerSheet.OrderOut(null); _composerSheet = null; }
            _composer?.Dispose(); _composer = null;
        }
        base.Dispose(disposing);
    }
}

/// <summary>Blocked state shown instead of the grid (Windows ModeReadinessPanel): title, message, progress.</summary>
internal sealed class CalendarReadinessView : NSView
{
    private readonly NSTextField _title;
    private readonly NSTextField _message;
    private readonly NSProgressIndicator _progress;

    public CalendarReadinessView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        var icon = new WinoIconView(WinoIconGlyph.Calendar, 40, WinoStyle.TertiaryText);
        _title = WinoStyle.Label(string.Empty, WinoStyle.Heading, WinoStyle.PrimaryText, 0);
        _title.Alignment = NSTextAlignment.Center;
        _message = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        _message.Alignment = NSTextAlignment.Center;
        _progress = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        var stack = WinoLayout.VStack(10, icon, _title, _message, _progress);
        stack.Alignment = NSLayoutAttribute.CenterX;
        AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints(
        [
            stack.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            stack.CenterYAnchor.ConstraintEqualTo(CenterYAnchor),
            stack.WidthAnchor.ConstraintLessThanOrEqualTo(420)
        ]);
    }

    public void Update(string title, string message, bool progress)
    {
        _title.StringValue = title ?? string.Empty;
        _message.StringValue = message ?? string.Empty;
        _progress.Hidden = !progress;
        if (progress) _progress.StartAnimation(null); else _progress.StopAnimation(null);
    }
}

/// <summary>Labels and glyphs for the shared calendar context menu actions (Windows CalendarItemCommandBarFlyout).</summary>
internal static class CalendarContextMenuLabels
{
    public static string Label(CalendarContextMenuAction action)
    {
        if (action.ActionType == CalendarContextMenuActionType.ShowAs && action.ShowAs is { } showAs)
            return ShowAsText(showAs);
        if (action.ActionType == CalendarContextMenuActionType.Respond && action.ResponseStatus is { } status)
            return status switch
            {
                CalendarItemStatus.Accepted => Wino.Core.Domain.Translator.CalendarEventResponse_Accept,
                CalendarItemStatus.Tentative => Wino.Core.Domain.Translator.CalendarEventResponse_Tentative,
                CalendarItemStatus.Cancelled => Wino.Core.Domain.Translator.CalendarEventResponse_Decline,
                _ => Wino.Core.Domain.Translator.CalendarEventResponse_Accept
            };
        if (action.TargetType.HasValue && action.ActionType is CalendarContextMenuActionType.Delete or CalendarContextMenuActionType.ShowAs or CalendarContextMenuActionType.Respond)
            return action.TargetType == CalendarEventTargetType.Single
                ? Wino.Core.Domain.Translator.CalendarContextMenu_ThisEventOnly
                : Wino.Core.Domain.Translator.CalendarContextMenu_AllEventsInSeries;
        return action.ActionType switch
        {
            CalendarContextMenuActionType.Open when action.TargetType == CalendarEventTargetType.Series => Wino.Core.Domain.Translator.CalendarItem_DetailsPopup_ViewSeriesButton,
            CalendarContextMenuActionType.Open => Wino.Core.Domain.Translator.Buttons_Open,
            CalendarContextMenuActionType.JoinOnline => Wino.Core.Domain.Translator.CalendarItem_DetailsPopup_JoinOnline,
            CalendarContextMenuActionType.Delete => Wino.Core.Domain.Translator.Buttons_Delete,
            CalendarContextMenuActionType.ShowAs => Wino.Core.Domain.Translator.CalendarEventDetails_ShowAs,
            CalendarContextMenuActionType.Respond => Wino.Core.Domain.Translator.CalendarContextMenu_Respond,
            CalendarContextMenuActionType.Copy => Wino.Core.Domain.Translator.Buttons_Copy,
            CalendarContextMenuActionType.CreateTask => Wino.Core.Domain.Translator.CalendarContextMenu_CreateTask,
            _ => Wino.Core.Domain.Translator.Buttons_Open
        };
    }

    public static bool IsEnabled(CalendarContextMenuItem entry, CalendarItemViewModel item)
        => CalendarEventDisplay.CanRunMenuEntry(entry.IsEnabled, item, item.IsBusy, entry.Action.ActionType);

    public static string ShowAsText(CalendarItemShowAs showAs) => showAs switch
    {
        CalendarItemShowAs.Free => Wino.Core.Domain.Translator.CalendarShowAs_Free,
        CalendarItemShowAs.Tentative => Wino.Core.Domain.Translator.CalendarShowAs_Tentative,
        CalendarItemShowAs.OutOfOffice => Wino.Core.Domain.Translator.CalendarShowAs_OutOfOffice,
        CalendarItemShowAs.WorkingElsewhere => Wino.Core.Domain.Translator.CalendarShowAs_WorkingElsewhere,
        _ => Wino.Core.Domain.Translator.CalendarShowAs_Busy
    };

    public static WinoIconGlyph Glyph(CalendarContextMenuAction action) => action.ActionType switch
    {
        CalendarContextMenuActionType.Open => action.TargetType == CalendarEventTargetType.Series ? WinoIconGlyph.EventEditSeries : WinoIconGlyph.Calendar,
        CalendarContextMenuActionType.JoinOnline => WinoIconGlyph.EventJoinOnline,
        CalendarContextMenuActionType.Copy => WinoIconGlyph.Copy,
            CalendarContextMenuActionType.CreateTask => WinoIconGlyph.TaskList,
        CalendarContextMenuActionType.Delete => action.TargetType is null ? WinoIconGlyph.Delete : WinoIconGlyph.None,
        CalendarContextMenuActionType.ShowAs => action.TargetType is null && action.ShowAs is null ? WinoIconGlyph.CalendarShowAs : WinoIconGlyph.None,
        CalendarContextMenuActionType.Respond => action.ResponseStatus switch
        {
            CalendarItemStatus.Accepted when action.TargetType is null => WinoIconGlyph.EventAccept,
            CalendarItemStatus.Tentative when action.TargetType is null => WinoIconGlyph.EventTentative,
            CalendarItemStatus.Cancelled when action.TargetType is null => WinoIconGlyph.EventDecline,
            null => WinoIconGlyph.EventRespond,
            _ => WinoIconGlyph.None
        },
        _ => WinoIconGlyph.None
    };
}
