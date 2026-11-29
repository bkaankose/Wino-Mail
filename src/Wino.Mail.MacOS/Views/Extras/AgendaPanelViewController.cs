using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Extras;

/// <summary>
/// The Agenda pane in Mail (Windows AgendaPanel) over the shared <see cref="AgendaPaneViewModel"/>: a 48pt header with
/// Open calendar and Close, a full-width New event button, then the next seven days or the loading, empty or error state.
/// The day list is one key view: the arrow keys move between rows (Right reaches a row's Join button), Return or Space
/// opens the event and Esc anywhere in the pane closes it. The shell hosts it like the Daily briefing panel.
/// </summary>
public sealed class AgendaPanelViewController : NSViewController
{
    public const double PanelWidth = 400;

    private static NSColor PanelFill => WinoStyle.Dynamic(WinoStyle.Hex(0xF6F6F7), WinoStyle.Hex(0x2B2B2E));

    private readonly AgendaPaneViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly IWinoLogger _logger;
    private readonly Action<bool> _close;
    private readonly List<AgendaRowView> _rows = [];

    private NSButton _openCalendar = null!;
    private NSButton _closeButton = null!;
    private NSButton _newEvent = null!;
    private NSStackView _list = null!;
    private NSScrollView _scroll = null!;
    private WinoStateView _loading = null!;
    private WinoStateView _empty = null!;
    private WinoStateView _error = null!;
    private NSButton _retry = null!;
    private AgendaRowView? _current;
    private bool _rebuildPending;
    private bool _isOpen;
    private bool _disposed;
    private bool _loaded;

    /// <param name="close">Closes the pane; true when focus should return to the toolbar button.</param>
    public AgendaPanelViewController(AgendaPaneViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger, Action<bool> close)
    {
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _logger = logger;
        _close = close;
        _viewModel.PropertyChanged += ViewModelPropertyChanged;
        _viewModel.Days.CollectionChanged += DaysChanged;
        _viewModel.CloseRequested += ViewModelCloseRequested;
    }

    public override void LoadView()
    {
        var root = new PanelRootView(this);
        WinoAccessibility.Label(root, Translator.AgendaPane_Title);
        var surface = new WinoSurfaceView
        {
            CornerRadius = WinoStyle.ZoneRadius,
            Corners = CACornerMask.MinXMinYCorner,
            Fill = PanelFill,
            Stroke = WinoStyle.ZoneStroke
        };
        WinoLayout.Fill(surface, root);

        var title = WinoStyle.Label(Translator.AgendaPane_Title, WinoStyle.BodyStrong);
        title.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        title.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        _openCalendar = IconButton(WinoIconGlyph.OpenInNewWindow, 14, Translator.Companion_OpenCalendar);
        _openCalendar.Activated += (_, _) => _viewModel.OpenCalendarCommand.Execute(null);
        _closeButton = IconButton(WinoIconGlyph.Dismiss, 13, Translator.AgendaPane_ClosePane);
        _closeButton.Activated += (_, _) => _close(true);
        var header = WinoLayout.HStack(8, title, _openCalendar, _closeButton);
        header.EdgeInsets = new NSEdgeInsets(0, 16, 0, 8);
        header.HeightAnchor.ConstraintEqualTo(48).Active = true;

        _newEvent = new NSButton
        {
            Title = Translator.AgendaPane_NewEvent,
            Image = WinoIcons.Image(WinoIconGlyph.Add, 14),
            ImagePosition = NSCellImagePosition.ImageLeading,
            ImageHugsTitle = true,
            BezelStyle = NSBezelStyle.Rounded,
            ControlSize = NSControlSize.Large,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(_newEvent, Translator.AgendaPane_NewEvent);
        _newEvent.Activated += (_, _) => _viewModel.NewEventCommand.Execute(null);
        var newEventRow = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_newEvent, newEventRow, 0, 16, 12, 16);

        var divider = new WinoSurfaceView { Fill = WinoStyle.ZoneStroke };
        divider.HeightAnchor.ConstraintEqualTo(1).Active = true;

        var content = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        _list = WinoLayout.VStack(16);
        _list.Alignment = NSLayoutAttribute.Leading;
        _list.EdgeInsets = new NSEdgeInsets(12, 8, 16, 8);
        var document = new FlippedView();
        document.AddSubview(_list);
        _scroll = new NSScrollView
        {
            DocumentView = document,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(_scroll, Translator.AgendaPane_Title);
        NSLayoutConstraint.ActivateConstraints(
        [
            _list.LeadingAnchor.ConstraintEqualTo(document.LeadingAnchor),
            _list.TrailingAnchor.ConstraintEqualTo(document.TrailingAnchor),
            _list.TopAnchor.ConstraintEqualTo(document.TopAnchor),
            document.WidthAnchor.ConstraintEqualTo(_scroll.ContentView.WidthAnchor),
            document.HeightAnchor.ConstraintGreaterThanOrEqualTo(_list.HeightAnchor)
        ]);
        WinoLayout.Fill(_scroll, content);

        _loading = new WinoStateView(WinoIconGlyph.Calendar, string.Empty, Translator.AgendaPane_Loading);
        _loading.Title.Hidden = true;
        _loading.UseSpinner().StartAnimation(null);
        _empty = new WinoStateView(WinoIconGlyph.Calendar, Translator.AgendaPane_EmptyTitle, Translator.AgendaPane_EmptyMessage);
        _error = new WinoStateView(WinoIconGlyph.AlertCircle, Translator.AgendaPane_ErrorTitle, string.Empty, WinoStyle.Critical);
        _retry = new NSButton { Title = Translator.Companion_Retry, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _retry.Activated += (_, _) => _viewModel.RetryCommand.Execute(null);
        _error.Add(_retry);
        foreach (var state in new[] { _loading, _empty, _error }) state.Place(content);

        var column = WinoLayout.VStack(0, header, newEventRow, divider, content);
        foreach (var row in new NSView[] { header, newEventRow, divider, content })
        {
            row.LeadingAnchor.ConstraintEqualTo(column.LeadingAnchor).Active = true;
            row.TrailingAnchor.ConstraintEqualTo(column.TrailingAnchor).Active = true;
        }
        content.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        WinoLayout.Fill(column, surface, 1, 1, 0, 0);
        View = root;
        _loaded = true;

        RebuildDays();
        RefreshState();
    }

    /// <summary>The shell showed the pane: load, follow changes and focus New event.</summary>
    public void Opened()
    {
        _ = View;
        _isOpen = true;
        _ = Observe(_viewModel.OpenAsync());
        NSApplication.SharedApplication.BeginInvokeOnMainThread(FocusFirst);
    }

    /// <summary>The shell hid the pane: stop following calendar changes and the clock.</summary>
    public void Closed()
    {
        _isOpen = false;
        _viewModel.Close();
    }

    /// <summary>True when the key focus is inside the pane.</summary>
    public bool ContainsFocus
        => _loaded && View.Window is { FirstResponder: NSView focused } && focused.IsDescendantOf(View);

    private void FocusFirst()
    {
        if (_disposed || !_isOpen || View.Window is not { } window) return;
        if (_newEvent.AcceptsFirstResponder() && window.MakeFirstResponder(_newEvent)) return;
        if ((_current ?? _rows.FirstOrDefault()) is { } row) window.MakeFirstResponder(row);
    }

    private static NSButton IconButton(WinoIconGlyph glyph, double size, string tooltip)
    {
        var button = new NSButton
        {
            Bordered = false,
            Image = WinoIcons.Image(glyph, size),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ToolTip = tooltip,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(button, tooltip);
        WinoLayout.Size(button, 34, 32);
        return button;
    }

    private async Task Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(AgendaPanelViewController)); }
    }

    private Task Ui(Action action) => _dispatcher.ExecuteOnUIThread(() => { if (!_disposed && _loaded) action(); });

    private void ViewModelCloseRequested(object? sender, EventArgs args) => _ = Ui(() => _close(false));

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args) => _ = Ui(() =>
    {
        RefreshState();
        var announced = args.PropertyName switch
        {
            nameof(AgendaPaneViewModel.IsLoading) when _viewModel.IsLoading => Translator.AgendaPane_Loading,
            nameof(AgendaPaneViewModel.IsEmpty) when _viewModel.IsEmpty => Translator.AgendaPane_EmptyTitle,
            nameof(AgendaPaneViewModel.HasLoadError) when _viewModel.HasLoadError => $"{Translator.AgendaPane_ErrorTitle}. {_viewModel.LoadError}",
            _ => null
        };
        if (announced is not null && _isOpen)
            NSAccessibility.PostNotification(View, new NSString("AXAnnouncementRequested"),
                NSDictionary.FromObjectAndKey(new NSString(announced), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
    });

    // Rebuild clears the collection and adds every day; one layout pass after the burst is enough.
    private void DaysChanged(object? sender, NotifyCollectionChangedEventArgs args) => _ = Ui(() =>
    {
        if (_rebuildPending) return;
        _rebuildPending = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _rebuildPending = false;
            if (!_disposed && _loaded) RebuildDays();
        });
    });

    private void RefreshState()
    {
        var vm = _viewModel;
        _loading.Hidden = !vm.IsLoading;
        _empty.Hidden = !(vm.IsEmpty && !vm.IsLoading && !vm.HasLoadError);
        _error.Hidden = !vm.HasLoadError;
        _error.Caption.StringValue = vm.LoadError;
        _error.Caption.Hidden = !vm.HasLoadError;
        _scroll.Hidden = !vm.ShowContent;
        UpdateKeyViewLoop();
    }

    private void RebuildDays()
    {
        var focusedIndex = _current is { } focused && View.Window?.FirstResponder == focused ? _rows.IndexOf(focused) : -1;
        var currentIndex = _current is null ? 0 : Math.Max(0, _rows.IndexOf(_current));

        foreach (var view in _list.ArrangedSubviews)
        {
            _list.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }
        _rows.Clear();
        _current = null;

        foreach (var day in _viewModel.Days)
        {
            var dayTitle = WinoStyle.Label(day.Title, WinoStyle.BodyStrong);
            dayTitle.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
            var dayDate = WinoStyle.Label(day.DateText, WinoStyle.Caption, WinoStyle.SecondaryText);
            var dayHeader = WinoLayout.HStack(8, dayTitle, dayDate);
            dayHeader.EdgeInsets = new NSEdgeInsets(0, 8, 2, 8);
            var dayStack = WinoLayout.VStack(2, dayHeader);
            dayStack.Alignment = NSLayoutAttribute.Leading;
            Stretch(dayHeader, dayStack);
            if (day.IsEmpty)
            {
                var nothing = WinoStyle.Label(Translator.AgendaPane_NothingToday, WinoStyle.Caption, WinoStyle.SecondaryText);
                var nothingRow = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
                WinoLayout.Fill(nothing, nothingRow, 0, 8, 0, 8);
                dayStack.AddArrangedSubview(nothingRow);
                Stretch(nothingRow, dayStack);
            }
            foreach (var item in day.Events)
            {
                var line = CreateEventLine(item);
                dayStack.AddArrangedSubview(line);
                Stretch(line, dayStack);
            }
            _list.AddArrangedSubview(dayStack);
            Stretch(dayStack, _list, 8);
        }

        if (_rows.Count > 0)
        {
            var row = _rows[Math.Min(currentIndex, _rows.Count - 1)];
            SetCurrent(row);
            if (focusedIndex >= 0) View.Window?.MakeFirstResponder(_rows[Math.Min(focusedIndex, _rows.Count - 1)]);
        }
        UpdateKeyViewLoop();
    }

    private static void Stretch(NSView child, NSStackView parent, double inset = 0)
    {
        child.LeadingAnchor.ConstraintEqualTo(parent.LeadingAnchor, (nfloat)inset).Active = true;
        child.TrailingAnchor.ConstraintEqualTo(parent.TrailingAnchor, (nfloat)(-inset)).Active = true;
    }

    private NSView CreateEventLine(AgendaPaneItem item)
    {
        var row = new AgendaRowView(this, item);
        _rows.Add(row);
        if (!item.IsOnline) return row;

        var join = new AgendaJoinButton(this, row)
        {
            Title = Translator.Companion_Join,
            BezelStyle = NSBezelStyle.Rounded,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(join, item.JoinAccessibleText);
        join.Activated += (_, _) => _viewModel.JoinEventCommand.Execute(item);
        join.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        join.SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Horizontal);
        row.Join = join;
        var line = WinoLayout.HStack(4, row, join);
        line.Alignment = NSLayoutAttribute.CenterY;
        row.TopAnchor.ConstraintEqualTo(line.TopAnchor).Active = true;
        row.BottomAnchor.ConstraintEqualTo(line.BottomAnchor).Active = true;
        return line;
    }

    private void Open(AgendaPaneItem item) => _viewModel.OpenEventCommand.Execute(item);

    private void SetCurrent(AgendaRowView row)
    {
        _current = row;
        UpdateKeyViewLoop();
    }

    /// <summary>
    /// Only the current row is a key view, so Tab enters the day list once and the arrow keys move inside it.
    /// The loop stays inside the pane; Esc leaves it.
    /// </summary>
    private void UpdateKeyViewLoop()
    {
        if (!_loaded) return;
        NSView afterNewEvent = _viewModel.ShowContent && _current is { } row ? row : _viewModel.HasLoadError ? _retry : _openCalendar;
        _newEvent.NextKeyView = afterNewEvent;
        if (afterNewEvent != _openCalendar) afterNewEvent.NextKeyView = _openCalendar;
        _openCalendar.NextKeyView = _closeButton;
        _closeButton.NextKeyView = _newEvent;
    }

    private void MoveFocus(AgendaRowView from, int delta)
    {
        var index = _rows.IndexOf(from);
        if (index < 0) return;
        var target = delta == int.MinValue ? 0 : delta == int.MaxValue ? _rows.Count - 1 : Math.Clamp(index + delta, 0, _rows.Count - 1);
        if (target == index) return;
        View.Window?.MakeFirstResponder(_rows[target]);
    }

    private void HandleEscape() => _close(true);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _viewModel.PropertyChanged -= ViewModelPropertyChanged;
            _viewModel.Days.CollectionChanged -= DaysChanged;
            _viewModel.CloseRequested -= ViewModelCloseRequested;
            _rows.Clear();
        }
        base.Dispose(disposing);
    }

    private sealed class FlippedView : NSView
    {
        public FlippedView() => TranslatesAutoresizingMaskIntoConstraints = false;
        public override bool IsFlipped => true;
    }

    /// <summary>Carries the shadow and closes the pane on Esc from any control inside it.</summary>
    private sealed class PanelRootView : NSView
    {
        private readonly WeakReference<AgendaPanelViewController> _owner;

        public PanelRootView(AgendaPanelViewController owner)
        {
            _owner = new WeakReference<AgendaPanelViewController>(owner);
            TranslatesAutoresizingMaskIntoConstraints = false;
            WantsLayer = true;
            Shadow = new NSShadow { ShadowBlurRadius = 24, ShadowOffset = new CGSize(-6, 0), ShadowColor = NSColor.Black.ColorWithAlphaComponent(0.18f) };
        }

        [Export("cancelOperation:")]
        public void CancelOperation(NSObject? sender)
        {
            if (_owner.TryGetTarget(out var owner)) owner.HandleEscape();
        }

        public override void KeyDown(NSEvent theEvent)
        {
            if (theEvent.KeyCode == 53 && _owner.TryGetTarget(out var owner)) { owner.HandleEscape(); return; }
            base.KeyDown(theEvent);
        }
    }

    /// <summary>The show-as bar: solid for busy, out of office and working elsewhere, dashed for tentative, a 1pt line for free.</summary>
    private sealed class ShowAsBarView : NSView
    {
        private readonly NSColor _color;
        private readonly AgendaPaneItem _item;

        public ShowAsBarView(AgendaPaneItem item)
        {
            _item = item;
            _color = WinoStyle.FromHexString(item.CalendarColorHex) ?? WinoStyle.Accent;
            TranslatesAutoresizingMaskIntoConstraints = false;
            WidthAnchor.ConstraintEqualTo(3).Active = true;
            HeightAnchor.ConstraintGreaterThanOrEqualTo(18).Active = true;
            AccessibilityElement = false;
        }

        public override bool IsFlipped => true;

        public override void DrawRect(CGRect dirtyRect)
        {
            var bounds = Bounds;
            var color = NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldIncreaseContrast ? NSColor.Text : _color;
            color.SetFill();
            if (_item.IsFree)
            {
                NSGraphics.RectFill(new CGRect(bounds.Width - 1, 0, 1, bounds.Height));
            }
            else if (_item.IsTentative)
            {
                for (nfloat y = 0; y < bounds.Height; y += 7)
                    NSGraphics.RectFill(new CGRect(0, y, bounds.Width, (nfloat)Math.Min(4, bounds.Height - y)));
            }
            else
            {
                NSBezierPath.FromRoundedRect(bounds, 1.5f, 1.5f).Fill();
            }
        }
    }

    /// <summary>One event: show-as bar, title (with the needs-response glyph), time, location and the lead text.</summary>
    private sealed class AgendaRowView : WinoPressableView
    {
        private readonly WeakReference<AgendaPanelViewController> _owner;
        private readonly AgendaPaneItem _item;
        private NSTrackingArea? _tracking;
        private bool _hover;

        public AgendaRowView(AgendaPanelViewController owner, AgendaPaneItem item)
        {
            _owner = new WeakReference<AgendaPanelViewController>(owner);
            _item = item;
            CornerRadius = 6;
            WinoAccessibility.Label(this, item.AccessibleText);
            ToolTip = item.Title;

            var title = WinoStyle.Label(item.Title, WinoStyle.Body);
            title.LineBreakMode = NSLineBreakMode.TruncatingTail;
            title.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            var titleLine = WinoLayout.HStack(4);
            if (item.NeedsResponse)
            {
                var glyph = new WinoIconView(WinoIconGlyph.QuestionCircle, 12, WinoStyle.SecondaryText) { ToolTip = Translator.CalendarItemStatus_NeedsResponse };
                titleLine.AddArrangedSubview(glyph);
            }
            titleLine.AddArrangedSubview(title);

            var time = WinoStyle.Label(item.TimeText, WinoStyle.Caption, WinoStyle.SecondaryText);
            time.LineBreakMode = NSLineBreakMode.TruncatingTail;
            time.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            var text = WinoLayout.VStack(1, titleLine, time);
            text.Alignment = NSLayoutAttribute.Leading;
            if (item.HasLocation)
            {
                var location = WinoStyle.Label(item.Location, WinoStyle.Caption, WinoStyle.TertiaryText);
                location.LineBreakMode = NSLineBreakMode.TruncatingTail;
                location.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
                text.AddArrangedSubview(location);
            }
            text.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
            text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);

            var bar = new ShowAsBarView(item);
            var line = WinoLayout.HStack(10, bar, text);
            line.Alignment = NSLayoutAttribute.Top;
            if (item.HasLeadText)
            {
                var lead = WinoStyle.Label(item.LeadText, WinoStyle.Caption, WinoStyle.Accent);
                lead.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
                lead.SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Horizontal);
                line.AddArrangedSubview(lead);
            }
            bar.BottomAnchor.ConstraintEqualTo(line.BottomAnchor).Active = true;
            foreach (var view in line.ArrangedSubviews) view.AccessibilityElement = false;
            WinoLayout.Fill(line, this, 6, 8, 6, 8);
            Clicked += (_, _) => { if (_owner.TryGetTarget(out var panel)) panel.Open(_item); };
        }

        public NSButton? Join { get; set; }

        public override bool AcceptsFirstResponder() => Enabled;

        public override bool CanBecomeKeyView => _owner.TryGetTarget(out var panel) && panel._current == this;

        public override bool BecomeFirstResponder()
        {
            var accepted = base.BecomeFirstResponder();
            if (accepted && _owner.TryGetTarget(out var panel))
            {
                panel.SetCurrent(this);
                ScrollRectToVisible(Bounds.Inset(0, -8));
            }
            return accepted;
        }

        public override void KeyDown(NSEvent theEvent)
        {
            if (_owner.TryGetTarget(out var panel))
            {
                switch (theEvent.KeyCode)
                {
                    case 125: panel.MoveFocus(this, 1); return;
                    case 126: panel.MoveFocus(this, -1); return;
                    case 115: panel.MoveFocus(this, int.MinValue); return;
                    case 119: panel.MoveFocus(this, int.MaxValue); return;
                    case 124 when Join is { } join: Window?.MakeFirstResponder(join); return;
                    case 53: panel.HandleEscape(); return;
                }
            }
            base.KeyDown(theEvent);
        }

        public override void UpdateTrackingAreas()
        {
            if (_tracking is not null) RemoveTrackingArea(_tracking);
            _tracking = new NSTrackingArea(CGRect.Empty,
                NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveInKeyWindow | NSTrackingAreaOptions.InVisibleRect, this, null);
            AddTrackingArea(_tracking);
            base.UpdateTrackingAreas();
        }

        public override void MouseEntered(NSEvent theEvent) => SetHover(true);

        public override void MouseExited(NSEvent theEvent) => SetHover(false);

        private void SetHover(bool hover)
        {
            if (_hover == hover) return;
            _hover = hover;
            Fill = hover ? WinoStyle.RowHoverFill : null;
        }
    }

    /// <summary>Join beside a row. It takes focus from the row with Right and gives it back with Left; it is not a Tab stop.</summary>
    private sealed class AgendaJoinButton(AgendaPanelViewController owner, AgendaRowView row) : NSButton
    {
        private readonly WeakReference<AgendaPanelViewController> _owner = new(owner);
        private readonly WeakReference<AgendaRowView> _row = new(row);

        public override bool AcceptsFirstResponder() => Enabled;

        public override bool CanBecomeKeyView => false;

        public override void KeyDown(NSEvent theEvent)
        {
            if (_row.TryGetTarget(out var row) && _owner.TryGetTarget(out var panel))
            {
                switch (theEvent.KeyCode)
                {
                    case 123: Window?.MakeFirstResponder(row); return;
                    case 125: panel.MoveFocus(row, 1); return;
                    case 126: panel.MoveFocus(row, -1); return;
                    case 53: panel.HandleEscape(); return;
                    case 36 or 76 or 49: PerformClick(this); return;
                }
            }
            base.KeyDown(theEvent);
        }
    }
}
