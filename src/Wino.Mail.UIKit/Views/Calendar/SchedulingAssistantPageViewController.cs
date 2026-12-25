using System.ComponentModel;
using CoreGraphics;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Calendar;

/// <summary>
/// "Find a time" (#1349), pushed inside the event composer's sheet (Mac and Windows SchedulingAssistantView): the days
/// of the week between two week arrows, the suggested times, who is busy at the chosen time, the timeline with one row
/// per person, and the calendars shared with the user. All rules are in <see cref="SchedulingAssistantViewModel"/>;
/// the section is open while this page is on screen.
/// </summary>
internal sealed class SchedulingAssistantPageViewController : UIViewController
{
    private const double MaximumWidth = 640;
    private const double DayHeight = 56;
    private const double SuggestionWidth = 180;

    private readonly SchedulingAssistantViewModel _assistant;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly BindingScope _bindings = new();
    private readonly UIScrollView _scroll = new() { TranslatesAutoresizingMaskIntoConstraints = false, AlwaysBounceVertical = true };
    private readonly UIStackView _content = WinoLayout.VStack(16);
    private readonly ChoiceView _previous;
    private readonly ChoiceView _next;
    private readonly UIStackView _days = WinoLayout.HStack(4);
    private readonly UILabel _notice = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.SecondaryText, 0);
    private readonly UIStackView _suggestions = WinoLayout.VStack(8);
    private readonly UILabel _status = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.SecondaryText, 0);
    private readonly WinoSurfaceView _timelineCard = new() { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly SchedulingTimelineView _timeline = new();
    private readonly UIStackView _sharedSection = WinoLayout.VStack(6);
    private readonly UIStackView _sharedList = WinoLayout.VStack(0);
    private readonly List<ChoiceView> _suggestionCards = [];
    private BindingScope? _dayBindings;
    private BindingScope? _suggestionBindings;
    private BindingScope? _sharedBindings;
    private int _columns = 2;

    public SchedulingAssistantPageViewController(SchedulingAssistantViewModel assistant, IDispatcher dispatcher, Action<Exception> error)
    {
        _assistant = assistant;
        _dispatcher = dispatcher;
        _error = error;
        Title = Translator.SchedulingAssistant_FindTime;
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        _previous = Arrow(WinoIconGlyph.ChevronLeft, Translator.SchedulingAssistant_PreviousWeek);
        _next = Arrow(WinoIconGlyph.ChevronRight, Translator.SchedulingAssistant_NextWeek);
    }

    internal SchedulingTimelineView Timeline => _timeline;

    public override void LoadView()
    {
        var root = new UIView { BackgroundColor = UIColor.SystemGroupedBackground };

        _previous.PrimaryActionTriggered += (_, _) => _assistant.ShowPreviousWeekCommand.Execute(null);
        _next.PrimaryActionTriggered += (_, _) => _assistant.ShowNextWeekCommand.Execute(null);
        _days.Distribution = UIStackViewDistribution.FillEqually;
        _days.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        var dayRow = WinoLayout.HStack(4, _previous, _days, _next);
        dayRow.Alignment = UIStackViewAlignment.Fill;

        _timelineCard.Fill = WinoSettingsStyle.GroupFill;
        _timelineCard.Stroke = WinoStyle.ZoneStroke;
        _timelineCard.CornerRadius = WinoStyle.ZoneRadius;
        _timelineCard.ClipsToBounds = true;
        WinoLayout.Fill(_timeline, _timelineCard, 4, 12, 4, 0);
        _timeline.Moved = _assistant.MoveTo;
        _timeline.Stepped = _assistant.MoveBySteps;

        var sharedHeader = WinoStyle.Label(Translator.SchedulingAssistant_SharedWithYou, WinoStyle.Description, WinoStyle.SecondaryText);
        var sharedHeaderRow = WinoLayout.Insets(WinoLayout.HStack(0, sharedHeader), 0, 16, 0, 16);
        var sharedCard = new WinoSurfaceView { Fill = WinoSettingsStyle.GroupFill, Stroke = WinoStyle.ZoneStroke, CornerRadius = WinoStyle.ZoneRadius, TranslatesAutoresizingMaskIntoConstraints = false, ClipsToBounds = true };
        _sharedList.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Fill(_sharedList, sharedCard);
        _sharedSection.Alignment = UIStackViewAlignment.Fill;
        _sharedSection.AddArrangedSubview(sharedHeaderRow);
        _sharedSection.AddArrangedSubview(sharedCard);
        _sharedSection.Hidden = true;

        _content.Alignment = UIStackViewAlignment.Fill;
        _suggestions.Alignment = UIStackViewAlignment.Fill;
        foreach (var view in new UIView[] { dayRow, _notice, _suggestions, _status, _timelineCard, _sharedSection })
            _content.AddArrangedSubview(view);
        _content.SetCustomSpacing(10, _status);

        _scroll.AddSubview(_content);
        var guide = _scroll.ContentLayoutGuide;
        var frame = _scroll.FrameLayoutGuide;
        var fullWidth = _content.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor, 1, -32);
        fullWidth.Priority = 999;
        NSLayoutConstraint.ActivateConstraints(
        [
            _content.TopAnchor.ConstraintEqualTo(guide.TopAnchor, 16),
            _content.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor, -24),
            _content.CenterXAnchor.ConstraintEqualTo(frame.CenterXAnchor),
            _content.WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)MaximumWidth),
            _content.WidthAnchor.ConstraintLessThanOrEqualTo(frame.WidthAnchor, 1, -32),
            fullWidth,
            guide.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor)
        ]);
        root.AddSubview(_scroll);
        WinoLayout.Fill(_scroll, root);
        View = root;

        Bind(nameof(_assistant.CanShowPreviousWeek), vm => vm.CanShowPreviousWeek, value => _previous.Enabled = value);
        Bind(nameof(_assistant.Days), vm => vm.Days, ShowDays);
        Bind(nameof(_assistant.NoticeText), vm => vm.NoticeText, text => { _notice.Text = text; _notice.Hidden = text.Length == 0; });
        Bind(nameof(_assistant.Suggestions), vm => vm.Suggestions, ShowSuggestions);
        Bind(nameof(_assistant.StatusText), vm => vm.StatusText, text => { _status.Text = text; _status.Hidden = text.Length == 0; });
        Bind(nameof(_assistant.HasConflict), vm => vm.HasConflict, value => { _status.TextColor = value ? WinoStyle.Critical : WinoStyle.SecondaryText; ShowSelection(); });
        Bind(nameof(_assistant.Hours), vm => vm.Hours, _timeline.SetHours);
        Bind(nameof(_assistant.Rows), vm => vm.Rows, rows => { _timeline.SetRows(rows); _timelineCard.Hidden = rows.Count == 0; });
        Bind(nameof(_assistant.SelectionStart), vm => vm.SelectionStart, _ => ShowSelection());
        Bind(nameof(_assistant.SelectionLength), vm => vm.SelectionLength, _ => ShowSelection());
        Bind(nameof(_assistant.SelectionText), vm => vm.SelectionText, _ => ShowSelection());
        Bind(nameof(_assistant.SharedCalendars), vm => vm.SharedCalendars, ShowSharedCalendars);
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        if (!_assistant.IsOpen) _assistant.ToggleCommand.Execute(null);
    }

    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        if (!IsMovingFromParentViewController && NavigationController is not { IsBeingDismissed: true }) return;
        if (_assistant.IsOpen) _assistant.ToggleCommand.Execute(null);
        _bindings.Dispose();
    }

    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        double width = _content.Bounds.Width;
        if (width <= 0) return;
        // Four in a row or two by two; three would leave one alone.
        int columns = width >= 4 * SuggestionWidth + 3 * 8 ? 4 : 2;
        if (columns == _columns) return;
        _columns = columns;
        ArrangeSuggestions();
    }

    /// <summary>Closes the page from outside (the composer closing with it on screen).</summary>
    public void Release()
    {
        if (_assistant.IsOpen) _assistant.ToggleCommand.Execute(null);
        _bindings.Dispose();
    }

    private void Bind<TValue>(string property, Func<SchedulingAssistantViewModel, TValue> read, Action<TValue> apply)
        => _bindings.Own(new PropertyBinding<SchedulingAssistantViewModel, TValue>(_assistant, property, read, apply, _dispatcher, _error));

    private void BindSelected<TItem>(BindingScope scope, TItem item, Func<TItem, bool> read, ChoiceView view) where TItem : INotifyPropertyChanged
        => scope.Own(new PropertyBinding<TItem, bool>(item, "IsSelected", read, value => view.IsSelected = value, _dispatcher, _error));

    private void ShowSelection()
        => _timeline.SetSelection(_assistant.SelectionStart, _assistant.SelectionLength, _assistant.SelectionText, _assistant.HasConflict);

    private void ShowDays(List<SchedulingDayViewModel> days)
    {
        if (_bindings.IsDisposed) return;
        _dayBindings?.Dispose();
        _dayBindings = _bindings.Own(new BindingScope());
        Clear(_days);

        foreach (var day in days)
        {
            var name = WinoStyle.Label(day.DayName, WinoStyle.Fixed(12, UIFontWeight.Medium), WinoStyle.SecondaryText);
            var number = WinoStyle.Label(day.DayNumber, WinoStyle.Fixed(17, UIFontWeight.Semibold));
            name.TextAlignment = number.TextAlignment = UITextAlignment.Center;
            name.AdjustsFontSizeToFitWidth = true;
            name.MinimumScaleFactor = 0.7f;
            var text = WinoLayout.VStack(1, name, number);
            text.Alignment = UIStackViewAlignment.Fill;
            var view = new ChoiceView([name, number]) { Enabled = day.IsEnabled, AccessibilityLabel = day.FullDateText };
            Center(text, view, fill: true);
            view.HeightAnchor.ConstraintEqualTo((nfloat)DayHeight).Active = true;
            view.PrimaryActionTriggered += (_, _) => _assistant.PickDayCommand.Execute(day);
            BindSelected(_dayBindings, day, item => item.IsSelected, view);
            _days.AddArrangedSubview(view);
        }
    }

    private void ShowSuggestions(List<SchedulingSuggestionViewModel> suggestions)
    {
        if (_bindings.IsDisposed) return;
        _suggestionBindings?.Dispose();
        _suggestionBindings = _bindings.Own(new BindingScope());
        _suggestionCards.Clear();

        foreach (var suggestion in suggestions)
        {
            var label = WinoStyle.Label(suggestion.Label, WinoStyle.CaptionStrong);
            var time = WinoStyle.Label(suggestion.TimeText, WinoStyle.Scaled(15, UIFontWeight.Semibold));
            time.AdjustsFontSizeToFitWidth = true;
            time.MinimumScaleFactor = 0.8f;
            var date = WinoStyle.Label(suggestion.DateText, WinoStyle.Description);
            var labels = new List<UILabel> { label, time, date };
            if (suggestion.HasDetailText) labels.Add(WinoStyle.Label(suggestion.DetailText, WinoStyle.Caption, WinoStyle.SecondaryText, 2));
            foreach (var field in labels)
            {
                field.SetContentCompressionResistancePriority(1, UILayoutConstraintAxis.Horizontal);
                field.LineBreakMode = UILineBreakMode.TailTruncation;
            }

            var text = WinoLayout.VStack(2, labels.ToArray());
            text.Alignment = UIStackViewAlignment.Fill;
            text.UserInteractionEnabled = false;
            var card = new ChoiceView(labels, label) { AccessibilityLabel = suggestion.AutomationName };
            card.AddSubview(text);
            NSLayoutConstraint.ActivateConstraints(
            [
                text.LeadingAnchor.ConstraintEqualTo(card.LeadingAnchor, 12),
                text.TrailingAnchor.ConstraintEqualTo(card.TrailingAnchor, -12),
                text.TopAnchor.ConstraintEqualTo(card.TopAnchor, 10),
                text.BottomAnchor.ConstraintLessThanOrEqualTo(card.BottomAnchor, -10)
            ]);
            var fit = text.BottomAnchor.ConstraintEqualTo(card.BottomAnchor, -10);
            fit.Priority = 250;
            fit.Active = true;
            card.PrimaryActionTriggered += (_, _) => _assistant.PickSuggestionCommand.Execute(suggestion);
            BindSelected(_suggestionBindings, suggestion, item => item.IsSelected, card);
            _suggestionCards.Add(card);
        }
        ArrangeSuggestions();
    }

    private void ArrangeSuggestions()
    {
        foreach (var row in _suggestions.ArrangedSubviews.OfType<UIStackView>()) Clear(row);
        Clear(_suggestions);
        _suggestions.Hidden = _suggestionCards.Count == 0;

        foreach (var cards in _suggestionCards.Chunk(_columns))
        {
            var row = WinoLayout.HStack(8, cards);
            row.Distribution = UIStackViewDistribution.FillEqually;
            row.Alignment = UIStackViewAlignment.Fill;
            // One card alone keeps the width it has in a full row.
            for (int index = cards.Length; index < _columns; index++) row.AddArrangedSubview(new UIView { TranslatesAutoresizingMaskIntoConstraints = false });
            _suggestions.AddArrangedSubview(row);
        }
    }

    private void ShowSharedCalendars(List<SchedulingSharedCalendarViewModel> calendars)
    {
        if (_bindings.IsDisposed) return;
        _sharedBindings?.Dispose();
        _sharedBindings = _bindings.Own(new BindingScope());
        Clear(_sharedList);
        _sharedSection.Hidden = calendars.Count == 0;

        foreach (var calendar in calendars)
        {
            var dot = new WinoSurfaceView { Fill = WinoStyle.FromHexString(calendar.ColorHex) ?? WinoStyle.Accent, CornerRadius = 6, TranslatesAutoresizingMaskIntoConstraints = false };
            WinoLayout.Size(dot, 12, 12);
            var name = WinoStyle.Label(calendar.Name, WinoStyle.Body);
            name.LineBreakMode = UILineBreakMode.TailTruncation;
            var text = WinoLayout.VStack(1, name);
            text.Alignment = UIStackViewAlignment.Fill;
            if (calendar.HasOwner) text.AddArrangedSubview(WinoStyle.Label(calendar.OwnerAddress, WinoStyle.Caption, WinoStyle.SecondaryText));
            text.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
            text.SetContentCompressionResistancePriority(250, UILayoutConstraintAxis.Horizontal);
            var toggle = new UISwitch { TranslatesAutoresizingMaskIntoConstraints = false };
            toggle.SetContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
            toggle.AccessibilityLabel = calendar.HasOwner ? $"{calendar.Name}, {calendar.OwnerAddress}" : calendar.Name;
            toggle.ValueChanged += (_, _) => calendar.IsShown = toggle.On;
            _sharedBindings.Own(new PropertyBinding<SchedulingSharedCalendarViewModel, bool>(calendar, nameof(calendar.IsShown), item => item.IsShown,
                value => toggle.On = value, _dispatcher, _error));

            var line = WinoLayout.HStack(12, dot, text, toggle);
            line.Alignment = UIStackViewAlignment.Center;
            var row = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
            WinoLayout.Fill(line, row, 8, 16, 8, 16);
            row.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)(WinoStyle.MinimumHitTarget + 4)).Active = true;
            if (_sharedList.ArrangedSubviews.Length > 0)
            {
                var rule = new WinoSeparator { TranslatesAutoresizingMaskIntoConstraints = false };
                row.AddSubview(rule);
                NSLayoutConstraint.ActivateConstraints(
                [
                    rule.TopAnchor.ConstraintEqualTo(row.TopAnchor),
                    rule.LeadingAnchor.ConstraintEqualTo(row.LeadingAnchor, 40),
                    rule.TrailingAnchor.ConstraintEqualTo(row.TrailingAnchor)
                ]);
            }
            _sharedList.AddArrangedSubview(row);
        }
    }

    private static ChoiceView Arrow(WinoIconGlyph glyph, string name)
    {
        var icon = new WinoIconView(glyph, 18, WinoStyle.PrimaryText) { TranslatesAutoresizingMaskIntoConstraints = false, UserInteractionEnabled = false };
        WinoLayout.Size(icon, 20, 20);
        var view = new ChoiceView([]) { AccessibilityLabel = name };
        Center(icon, view, fill: false);
        NSLayoutConstraint.ActivateConstraints(
        [
            view.HeightAnchor.ConstraintEqualTo((nfloat)DayHeight),
            view.WidthAnchor.ConstraintEqualTo((nfloat)WinoStyle.MinimumHitTarget)
        ]);
        return view;
    }

    private static void Center(UIView child, UIView parent, bool fill)
    {
        child.TranslatesAutoresizingMaskIntoConstraints = false;
        parent.AddSubview(child);
        NSLayoutConstraint.ActivateConstraints(
        [
            child.CenterXAnchor.ConstraintEqualTo(parent.CenterXAnchor),
            child.CenterYAnchor.ConstraintEqualTo(parent.CenterYAnchor)
        ]);
        if (fill)
        {
            child.LeadingAnchor.ConstraintGreaterThanOrEqualTo(parent.LeadingAnchor, 2).Active = true;
            child.TrailingAnchor.ConstraintLessThanOrEqualTo(parent.TrailingAnchor, -2).Active = true;
        }
    }

    private static void Clear(UIStackView stack)
    {
        foreach (var view in stack.ArrangedSubviews.ToArray()) { stack.RemoveArrangedSubview(view); view.RemoveFromSuperview(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bindings.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>A day, a week arrow or a suggested time; the chosen one is filled with the accent colour.</summary>
    private sealed class ChoiceView : UIControl
    {
        private readonly IReadOnlyList<UILabel> _labels;
        private readonly UILabel? _accentLabel;
        private readonly List<UIColor> _restColors;
        private bool _selected;

        public ChoiceView(IReadOnlyList<UILabel> labels, UILabel? accentLabel = null)
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            _labels = labels;
            _accentLabel = accentLabel;
            _restColors = labels.Select(label => label.TextColor ?? WinoStyle.PrimaryText).ToList();
            Layer.CornerRadius = 10;
            Layer.CornerCurve = CoreAnimation.CACornerCurve.Continuous;
            IsAccessibilityElement = true;
            AccessibilityTraits = UIAccessibilityTrait.Button;
            foreach (var label in labels) { label.IsAccessibilityElement = false; label.UserInteractionEnabled = false; }
            Apply();
            WinoStyle.AccentWatchers.Add(this, static view => view.Apply());
            RegisterForTraitChanges(WinoTraits.Appearance, (IUITraitEnvironment environment, UITraitCollection _) => ((ChoiceView)environment).Apply());
        }

        public bool IsSelected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                Apply();
            }
        }

        public override bool Enabled
        {
            get => base.Enabled;
            set
            {
                base.Enabled = value;
                Alpha = value ? 1 : (nfloat)0.4;
                Apply();
            }
        }

        public override bool Highlighted
        {
            get => base.Highlighted;
            set
            {
                base.Highlighted = value;
                Apply();
            }
        }

        private void Apply()
        {
            BackgroundColor = _selected ? WinoStyle.Accent : Highlighted ? WinoStyle.SelectedFill : WinoSettingsStyle.GroupFill;
            // A sheet's raised dark background matches the fill, so the outline keeps the shape visible.
            Layer.BorderWidth = _selected ? 0 : 1 / (nfloat)Math.Max(1, (double)TraitCollection.DisplayScale);
            Layer.BorderColor = WinoStyle.ZoneStroke.GetResolvedColor(TraitCollection).CGColor;
            for (int index = 0; index < _labels.Count; index++)
                _labels[index].TextColor = _selected
                    ? WinoStyle.ReadableText(WinoStyle.Accent, TraitCollection)
                    : ReferenceEquals(_labels[index], _accentLabel) ? WinoStyle.Accent : _restColors[index];
            AccessibilityTraits = _selected ? UIAccessibilityTrait.Button | UIAccessibilityTrait.Selected
                : Enabled ? UIAccessibilityTrait.Button : UIAccessibilityTrait.Button | UIAccessibilityTrait.NotEnabled;
        }
    }
}
