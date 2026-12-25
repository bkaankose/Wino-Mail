using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// The "Find a time" section of the event composer (Windows SchedulingAssistantView): the days of the week between two
/// week arrows, the suggested times and the timeline. All rules are in <see cref="SchedulingAssistantViewModel"/>.
/// </summary>
internal sealed class SchedulingAssistantView : WinoSurfaceView
{
    private const double Inset = 12;
    private const double DayHeight = 52;
    private const double ArrowWidth = 52;
    private const double NarrowArrowWidth = 44;
    private const double NarrowBelowWidth = 440;
    private const double SuggestionWidth = 160;

    private readonly SchedulingAssistantViewModel _assistant;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly BindingScope _bindings;
    private readonly ChoiceView _previous;
    private readonly ChoiceView _next;
    private readonly NSStackView _days;
    private readonly NSStackView _dayRow;
    private readonly NSStackView _suggestions;
    private readonly NSTextField _notice;
    private readonly SchedulingTimelineView _timeline = new();
    private readonly NSLayoutConstraint _previousWidth;
    private readonly NSLayoutConstraint _nextWidth;
    private readonly List<ChoiceView> _suggestionCards = [];
    private BindingScope? _dayBindings;
    private BindingScope? _suggestionBindings;
    private int _columns = 2;

    public SchedulingAssistantView(SchedulingAssistantViewModel assistant, BindingScope bindings, IDispatcher dispatcher, Action<Exception> error)
    {
        _assistant = assistant;
        _bindings = bindings;
        _dispatcher = dispatcher;
        _error = error;
        Fill = WinoStyle.SubtleFill;
        Stroke = WinoStyle.GroupStroke;
        CornerRadius = 6;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.GroupRole;
        WinoAccessibility.Label(this, Translator.SchedulingAssistant_FindTime);

        _previous = Arrow(WinoIconGlyph.ChevronLeft, Translator.SchedulingAssistant_PreviousWeek);
        _next = Arrow(WinoIconGlyph.ChevronRight, Translator.SchedulingAssistant_NextWeek);
        _previous.Clicked += (_, _) => _assistant.ShowPreviousWeekCommand.Execute(null);
        _next.Clicked += (_, _) => _assistant.ShowNextWeekCommand.Execute(null);
        _previousWidth = _previous.WidthAnchor.ConstraintEqualTo((nfloat)ArrowWidth);
        _nextWidth = _next.WidthAnchor.ConstraintEqualTo((nfloat)ArrowWidth);
        _previousWidth.Active = _nextWidth.Active = true;
        _days = WinoLayout.HStack(8);
        _days.Distribution = NSStackViewDistribution.FillEqually;
        _days.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _dayRow = WinoLayout.HStack(8, _previous, _days, _next);
        _notice = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.SecondaryText, 2);
        _suggestions = WinoLayout.VStack(8);

        var content = WinoLayout.VStack(12, _dayRow, _notice, _suggestions, _timeline);
        content.DetachesHiddenViews = true;
        WinoLayout.Fill(content, this, Inset);
        foreach (var view in new NSView[] { _dayRow, _notice, _suggestions, _timeline })
            view.WidthAnchor.ConstraintEqualTo(content.WidthAnchor).Active = true;

        _timeline.Moved = _assistant.MoveTo;
        _timeline.Stepped = _assistant.MoveBySteps;

        Bind(nameof(_assistant.CanShowPreviousWeek), vm => vm.CanShowPreviousWeek, value => _previous.Enabled = value);
        Bind(nameof(_assistant.Days), vm => vm.Days, ShowDays);
        Bind(nameof(_assistant.NoticeText), vm => vm.NoticeText, text => { _notice.StringValue = text; _notice.Hidden = text.Length == 0; });
        Bind(nameof(_assistant.Suggestions), vm => vm.Suggestions, ShowSuggestions);
        Bind(nameof(_assistant.Hours), vm => vm.Hours, _timeline.SetHours);
        Bind(nameof(_assistant.Rows), vm => vm.Rows, _timeline.SetRows);
        Bind(nameof(_assistant.SelectionStart), vm => vm.SelectionStart, _ => ShowSelection());
        Bind(nameof(_assistant.SelectionLength), vm => vm.SelectionLength, _ => ShowSelection());
        Bind(nameof(_assistant.SelectionText), vm => vm.SelectionText, _ => ShowSelection());
        Bind(nameof(_assistant.HasConflict), vm => vm.HasConflict, _ => ShowSelection());
    }

    public override void Layout()
    {
        double width = Bounds.Width - 2 * Inset;
        if (width > 0)
        {
            bool narrow = width < NarrowBelowWidth;
            _previousWidth.Constant = _nextWidth.Constant = (nfloat)(narrow ? NarrowArrowWidth : ArrowWidth);
            _dayRow.Spacing = _days.Spacing = narrow ? 4 : 8;

            // Four in a row or two by two; three would leave one alone.
            int columns = width >= 4 * SuggestionWidth + 3 * 8 ? 4 : 2;
            if (columns != _columns)
            {
                _columns = columns;
                ArrangeSuggestions();
            }
        }
        base.Layout();
    }

    private void Bind<TValue>(string property, Func<SchedulingAssistantViewModel, TValue> read, Action<TValue> apply)
        => _bindings.Own(new PropertyBinding<SchedulingAssistantViewModel, TValue>(_assistant, property, read, apply, _dispatcher, _error));

    private void BindSelected<TItem>(BindingScope scope, TItem item, Func<TItem, bool> read, ChoiceView view) where TItem : INotifyPropertyChanged
        => scope.Own(new PropertyBinding<TItem, bool>(item, "IsSelected", read, value => view.IsSelected = value, _dispatcher, _error));

    private void ShowSelection()
        => _timeline.SetSelection(_assistant.SelectionStart, _assistant.SelectionLength, _assistant.SelectionText, _assistant.HasConflict);

    private void ShowDays(List<SchedulingDayViewModel> days)
    {
        _dayBindings?.Dispose();
        _dayBindings = _bindings.Own(new BindingScope());
        Clear(_days);

        foreach (var day in days)
        {
            var name = WinoStyle.Label(day.DayName, WinoStyle.Caption);
            var number = WinoStyle.Label(day.DayNumber, NSFont.SystemFontOfSize(16, NSFontWeight.Semibold));
            var text = WinoLayout.VStack(1, name, number);
            text.Alignment = NSLayoutAttribute.CenterX;
            var view = new ChoiceView([name, number]) { Enabled = day.IsEnabled };
            WinoAccessibility.Label(view, day.FullDateText);
            Center(text, view);
            view.HeightAnchor.ConstraintEqualTo((nfloat)DayHeight).Active = true;
            view.Clicked += (_, _) => _assistant.PickDayCommand.Execute(day);
            BindSelected(_dayBindings, day, item => item.IsSelected, view);
            _days.AddArrangedSubview(view);
        }
    }

    private void ShowSuggestions(List<SchedulingSuggestionViewModel> suggestions)
    {
        _suggestionBindings?.Dispose();
        _suggestionBindings = _bindings.Own(new BindingScope());
        _suggestionCards.Clear();

        foreach (var suggestion in suggestions)
        {
            var label = WinoStyle.Label(suggestion.Label, WinoStyle.CaptionStrong);
            var time = WinoStyle.Label(suggestion.TimeText, NSFont.SystemFontOfSize(14, NSFontWeight.Semibold));
            var date = WinoStyle.Label(suggestion.DateText, WinoStyle.Body);
            var labels = new List<NSTextField> { label, time, date };
            if (suggestion.HasDetailText) labels.Add(WinoStyle.Label(suggestion.DetailText, WinoStyle.Caption, WinoStyle.SecondaryText, 2));
            foreach (var field in labels) field.SetContentCompressionResistancePriority(1, NSLayoutConstraintOrientation.Horizontal);

            var text = WinoLayout.VStack(2, labels.ToArray());
            var card = new ChoiceView(labels, label) { ToolTip = suggestion.TimeText };
            WinoAccessibility.Label(card, suggestion.AutomationName);
            card.AddSubview(text);
            NSLayoutConstraint.ActivateConstraints(
            [
                text.LeadingAnchor.ConstraintEqualTo(card.LeadingAnchor, 10),
                text.TrailingAnchor.ConstraintEqualTo(card.TrailingAnchor, -10),
                text.TopAnchor.ConstraintEqualTo(card.TopAnchor, 8),
                text.BottomAnchor.ConstraintLessThanOrEqualTo(card.BottomAnchor, -8)
            ]);
            card.Clicked += (_, _) => _assistant.PickSuggestionCommand.Execute(suggestion);
            BindSelected(_suggestionBindings, suggestion, item => item.IsSelected, card);
            _suggestionCards.Add(card);
        }
        ArrangeSuggestions();
    }

    private void ArrangeSuggestions()
    {
        foreach (var row in _suggestions.ArrangedSubviews.OfType<NSStackView>()) Clear(row);
        Clear(_suggestions);
        _suggestions.Hidden = _suggestionCards.Count == 0;

        foreach (var cards in _suggestionCards.Chunk(_columns))
        {
            var row = WinoLayout.HStack(8, cards);
            row.Distribution = NSStackViewDistribution.FillEqually;
            // One card alone keeps the width it has in a full row.
            for (int index = cards.Length; index < _columns; index++) row.AddArrangedSubview(new NSView { TranslatesAutoresizingMaskIntoConstraints = false });
            _suggestions.AddArrangedSubview(row);
            row.WidthAnchor.ConstraintEqualTo(_suggestions.WidthAnchor).Active = true;
            foreach (var card in cards)
            {
                card.HeightAnchor.ConstraintEqualTo(row.HeightAnchor).Active = true;
                var fit = card.HeightAnchor.ConstraintEqualTo(0);
                fit.Priority = 10;
                fit.Active = true;
            }
        }
    }

    private static ChoiceView Arrow(WinoIconGlyph glyph, string name)
    {
        var icon = new WinoIconView(glyph, 20, WinoStyle.PrimaryText);
        var view = new ChoiceView([]) { ToolTip = name };
        WinoAccessibility.Label(view, name);
        Center(icon, view);
        view.HeightAnchor.ConstraintEqualTo((nfloat)DayHeight).Active = true;
        return view;
    }

    private static void Center(NSView child, NSView parent)
    {
        child.TranslatesAutoresizingMaskIntoConstraints = false;
        parent.AddSubview(child);
        NSLayoutConstraint.ActivateConstraints(
        [
            child.CenterXAnchor.ConstraintEqualTo(parent.CenterXAnchor),
            child.CenterYAnchor.ConstraintEqualTo(parent.CenterYAnchor)
        ]);
    }

    private static void Clear(NSStackView stack)
    {
        foreach (var view in stack.ArrangedSubviews) { stack.RemoveArrangedSubview(view); view.RemoveFromSuperview(); }
    }

    /// <summary>A button for a day, a week arrow or a suggested time; the chosen one is filled with the accent colour.</summary>
    private sealed class ChoiceView : WinoPressableView
    {
        private static readonly NSColor RestFill = WinoStyle.Dynamic(NSColor.White, WinoStyle.Hex(0xFFFFFF, 0.07));

        private readonly IReadOnlyList<NSTextField> _labels;
        private readonly NSTextField? _accentLabel;
        private readonly List<NSColor?> _restColors;

        public ChoiceView(IReadOnlyList<NSTextField> labels, NSTextField? accentLabel = null)
        {
            _labels = labels;
            _accentLabel = accentLabel;
            _restColors = labels.Select(label => label.TextColor).ToList();
            CornerRadius = WinoStyle.ControlRadius;
            foreach (var label in labels) label.AccessibilityElement = false;
            Apply();
            WinoStyle.AccentWatchers.Add(this, static view => view.Apply());
        }

        public bool IsSelected
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                AccessibilitySelected = value;
                Apply();
            }
        }

        protected override void OnEnabledChanged() => AlphaValue = Enabled ? 1 : (nfloat)0.4;

        private void Apply()
        {
            Fill = IsSelected ? WinoStyle.Accent : RestFill;
            Stroke = IsSelected ? null : WinoStyle.GroupStroke;
            for (int index = 0; index < _labels.Count; index++)
                _labels[index].TextColor = IsSelected
                    ? NSColor.AlternateSelectedControlText
                    : ReferenceEquals(_labels[index], _accentLabel) ? WinoStyle.Accent : _restColors[index] ?? WinoStyle.PrimaryText;
        }
    }
}
