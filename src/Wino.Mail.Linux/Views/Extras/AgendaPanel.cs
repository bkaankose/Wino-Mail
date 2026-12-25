using System.Collections.Specialized;
using System.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Lists;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Extras;

/// <summary>A row of the agenda list: one event of a day, or the "No more events today" line of an empty Today.</summary>
internal sealed class AgendaRow(AgendaPaneDay day, int dayIndex, AgendaPaneItem? item)
{
    public AgendaPaneDay Day { get; } = day;

    public int DayIndex { get; } = dayIndex;

    public AgendaPaneItem? Item { get; } = item;
}

/// <summary>
/// The Agenda pane (Windows AgendaPanel) over <see cref="AgendaPaneViewModel"/>: a header with Open calendar and close,
/// New event, and the next seven days as list sections, or the loading, empty or error state. The shell hosts it in its
/// trailing pane, opens the ViewModel while it is shown and closes it when it is hidden.
/// </summary>
internal sealed class AgendaPanel : IDisposable
{
    private readonly AgendaPaneViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly Action _close;
    private readonly Action<Exception> _error;
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Button _newEvent = Gtk.Button.New();
    private readonly ObservableListModel<AgendaRow> _model;
    private readonly ListSections<AgendaRow> _sections;
    private readonly WinoCellFactory<AgendaCell, AgendaRow> _cells;
    private readonly WinoHeaderFactory<AgendaRow> _headers;
    private readonly Gtk.NoSelection _selection;
    private readonly Gtk.ListView _list;
    private readonly Gtk.ScrolledWindow _scroll = Gtk.ScrolledWindow.New();
    private readonly Gtk.Widget _loading;
    private readonly Gtk.Widget _empty;
    private readonly Gtk.Widget _failed;
    private readonly Gtk.Label _errorCaption;
    private readonly MainLoop.Coalescer _rebuild;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly PropertyChangedEventHandler _propertyChanged;
    private readonly NotifyCollectionChangedEventHandler _daysChanged;
    private readonly EventHandler _closeRequested;
    private bool _shown;
    private bool _disposed;

    public AgendaPanel(AgendaPaneViewModel viewModel, IDispatcher dispatcher, Action close, Action<Exception> error)
    {
        WinoLiveObjects.Track(this);
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _close = close;
        _error = error;
        _root.AddCssClass("wino-agenda-panel");
        _root.SetSizeRequest(BriefingOpenItemsPanel.PanelWidth, -1);
        WinoA11y.Label(_root, Translator.AgendaPane_Title);

        var title = Gtk.Label.New(Translator.AgendaPane_Title);
        title.AddCssClass("heading");
        title.SetXalign(0);
        title.SetHexpand(true);
        WinoA11y.Label(title, Translator.AgendaPane_Title);
        var openCalendar = WinoIcons.Button(WinoIconGlyph.OpenInNewWindow, Translator.Companion_OpenCalendar, 14);
        var closeButton = WinoIcons.Button(WinoIconGlyph.Dismiss, Translator.AgendaPane_ClosePane, 13);
        title.SetMarginStart(10);
        // A header bar, not a box: at the window's trailing edge it carries the window buttons the shell's header bar
        // gives up while the pane is shown.
        var header = Adw.HeaderBar.New();
        header.AddCssClass("flat");
        header.AddCssClass("wino-agenda-header");
        header.SetShowTitle(false);
        header.PackStart(title);
        header.PackEnd(closeButton);
        header.PackEnd(openCalendar);
        foreach (var part in (Gtk.Widget[])[title, openCalendar, closeButton]) part.SetValign(Gtk.Align.Center);
        _subscriptions.Add(GtkSignals.OnClicked(openCalendar, () => _viewModel.OpenCalendarCommand.Execute(null)));
        _subscriptions.Add(GtkSignals.OnClicked(closeButton, () => _close()));

        _newEvent.SetChild(WinoIcons.ButtonContent(WinoIconGlyph.Add, Translator.AgendaPane_NewEvent, 14));
        _newEvent.SetMarginStart(16);
        _newEvent.SetMarginEnd(16);
        _newEvent.SetMarginBottom(12);
        WinoA11y.Label(_newEvent, Translator.AgendaPane_NewEvent);
        _subscriptions.Add(GtkSignals.OnClicked(_newEvent, () => _viewModel.NewEventCommand.Execute(null)));

        _model = new ObservableListModel<AgendaRow>(dispatcher, error);
        _sections = new ListSections<AgendaRow>(_model.Store, static (a, b) => a.DayIndex.CompareTo(b.DayIndex), null, error);
        _selection = Gtk.NoSelection.New(_sections.Model);
        _cells = new WinoCellFactory<AgendaCell, AgendaRow>(() => new AgendaCell(Join), error)
        {
            IsSelectable = static row => row.Item is not null,
            Teardown = static cell => cell.Dispose(),
        };
        _headers = new WinoHeaderFactory<AgendaRow>(CreateDayHeader, static (widget, row, _) => BindDayHeader(widget, row.Day), error);
        _list = Gtk.ListView.New(_selection, _cells.Factory);
        _list.SetHeaderFactory(_headers.Factory);
        _list.SetSingleClickActivate(true);
        _list.SetShowSeparators(false);
        _list.SetTabBehavior(Gtk.ListTabBehavior.Item);
        _list.AddCssClass("wino-agenda-list");
        _list.AddCssClass("navigation-sidebar");
        WinoA11y.Label(_list, Translator.AgendaPane_Title);
        var list = _list;
        _subscriptions.Add(GtkSignals.Connect<Gtk.ListView, Gtk.ListView.ActivateSignalArgs>(
            h => list.OnActivate += h, h => list.OnActivate -= h, (_, args) => Activate(args.Position)));

        _scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _scroll.SetVexpand(true);
        _scroll.SetChild(_list);

        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(32, 32);
        _loading = State(spinner, null, Translator.AgendaPane_Loading, out _);
        _empty = State(Glyph(WinoIconGlyph.Calendar), Translator.AgendaPane_EmptyTitle, Translator.AgendaPane_EmptyMessage, out _);
        var errorGlyph = Glyph(WinoIconGlyph.AlertCircle);
        errorGlyph.RemoveCssClass("dim-label");
        errorGlyph.AddCssClass("error");
        _failed = State(errorGlyph, Translator.AgendaPane_ErrorTitle, string.Empty, out _errorCaption);
        if (_failed is Gtk.Box failed)
        {
            var retry = Gtk.Button.NewWithLabel(Translator.Companion_Retry);
            retry.SetHalign(Gtk.Align.Center);
            WinoA11y.Label(retry, Translator.Companion_Retry);
            _subscriptions.Add(GtkSignals.OnClicked(retry, () => _viewModel.RetryCommand.Execute(null)));
            failed.Append(retry);
        }

        var content = Gtk.Overlay.New();
        content.SetVexpand(true);
        content.AddCssClass("wino-agenda-content");
        content.SetChild(_scroll);
        foreach (var state in (Gtk.Widget[])[_loading, _empty, _failed]) content.AddOverlay(state);

        _root.Append(header);
        _root.Append(_newEvent);
        _root.Append(content);

        _rebuild = new MainLoop.Coalescer(Rebuild);
        _propertyChanged = (_, args) => Ui(() => PropertyChanged(args.PropertyName));
        _daysChanged = (_, _) => Ui(_rebuild.Request);
        _closeRequested = (_, _) => Ui(_close);
        _viewModel.PropertyChanged += _propertyChanged;
        _viewModel.Days.CollectionChanged += _daysChanged;
        _viewModel.CloseRequested += _closeRequested;
        Rebuild();
        RefreshState();
    }

    public Gtk.Widget Root => _root;

    public AgendaPaneViewModel ViewModel => _viewModel;

    public bool IsShown => _shown;

    /// <summary>The shell showed (true) or hid (false) the panel: showing opens the ViewModel, hiding closes it.</summary>
    public void SetShown(bool shown)
    {
        if (_disposed || shown == _shown) return;
        _shown = shown;
        if (shown) Observe(_viewModel.OpenAsync());
        else _viewModel.Close();
    }

    /// <summary>Puts the focus on New event, as the Windows pane does when it opens.</summary>
    public bool FocusFirst() => !_disposed && _newEvent.GetMapped() && _newEvent.GrabFocus();

    /// <summary>Opens the event at a list position, as Enter or a click on the row does.</summary>
    public void Activate(uint position)
    {
        if (_disposed || _sections.ItemAt(position)?.Item is not { } item) return;
        _viewModel.OpenEventCommand.Execute(item);
    }

    /// <summary>Moves the keyboard focus to the row at a list position, as the arrow keys do.</summary>
    internal void FocusRow(uint position)
    {
        if (!_disposed && position < _sections.Model.GetNItems()) _list.ScrollTo(position, Gtk.ListScrollFlags.Focus, null);
    }

    /// <summary>The list positions of the event rows, in screen order.</summary>
    internal List<uint> EventPositions()
    {
        var positions = new List<uint>();
        var count = _sections.Model.GetNItems();
        for (uint position = 0; position < count; position++)
        {
            if (_sections.ItemAt(position)?.Item is not null) positions.Add(position);
        }
        return positions;
    }

    internal AgendaPaneItem? EventAt(uint position) => _sections.ItemAt(position)?.Item;

    internal void Join(AgendaPaneItem item)
    {
        if (!_disposed) _viewModel.JoinEventCommand.Execute(item);
    }

    internal string Describe()
    {
        var vm = _viewModel;
        var text = new System.Text.StringBuilder();
        text.Append("shown=").Append(_shown).Append(" available=").Append(vm.IsAvailable).Append(" loading=").Append(vm.IsLoading)
            .Append(" empty=").Append(vm.IsEmpty).Append(" error='").Append(vm.LoadError).Append("' content=").Append(vm.ShowContent)
            .Append(" days=").Append(vm.Days.Count).Append(" rows=").Append(_model.Count).Append(" cells=").Append(_cells.BoundCount)
            .Append(" focused=").Append(FocusedPosition()?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-")
            .Append(" visibleState=").Append(string.Join(",", ((Gtk.Widget[])[_loading, _empty, _failed, _scroll]).Select(static w => w.GetVisible() ? "1" : "0")))
            .AppendLine();
        var index = 0;
        foreach (var day in vm.Days)
        {
            text.Append("Day ").Append(day.Title).Append(" | ").Append(day.DateText).Append(" | events=").Append(day.Events.Count).AppendLine();
            foreach (var item in day.Events)
            {
                text.Append("  [").Append(index++).Append("] ").Append(item.Title).Append(" | ").Append(item.TimeText)
                    .Append(" | lead=").Append(item.LeadText).Append(" | location=").Append(item.Location)
                    .Append(" | color=").Append(item.CalendarColorHex).Append(" | showAs=").Append(item.ShowAs)
                    .Append(" | needsResponse=").Append(item.NeedsResponse).Append(" | online=").Append(item.IsOnline)
                    .Append(" | a11y=").Append(item.AccessibleText).AppendLine();
            }
        }
        return text.ToString();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _viewModel.PropertyChanged -= _propertyChanged;
        _viewModel.Days.CollectionChanged -= _daysChanged;
        _viewModel.CloseRequested -= _closeRequested;
        if (_shown) _viewModel.Close();
        _shown = false;
        _rebuild.Dispose();
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _list.SetHeaderFactory(null);
        _list.SetFactory(null);
        _list.SetModel(null);
        _headers.Dispose();
        _cells.Dispose();
        _sections.Dispose();
        _model.Dispose();
    }

    private uint? FocusedPosition()
    {
        if (_list.GetRoot() is not Gtk.Window window || window.GetFocus() is not { } focus) return null;
        foreach (var position in EventPositions())
        {
            if (_sections.ItemAt(position) is not { } row || _cells.CellOf(row) is not { } cell || cell.Root.GetParent() is not { } listRow) continue;
            if (AppActions.IsSame(focus, listRow) || focus.IsAncestor(listRow)) return position;
        }
        return null;
    }

    private void Rebuild()
    {
        if (_disposed) return;
        var rows = new List<AgendaRow>();
        var index = 0;
        foreach (var day in _viewModel.Days)
        {
            if (day.Events.Count == 0) rows.Add(new AgendaRow(day, index, null));
            foreach (var item in day.Events) rows.Add(new AgendaRow(day, index, item));
            index++;
        }
        _model.SetItems(rows);
    }

    private void PropertyChanged(string? name)
    {
        if (name is null or "" or nameof(AgendaPaneViewModel.IsLoading) or nameof(AgendaPaneViewModel.IsEmpty)
            or nameof(AgendaPaneViewModel.LoadError) or nameof(AgendaPaneViewModel.HasLoadError) or nameof(AgendaPaneViewModel.ShowContent))
            RefreshState();
    }

    private void RefreshState()
    {
        var vm = _viewModel;
        _loading.SetVisible(vm.IsLoading);
        _empty.SetVisible(vm.IsEmpty && !vm.IsLoading);
        _failed.SetVisible(vm.HasLoadError && !vm.IsLoading);
        _errorCaption.SetText(vm.LoadError);
        _errorCaption.SetVisible(vm.HasLoadError);
        _scroll.SetVisible(vm.ShowContent);
    }

    private static Gtk.Widget CreateDayHeader()
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        box.AddCssClass("wino-agenda-day");
        var title = Gtk.Label.New(string.Empty);
        title.AddCssClass("heading");
        title.SetXalign(0);
        title.SetHexpand(true);
        var date = Gtk.Label.New(string.Empty);
        date.AddCssClass("caption");
        date.AddCssClass("dim-label");
        date.SetValign(Gtk.Align.Center);
        box.Append(title);
        box.Append(date);
        return box;
    }

    private static void BindDayHeader(Gtk.Widget widget, AgendaPaneDay day)
    {
        if (widget.GetFirstChild() is not Gtk.Label title || title.GetNextSibling() is not Gtk.Label date) return;
        title.SetText(day.Title);
        date.SetText(day.DateText);
        WinoA11y.Label(widget, $"{day.Title}, {day.DateText}");
    }

    private static Gtk.Label Glyph(WinoIconGlyph glyph)
    {
        var label = WinoIcons.Label(glyph, 26);
        label.AddCssClass("dim-label");
        return label;
    }

    private static Gtk.Widget State(Gtk.Widget icon, string? title, string caption, out Gtk.Label captionLabel)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        box.SetValign(Gtk.Align.Center);
        box.SetHalign(Gtk.Align.Center);
        box.SetMarginStart(24);
        box.SetMarginEnd(24);
        icon.SetHalign(Gtk.Align.Center);
        box.Append(icon);
        if (title is not null)
        {
            var heading = Gtk.Label.New(title);
            heading.AddCssClass("heading");
            heading.SetWrap(true);
            heading.SetJustify(Gtk.Justification.Center);
            box.Append(heading);
        }
        captionLabel = Gtk.Label.New(caption);
        captionLabel.AddCssClass("caption");
        captionLabel.AddCssClass("dim-label");
        captionLabel.SetWrap(true);
        captionLabel.SetJustify(Gtk.Justification.Center);
        box.Append(captionLabel);
        box.SetVisible(false);
        return box;
    }

    private void Ui(Action action) => _ = _dispatcher.ExecuteOnUIThread(() =>
    {
        if (!_disposed) action();
    });

    private async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { _error(exception); }
    }
}

/// <summary>
/// One agenda row: the show-as bar in the calendar colour (solid, dashed for tentative, a thin line for free), title with
/// the unanswered-invitation glyph, time, location, the lead text ("Now", "in 12 min") and Join for online meetings.
/// </summary>
internal sealed class AgendaCell : IWinoCell<AgendaRow>, IDisposable
{
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
    private readonly Gtk.Box _bar = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Box _text = Gtk.Box.New(Gtk.Orientation.Vertical, 1);
    private readonly Gtk.Label _needsResponse = WinoIcons.Label(WinoIconGlyph.QuestionCircle, 12);
    private readonly Gtk.Label _title = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _time = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _location = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _lead = Gtk.Label.New(string.Empty);
    private readonly Gtk.Button _join = Gtk.Button.NewWithLabel(Translator.Companion_Join);
    private readonly Gtk.Label _nothing = Gtk.Label.New(Translator.AgendaPane_NothingToday);
    private readonly IDisposable _joinClicked;
    private Action<AgendaPaneItem>? _onJoin;
    private string? _tint;
    private string? _barKind;
    private AgendaPaneItem? _item;

    public AgendaCell(Action<AgendaPaneItem> join)
    {
        _onJoin = join;
        _root.AddCssClass("wino-agenda-row");
        _bar.AddCssClass("wino-agenda-bar");
        _bar.SetValign(Gtk.Align.Fill);

        _needsResponse.AddCssClass("dim-label");
        _needsResponse.SetValign(Gtk.Align.Center);
        _needsResponse.SetTooltipText(Translator.CalendarItemStatus_NeedsResponse);
        _title.SetXalign(0);
        _title.SetEllipsize(Pango.EllipsizeMode.End);
        _title.SetHexpand(true);
        var titleLine = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
        titleLine.Append(_needsResponse);
        titleLine.Append(_title);
        foreach (var label in new[] { _time, _location })
        {
            label.AddCssClass("caption");
            label.SetXalign(0);
            label.SetEllipsize(Pango.EllipsizeMode.End);
        }
        _time.AddCssClass("dim-label");
        _location.AddCssClass("wino-agenda-location");
        _text.SetHexpand(true);
        _text.SetValign(Gtk.Align.Center);
        _text.Append(titleLine);
        _text.Append(_time);
        _text.Append(_location);

        _lead.AddCssClass("caption");
        _lead.AddCssClass("accent");
        _lead.SetValign(Gtk.Align.Start);
        _join.SetValign(Gtk.Align.Center);
        _join.AddCssClass("wino-agenda-join");
        _joinClicked = GtkSignals.OnClicked(_join, () =>
        {
            if (_item is { } item) _onJoin?.Invoke(item);
        });

        _nothing.AddCssClass("caption");
        _nothing.AddCssClass("dim-label");
        _nothing.SetXalign(0);
        _nothing.SetHexpand(true);

        _root.Append(_bar);
        _root.Append(_text);
        _root.Append(_lead);
        _root.Append(_join);
        _root.Append(_nothing);
    }

    public Gtk.Widget Root => _root;

    public void Bind(AgendaRow row, WinoCellBinding binding)
    {
        _item = row.Item;
        if (row.Item is not { } item)
        {
            SetEvent(false);
            binding.ListItem.SetAccessibleLabel(Translator.AgendaPane_NothingToday);
            return;
        }
        SetEvent(true);
        WinoTint.Apply(_bar, ref _tint, item.CalendarColorHex);
        var kind = item.IsTentative ? "tentative" : item.IsFree ? "free" : "solid";
        if (!string.Equals(kind, _barKind, StringComparison.Ordinal))
        {
            if (_barKind is not null) _bar.RemoveCssClass(_barKind);
            _bar.AddCssClass(kind);
            _barKind = kind;
        }
        _needsResponse.SetVisible(item.NeedsResponse);
        _title.SetText(item.Title);
        _time.SetText(item.TimeText);
        _location.SetText(item.Location);
        _location.SetVisible(item.HasLocation);
        _lead.SetText(item.LeadText);
        _lead.SetVisible(item.HasLeadText);
        _join.SetVisible(item.IsOnline);
        WinoA11y.Label(_join, item.JoinAccessibleText);
        binding.ListItem.SetAccessibleLabel(item.AccessibleText);
    }

    public void Unbind() => _item = null;

    public void Dispose()
    {
        _item = null;
        _onJoin = null;
        _joinClicked.Dispose();
    }

    internal Gtk.Button JoinButton => _join;

    private void SetEvent(bool isEvent)
    {
        _bar.SetVisible(isEvent);
        _text.SetVisible(isEvent);
        _lead.SetVisible(isEvent);
        _join.SetVisible(isEvent);
        _nothing.SetVisible(!isEvent);
    }
}
