using System.ComponentModel;
using Android.Content;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using Google.Android.Material.CheckBox;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using Wino.Presentation.Controls;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>
/// The "Find a time" section of the event editor (Windows SchedulingAssistantView, macOS SchedulingAssistantView): the
/// week's days between two arrows, the suggested times as a row of cards that scrolls sideways, the timeline and the
/// calendars shared with the user. All rules are in <see cref="SchedulingAssistantViewModel"/>.
/// </summary>
internal sealed class SchedulingAssistantSection : LinearLayout
{
    private readonly SchedulingAssistantViewModel _assistant;
    private readonly BindingScope _bindings;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly View _previous;
    private readonly LinearLayout _days;
    private readonly TextView _notice;
    private readonly HorizontalScrollView _suggestionStrip;
    private readonly LinearLayout _suggestions;
    private readonly SchedulingTimelineView _timeline;
    private readonly LinearLayout _shared;
    private readonly LinearLayout _sharedList;
    private BindingScope? _dayBindings;
    private BindingScope? _suggestionBindings;
    private BindingScope? _sharedBindings;

    public SchedulingAssistantSection(Context context, SchedulingAssistantViewModel assistant, BindingScope bindings, IDispatcher dispatcher, Action<Exception> error) : base(context)
    {
        _assistant = assistant;
        _bindings = bindings;
        _dispatcher = dispatcher;
        _error = error;
        Orientation = Orientation.Vertical;
        ContentDescription = Translator.SchedulingAssistant_FindTime;
        int padding = WinoTokens.Px(context, Resource.Dimension.wino_space_m);
        SetPadding(padding, padding, padding, padding);
        Background = Rounded(context, WinoColors.SubtleFill(context), WinoColors.CardStroke(context), Resource.Dimension.wino_radius_large);

        var dayRow = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        dayRow.SetGravity(GravityFlags.CenterVertical);
        _previous = Arrow(context, WinoIconGlyph.ChevronLeft, Translator.SchedulingAssistant_PreviousWeek, () => _assistant.ShowPreviousWeekCommand.Execute(null));
        var next = Arrow(context, WinoIconGlyph.ChevronRight, Translator.SchedulingAssistant_NextWeek, () => _assistant.ShowNextWeekCommand.Execute(null));
        _days = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        dayRow.AddView(_previous);
        _days.SetMinimumHeight(WinoTokens.Px(context, Resource.Dimension.wino_scheduling_day_height));
        dayRow.AddView(_days, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        dayRow.AddView(next);
        AddView(dayRow, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _notice = WinoTokens.Style(new TextView(context) { Visibility = ViewStates.Gone }, WinoTextStyle.BodySecondary);
        AddView(_notice, Spaced(context));

        _suggestions = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        _suggestionStrip = new HorizontalScrollView(context) { HorizontalScrollBarEnabled = false, Visibility = ViewStates.Gone };
        _suggestionStrip.AddView(_suggestions, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        AddView(_suggestionStrip, Spaced(context));

        _timeline = new SchedulingTimelineView(context) { Moved = _assistant.MoveTo, Stepped = _assistant.MoveBySteps };
        AddView(_timeline, Spaced(context));

        _shared = new LinearLayout(context) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        var header = WinoTokens.Style(new TextView(context) { Text = Translator.SchedulingAssistant_SharedWithYou }, WinoTextStyle.BodyStrong);
        header.SetPadding(0, WinoTokens.Px(context, Resource.Dimension.wino_space_s), 0, 0);
        _shared.AddView(header);
        _sharedList = new LinearLayout(context) { Orientation = Orientation.Vertical };
        _shared.AddView(_sharedList);
        AddView(_shared, Spaced(context));

        Bind(nameof(_assistant.CanShowPreviousWeek), vm => vm.CanShowPreviousWeek, value => { _previous.Enabled = value; _previous.Alpha = value ? 1f : 0.38f; });
        Bind(nameof(_assistant.Days), vm => vm.Days, ShowDays);
        Bind(nameof(_assistant.NoticeText), vm => vm.NoticeText, text => { _notice.Text = text; _notice.Visibility = text.Length == 0 ? ViewStates.Gone : ViewStates.Visible; });
        Bind(nameof(_assistant.Suggestions), vm => vm.Suggestions, ShowSuggestions);
        Bind(nameof(_assistant.Hours), vm => vm.Hours, _timeline.SetHours);
        Bind(nameof(_assistant.Rows), vm => vm.Rows, rows => { _timeline.SetRows(rows); _timeline.Visibility = rows.Count == 0 ? ViewStates.Gone : ViewStates.Visible; });
        Bind(nameof(_assistant.SelectionStart), vm => vm.SelectionStart, _ => ShowSelection());
        Bind(nameof(_assistant.SelectionLength), vm => vm.SelectionLength, _ => ShowSelection());
        Bind(nameof(_assistant.SelectionText), vm => vm.SelectionText, _ => ShowSelection());
        Bind(nameof(_assistant.HasConflict), vm => vm.HasConflict, _ => ShowSelection());
        Bind(nameof(_assistant.SharedCalendars), vm => vm.SharedCalendars, ShowSharedCalendars);
    }

    private void Bind<TValue>(string property, Func<SchedulingAssistantViewModel, TValue> read, Action<TValue> apply)
        => _bindings.Own(new PropertyBinding<SchedulingAssistantViewModel, TValue>(_assistant, property, read, apply, _dispatcher, _error));

    private void BindSelected<TItem>(BindingScope scope, TItem item, Func<TItem, bool> read, ChoiceTile tile) where TItem : INotifyPropertyChanged
        => scope.Own(new PropertyBinding<TItem, bool>(item, "IsSelected", read, value => tile.IsChosen = value, _dispatcher, _error));

    private void ShowSelection()
        => _timeline.SetSelection(_assistant.SelectionStart, _assistant.SelectionLength, _assistant.SelectionText, _assistant.HasConflict);

    private void ShowDays(List<SchedulingDayViewModel> days)
    {
        var context = Context!;
        _dayBindings?.Dispose();
        _dayBindings = _bindings.Own(new BindingScope());
        _days.RemoveAllViews();
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_2xs);

        foreach (var day in days)
        {
            var name = WinoTokens.Style(new TextView(context) { Text = day.DayName, Gravity = GravityFlags.Center }, WinoTextStyle.Caption);
            var number = WinoTokens.Style(new TextView(context) { Text = day.DayNumber, Gravity = GravityFlags.Center }, WinoTextStyle.BodyLargeStrong);
            name.SetMaxLines(1);
            number.SetSingleLine(true);
            // Seven days share the row: with large text the day name shrinks to fit instead of losing letters.
            int smallest = (int)global::Android.Util.TypedValue.ApplyDimension(global::Android.Util.ComplexUnitType.Sp, 9, context.Resources!.DisplayMetrics);
            if (name.TextSize > smallest)
                AndroidX.Core.Widget.TextViewCompat.SetAutoSizeTextTypeUniformWithConfiguration(name, smallest, (int)name.TextSize, 1, (int)global::Android.Util.ComplexUnitType.Px);
            var tile = new ChoiceTile(context, [name, number], null) { ContentDescription = day.FullDateText, Enabled = day.IsEnabled };
            tile.SetGravity(GravityFlags.Center);
            tile.AddView(name, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            tile.AddView(number);
            if (!day.IsEnabled) tile.Alpha = 0.38f;
            tile.Click += (_, _) => _assistant.PickDayCommand.Execute(day);
            BindSelected(_dayBindings, day, item => item.IsSelected, tile);
            _days.AddView(tile, new LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1) { MarginStart = gap, MarginEnd = gap });
        }
    }

    private void ShowSuggestions(List<SchedulingSuggestionViewModel> suggestions)
    {
        var context = Context!;
        _suggestionBindings?.Dispose();
        _suggestionBindings = _bindings.Own(new BindingScope());
        _suggestions.RemoveAllViews();
        _suggestionStrip.Visibility = suggestions.Count == 0 ? ViewStates.Gone : ViewStates.Visible;
        int width = WinoTokens.Px(context, Resource.Dimension.wino_scheduling_suggestion_width);
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_s);
        int padding = WinoTokens.Px(context, Resource.Dimension.wino_space_m);

        foreach (var suggestion in suggestions)
        {
            var label = WinoTokens.Style(new TextView(context) { Text = suggestion.Label }, WinoTextStyle.CaptionStrong);
            var time = WinoTokens.Style(new TextView(context) { Text = suggestion.TimeText }, WinoTextStyle.BodyStrong);
            var date = WinoTokens.Style(new TextView(context) { Text = suggestion.DateText }, WinoTextStyle.Body);
            var labels = new List<TextView> { label, time, date };
            if (suggestion.HasDetailText)
            {
                var detail = WinoTokens.Style(new TextView(context) { Text = suggestion.DetailText }, WinoTextStyle.Caption);
                detail.SetTextColor(WinoColors.SecondaryText(context));
                detail.SetMaxLines(2);
                detail.Ellipsize = TextUtils.TruncateAt.End;
                labels.Add(detail);
            }
            foreach (var field in labels.Take(3)) { field.SetSingleLine(true); field.Ellipsize = TextUtils.TruncateAt.End; }

            var card = new ChoiceTile(context, labels, label) { ContentDescription = suggestion.AutomationName };
            card.SetMinimumWidth(width);
            card.SetPadding(padding, gap, padding, gap);
            foreach (var field in labels) card.AddView(field);
            card.Click += (_, _) => _assistant.PickSuggestionCommand.Execute(suggestion);
            BindSelected(_suggestionBindings, suggestion, item => item.IsSelected, card);
            _suggestions.AddView(card, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent) { MarginEnd = gap });
        }
        _suggestionStrip.ScrollTo(0, 0);
    }

    private void ShowSharedCalendars(List<SchedulingSharedCalendarViewModel> calendars)
    {
        var context = Context!;
        _sharedBindings?.Dispose();
        _sharedBindings = _bindings.Own(new BindingScope());
        _sharedList.RemoveAllViews();
        _shared.Visibility = calendars.Count == 0 ? ViewStates.Gone : ViewStates.Visible;

        foreach (var calendar in calendars)
        {
            var box = new MaterialCheckBox(context) { Text = calendar.HasOwner ? $"{calendar.Name}\n{calendar.OwnerAddress}" : calendar.Name };
            WinoMaterialAccent.Tint(box);
            if (WinoColors.FromHexString(calendar.ColorHex) is { } color)
                box.ButtonTintList = global::Android.Content.Res.ColorStateList.ValueOf(color);
            box.ContentDescription = calendar.HasOwner ? $"{calendar.Name}, {calendar.OwnerAddress}" : calendar.Name;
            box.CheckedChange += (_, args) => { if (calendar.IsShown != args.IsChecked) calendar.IsShown = args.IsChecked; };
            _sharedBindings.Own(new PropertyBinding<SchedulingSharedCalendarViewModel, bool>(calendar, nameof(calendar.IsShown), item => item.IsShown,
                value => box.Checked = value, _dispatcher, _error));
            _sharedList.AddView(box, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
    }

    private static View Arrow(Context context, WinoIconGlyph glyph, string name, Action click)
    {
        var view = new WinoIconView(context)
        {
            Icon = glyph,
            GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_m),
            Gravity = GravityFlags.Center,
            ContentDescription = name,
            Clickable = true,
            Focusable = true
        };
        view.SetTextColor(WinoColors.PrimaryText(context));
        view.SetBackgroundResource(Shell.ShellViews.BorderlessRipple(context));
        view.Click += (_, _) => click();
        view.LayoutParameters = new LayoutParams(WinoTokens.Px(context, Resource.Dimension.wino_scheduling_arrow_width), WinoTokens.Px(context, Resource.Dimension.wino_scheduling_day_height));
        if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.O) view.TooltipText = name;
        return view;
    }

    private static LayoutParams Spaced(Context context) => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
    {
        TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_m)
    };

    private static GradientDrawable Rounded(Context context, global::Android.Graphics.Color fill, global::Android.Graphics.Color? stroke, int radius)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(fill);
        drawable.SetCornerRadius(WinoTokens.PxF(context, radius));
        if (stroke is { } color) drawable.SetStroke(WinoTokens.Px(context, Resource.Dimension.wino_calendar_grid_stroke), color);
        return drawable;
    }

    /// <summary>A day, or a suggested time: the chosen one is filled with the accent colour.</summary>
    private sealed class ChoiceTile : LinearLayout
    {
        private readonly IReadOnlyList<TextView> _labels;
        private readonly TextView? _accentLabel;

        public ChoiceTile(Context context, IReadOnlyList<TextView> labels, TextView? accentLabel) : base(context)
        {
            _labels = labels;
            _accentLabel = accentLabel;
            Orientation = Orientation.Vertical;
            Clickable = true;
            Focusable = true;
            foreach (var label in labels) label.ImportantForAccessibility = ImportantForAccessibility.No;
            Apply();
        }

        public bool IsChosen
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                Selected = value;
                Apply();
            }
        }

        private void Apply()
        {
            var context = Context!;
            var fill = IsChosen ? WinoColors.Accent(context) : WinoColors.CardFill(context);
            var background = Rounded(context, fill, IsChosen ? null : WinoColors.CardStroke(context), Resource.Dimension.wino_radius_medium);
            var mask = Rounded(context, global::Android.Graphics.Color.White, null, Resource.Dimension.wino_radius_medium);
            Background = new RippleDrawable(global::Android.Content.Res.ColorStateList.ValueOf(WinoColors.WithAlpha(WinoColors.PrimaryText(context), 0.12)), background, mask);
            foreach (var label in _labels)
                label.SetTextColor(IsChosen
                    ? WinoColors.OnAccent(context)
                    : ReferenceEquals(label, _accentLabel) ? WinoColors.AccentText(context)
                    : label == _labels.LastOrDefault() && _labels.Count > 3 ? WinoColors.SecondaryText(context) : WinoColors.PrimaryText(context));
        }
    }
}
