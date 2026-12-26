using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Calendar;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Calendar;

/// <summary>
/// The "Find a time" card of the event composer (#1349, Windows SchedulingAssistantView): the days of the week between
/// two week arrows, a notice, the suggested times and the timeline. It fits itself to its own width.
/// </summary>
internal sealed class SchedulingAssistantView : IDisposable
{
    private const int NarrowWidth = 440;
    private const int FourSuggestionsWidth = 4 * 140 + 3 * 8;

    private readonly SchedulingAssistantViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly BindingScope _bindings = new();
    private readonly Gtk.Overlay _root = Gtk.Overlay.New();
    private readonly Gtk.DrawingArea _probe = Gtk.DrawingArea.New();
    private readonly Gtk.Box _content = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
    private readonly Gtk.Box _dayRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
    private readonly Gtk.Box _days = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
    private readonly Gtk.Button _previousWeek;
    private readonly Gtk.Button _nextWeek;
    private readonly Gtk.Label _notice = Gtk.Label.New(string.Empty);
    private readonly Gtk.Grid _suggestions = Gtk.Grid.New();
    private readonly WinoSchedulingTimeline _timeline = new(Translator.SchedulingAssistant_Timeline);
    private readonly List<Gtk.ToggleButton> _suggestionButtons = [];
    private readonly MainLoop.Coalescer _relayout;
    private BindingScope? _dayScope;
    private BindingScope? _suggestionScope;
    private int _columns = 4;

    public SchedulingAssistantView(SchedulingAssistantViewModel viewModel, IDispatcher dispatcher, Action<Exception> error)
    {
        WinoLiveObjects.Track(this);
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _error = error;
        _relayout = _bindings.Own(new MainLoop.Coalescer(Relayout));
        _bindings.Own(_timeline);

        var rightToLeft = Gtk.Widget.GetDefaultDirection() == Gtk.TextDirection.Rtl;
        _previousWeek = WeekButton(rightToLeft ? WinoIconGlyph.ChevronRight : WinoIconGlyph.ChevronLeft, Translator.SchedulingAssistant_PreviousWeek);
        _nextWeek = WeekButton(rightToLeft ? WinoIconGlyph.ChevronLeft : WinoIconGlyph.ChevronRight, Translator.SchedulingAssistant_NextWeek);
        _days.SetHomogeneous(true);
        _days.SetHexpand(true);
        _dayRow.Append(_previousWeek);
        _dayRow.Append(_days);
        _dayRow.Append(_nextWeek);

        _notice.SetXalign(0);
        _notice.SetWrap(true);
        _notice.AccessibleRole = Gtk.AccessibleRole.Status;

        // Equal columns, and every card fills its row, so the cards of a row have one height.
        _suggestions.SetColumnHomogeneous(true);
        _suggestions.SetColumnSpacing(8);
        _suggestions.SetRowSpacing(8);

        // The names of the timeline expand inside their rows; the card keeps its own height.
        _content.SetVexpand(false);
        _content.Append(_dayRow);
        _content.Append(_notice);
        _content.Append(_suggestions);
        _content.Append(_timeline.Root);

        _probe.SetHalign(Gtk.Align.Fill);
        _probe.SetValign(Gtk.Align.Start);
        _probe.SetContentHeight(1);
        _probe.SetCanTarget(false);
        _bindings.Own(GtkSignals.Connect<Gtk.DrawingArea, Gtk.DrawingArea.ResizeSignalArgs>(h => _probe.OnResize += h, h => _probe.OnResize -= h, (_, _) => _relayout.Request()));
        _root.SetChild(_content);
        _root.AddOverlay(_probe);
        _root.AddCssClass("card");
        _root.AddCssClass(WinoCssClass.Scheduling);
        _root.AccessibleRole = Gtk.AccessibleRole.Group;
        WinoA11y.Label(_root, Translator.SchedulingAssistant_FindTime);

        var bind = new GtkBinder<SchedulingAssistantViewModel>(viewModel, _bindings, dispatcher, error);
        _bindings.Own(new CommandBinding(viewModel.ShowPreviousWeekCommand, static () => null, ApplyPreviousWeek, dispatcher, error));
        _bindings.Own(GtkSignals.OnClicked(_previousWeek, () => viewModel.ShowPreviousWeekCommand.Execute(null)));
        bind.BindCommand(_nextWeek, viewModel.ShowNextWeekCommand);
        bind.Bind(nameof(SchedulingAssistantViewModel.Days), static vm => vm.Days, ApplyDays);
        bind.Bind(nameof(SchedulingAssistantViewModel.NoticeText), static vm => vm.NoticeText, text =>
        {
            _notice.SetText(text);
            _notice.SetVisible(viewModel.HasNotice);
        });
        bind.Bind(nameof(SchedulingAssistantViewModel.Suggestions), static vm => vm.Suggestions, ApplySuggestions);
        bind.Bind(nameof(SchedulingAssistantViewModel.Hours), static vm => vm.Hours, hours => _timeline.SetHours([.. hours.Select(static hour => new SchedulingTimelineHour(hour.Text, hour.Position))]));
        bind.Bind(nameof(SchedulingAssistantViewModel.Rows), static vm => vm.Rows, rows => _timeline.SetRows([.. rows.Select(ToRow)]));
        bind.BindAny(static vm => (vm.SelectionStart, vm.SelectionLength, vm.SelectionText, vm.HasConflict),
            selection => _timeline.SetSelection(selection.SelectionStart, selection.SelectionLength, selection.SelectionText, selection.HasConflict));
        bind.Bind(nameof(SchedulingAssistantViewModel.CanMoveOnTimeline), static vm => vm.CanMoveOnTimeline, value => _timeline.CanMove = value);
        _timeline.PositionInvoked += viewModel.MoveTo;
        _timeline.StepInvoked += viewModel.MoveBySteps;
    }

    public Gtk.Widget Root => _root;

    public void Dispose()
    {
        _dayScope?.Dispose();
        _suggestionScope?.Dispose();
        _bindings.Dispose();
    }

    private static Gtk.Button WeekButton(WinoIconGlyph glyph, string text)
    {
        var button = Gtk.Button.New();
        button.SetChild(WinoIcons.Label(glyph, 20));
        button.AddCssClass(WinoCssClass.SchedulingDay);
        return WinoA11y.LabelWithTooltip(button, text);
    }

    private static SchedulingTimelineRow ToRow(SchedulingRowViewModel row)
        => new(row.Name, row.Detail, row.AutomationName, row.HasNoAvailability ? Translator.SchedulingAssistant_NoAvailability : null,
            [.. row.Blocks.Select(static block => new SchedulingTimelineBlock(block.Start, block.Length, block.Title, block.Description,
                block.IsFree ? SchedulingBlockKind.Free : block.IsTentative ? SchedulingBlockKind.Tentative : SchedulingBlockKind.Busy))]);

    /// <summary>The focus moves to the other arrow when the first reachable week disables the pressed one.</summary>
    private void ApplyPreviousWeek(bool enabled)
    {
        if (!enabled && _previousWeek.HasFocus) _nextWeek.GrabFocus();
        _previousWeek.SetSensitive(enabled);
    }

    private void ApplyDays(List<SchedulingDayViewModel> days)
    {
        var hadFocus = _days.GetFocusChild() is not null;
        _dayScope?.Dispose();
        var scope = _dayScope = new BindingScope();
        while (_days.GetFirstChild() is { } child) _days.Remove(child);
        Gtk.ToggleButton? selected = null;
        foreach (var day in days)
        {
            var name = Gtk.Label.New(day.DayName);
            name.AddCssClass("caption");
            name.SetEllipsize(Pango.EllipsizeMode.End);
            var number = Gtk.Label.New(day.DayNumber);
            number.AddCssClass(WinoCssClass.SchedulingDayNumber);
            var text = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
            text.SetValign(Gtk.Align.Center);
            text.Append(name);
            text.Append(number);
            var button = Choice(text, day.FullDateText, day, nameof(SchedulingDayViewModel.IsSelected), static item => item.IsSelected,
                () => _viewModel.PickDayCommand.Execute(day), scope);
            button.AddCssClass(WinoCssClass.SchedulingDay);
            button.SetSensitive(day.IsEnabled);
            _days.Append(button);
            if (day.IsSelected) selected = button;
        }
        if (hadFocus) selected?.GrabFocus();
    }

    private void ApplySuggestions(List<SchedulingSuggestionViewModel> suggestions)
    {
        _suggestionScope?.Dispose();
        var scope = _suggestionScope = new BindingScope();
        while (_suggestions.GetFirstChild() is { } child) _suggestions.Remove(child);
        _suggestionButtons.Clear();
        foreach (var suggestion in suggestions)
        {
            var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
            text.SetValign(Gtk.Align.Start);
            text.Append(Line(suggestion.Label, "caption", WinoCssClass.SchedulingSuggestionLabel));
            text.Append(Line(suggestion.TimeText, "heading"));
            text.Append(Line(suggestion.DateText, "caption"));
            if (suggestion.HasDetailText) text.Append(Line(suggestion.DetailText, "caption"));
            var button = Choice(text, suggestion.AutomationName, suggestion, nameof(SchedulingSuggestionViewModel.IsSelected), static item => item.IsSelected,
                () => _viewModel.PickSuggestionCommand.Execute(suggestion), scope);
            button.AddCssClass(WinoCssClass.SchedulingSuggestion);
            _suggestionButtons.Add(button);
        }
        _suggestions.SetVisible(suggestions.Count > 0);
        PlaceSuggestions();

        static Gtk.Label Line(string text, params string[] classes)
        {
            var label = Gtk.Label.New(text);
            label.SetXalign(0);
            label.SetWrap(true);
            label.SetWrapMode(Pango.WrapMode.WordChar);
            foreach (var name in classes) label.AddCssClass(name);
            return label;
        }
    }

    /// <summary>A toggle button that shows an item's selection. Pressing the chosen one again keeps it chosen.</summary>
    private Gtk.ToggleButton Choice<TItem>(Gtk.Widget content, string accessibleName, TItem item, string selectedProperty, Func<TItem, bool> isSelected, Action pick, BindingScope scope)
        where TItem : System.ComponentModel.INotifyPropertyChanged
    {
        var button = Gtk.ToggleButton.New();
        button.SetChild(content);
        WinoA11y.Rename(button, accessibleName);
        scope.Own(new PropertyBinding<TItem, bool>(item, selectedProperty, isSelected, button.SetActive, _dispatcher, _error));
        scope.Own(GtkSignals.OnClicked(button, () =>
        {
            button.SetActive(true);
            pick();
        }));
        return button;
    }

    private void Relayout()
    {
        var width = _content.GetWidth();
        if (width <= 0) return;
        var narrow = width < NarrowWidth;
        var spacing = narrow ? 4 : 8;
        _dayRow.SetSpacing(spacing);
        _days.SetSpacing(spacing);
        foreach (var arrow in (Gtk.Button[])[_previousWeek, _nextWeek]) arrow.SetSizeRequest(narrow ? 44 : 52, -1);
        _timeline.NameColumnWidth = Math.Clamp(width / 4, 84, 168);

        // Four in a row or two by two; three would leave one alone.
        var columns = width >= FourSuggestionsWidth ? 4 : 2;
        if (columns == _columns) return;
        _columns = columns;
        PlaceSuggestions();
    }

    private void PlaceSuggestions()
    {
        for (var index = 0; index < _suggestionButtons.Count; index++)
        {
            var button = _suggestionButtons[index];
            if (button.GetParent() is not null) _suggestions.Remove(button);
        }
        for (var index = 0; index < _suggestionButtons.Count; index++) _suggestions.Attach(_suggestionButtons[index], index % _columns, index / _columns, 1, 1);
    }

#if DEBUG
    internal string Describe()
        => $"days=[{string.Join(", ", _viewModel.Days.Select(static day => $"{day.DayName} {day.DayNumber}{(day.IsSelected ? "*" : string.Empty)}{(day.IsEnabled ? string.Empty : " off")}"))}] previous={_previousWeek.GetSensitive()} notice='{_viewModel.NoticeText}' " +
           $"suggestions=[{string.Join(", ", _viewModel.Suggestions.Select(static item => $"{item.AutomationName}{(item.IsSelected ? "*" : string.Empty)}"))}] columns={_columns} width={_content.GetWidth()} loading={_viewModel.IsLoading} {_timeline.Describe()}";

    internal WinoSchedulingTimeline Timeline => _timeline;
#endif
}
