using UIKit;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Calendar;

/// <summary>
/// Past events under the title field and past places under the location field of a new event (#1291, Windows
/// AutoSuggestBox): the lists sit inside the title card, as the contact suggestions sit inside the Attendees card, and
/// fill after 150 ms. A picked title fills the event from the past one; its notes replace the notes only while the user
/// has not written any. All rules are in <see cref="CalendarEventComposePageViewModel"/>.
/// </summary>
public sealed partial class CalendarEventComposePageViewController
{
    private const int SuggestionDelayMilliseconds = 150;
    private const int SuggestionShownRows = 5;

    private readonly UIStackView _titleSuggestionList = WinoLayout.VStack(0);
    private readonly UIStackView _locationSuggestionList = WinoLayout.VStack(0);
    private UIView? _titleSuggestionRow;
    private UIView? _locationSuggestionRow;
    private int _titleSuggestionVersion;
    private int _locationSuggestionVersion;
    private bool _notesFollowSuggestions;

    private void BuildTitleSuggestions()
    {
        _titleSuggestionList.Alignment = UIStackViewAlignment.Fill;
        _titleSuggestionRow = _titleCard.AddRow(_titleSuggestionList, rule: false, minimumHeight: 0, insets: 0);
        _titleSuggestionRow.Hidden = true;
        _title.EditingChanged += (_, _) => { if (_title.MarkedTextRange is null) ScheduleTitleSuggestions(); };
        _title.EditingDidEnd += (_, _) => HideSuggestions(_titleSuggestionRow, _titleSuggestionList, ref _titleSuggestionVersion);
    }

    private void BuildLocationSuggestions()
    {
        _locationSuggestionList.Alignment = UIStackViewAlignment.Fill;
        _locationSuggestionRow = _titleCard.AddRow(_locationSuggestionList, rule: false, minimumHeight: 0, insets: 0);
        _locationSuggestionRow.Hidden = true;
        _location.EditingChanged += (_, _) => { if (_location.MarkedTextRange is null) ScheduleLocationSuggestions(); };
        _location.EditingDidEnd += (_, _) => HideSuggestions(_locationSuggestionRow, _locationSuggestionList, ref _locationSuggestionVersion);
    }

    /// <summary>Notes follow picked suggestions only in a new event opened without notes, and only until the user writes some.</summary>
    private void SetUpSuggestionNotes(CalendarEventComposeNavigationArgs? args)
    {
        _notesFollowSuggestions = args?.EditCalendarItemId is null && string.IsNullOrWhiteSpace(_originalNotesHtml);
        ViewModel.ReplaceUntouchedNotesAsync = ReplaceUntouchedNotesAsync;
    }

    private async void ScheduleTitleSuggestions()
    {
        int version = ++_titleSuggestionVersion;
        var text = _title.Text ?? string.Empty;
        try
        {
            await Task.Delay(SuggestionDelayMilliseconds);
            if (version != _titleSuggestionVersion || _released) return;
            var suggestions = await ViewModel.SuggestTitlesAsync(text);
            // A newer keystroke owns the list.
            if (version != _titleSuggestionVersion || _released || !_title.IsFirstResponder || (_title.Text ?? string.Empty) != text) return;
            ShowSuggestions(_titleSuggestionRow, _titleSuggestionList, suggestions.Take(SuggestionShownRows)
                .Select(suggestion => SuggestionRow(suggestion.Title, suggestion.HasDetailText ? suggestion.DetailText : null, () => PickTitleSuggestion(suggestion))));
        }
        catch (Exception exception) { if (!_released) ReportError(exception); }
    }

    private async void ScheduleLocationSuggestions()
    {
        int version = ++_locationSuggestionVersion;
        var text = _location.Text ?? string.Empty;
        try
        {
            await Task.Delay(SuggestionDelayMilliseconds);
            if (version != _locationSuggestionVersion || _released) return;
            var suggestions = await ViewModel.SuggestLocationsAsync(text);
            if (version != _locationSuggestionVersion || _released || !_location.IsFirstResponder || (_location.Text ?? string.Empty) != text) return;
            ShowSuggestions(_locationSuggestionRow, _locationSuggestionList, suggestions.Take(SuggestionShownRows)
                .Select(place => SuggestionRow(place, null, () => PickLocationSuggestion(place))));
        }
        catch (Exception exception) { if (!_released) ReportError(exception); }
    }

    private void PickTitleSuggestion(CalendarEventTitleSuggestion suggestion)
    {
        HideSuggestions(_titleSuggestionRow, _titleSuggestionList, ref _titleSuggestionVersion);
        _title.ResignFirstResponder();
        Observe(ViewModel.ApplyTitleSuggestionAsync(suggestion));
    }

    private void PickLocationSuggestion(string place)
    {
        HideSuggestions(_locationSuggestionRow, _locationSuggestionList, ref _locationSuggestionVersion);
        ViewModel.Location = place;
        _location.ResignFirstResponder();
    }

    private void ShowSuggestions(UIView? row, UIStackView list, IEnumerable<UIView> rows)
    {
        if (row is null) return;
        Clear(list);
        foreach (var view in rows) list.AddArrangedSubview(view);
        bool show = list.ArrangedSubviews.Length > 0;
        if (row.Hidden == show)
        {
            void Apply() { row.Hidden = !show; View?.LayoutIfNeeded(); }
            if (UIAccessibility.IsReduceMotionEnabled) Apply();
            else UIView.Animate(0.2, Apply);
        }
    }

    private static void HideSuggestions(UIView? row, UIStackView list, ref int version)
    {
        version++;
        if (row is null || row.Hidden) return;
        row.Hidden = true;
        Clear(list);
    }

    /// <summary>One suggestion: the text over an optional secondary line, the whole row a 52pt target with a hairline above it.</summary>
    private static UIView SuggestionRow(string text, string? detail, Action picked)
    {
        var control = new UIControl { TranslatesAutoresizingMaskIntoConstraints = false, IsAccessibilityElement = true, AccessibilityTraits = UIAccessibilityTrait.Button };
        control.AccessibilityLabel = detail is null ? text : $"{text}, {detail}";
        var title = WinoStyle.Label(text, WinoStyle.Body);
        title.LineBreakMode = UILineBreakMode.TailTruncation;
        var lines = WinoLayout.VStack(2, title);
        lines.Alignment = UIStackViewAlignment.Fill;
        if (detail is not null)
        {
            var second = WinoStyle.Label(detail, WinoStyle.Description, WinoStyle.SecondaryText);
            second.LineBreakMode = UILineBreakMode.TailTruncation;
            lines.AddArrangedSubview(second);
        }
        lines.UserInteractionEnabled = false;
        var icon = new WinoIconView(detail is null ? Wino.Core.Domain.Enums.WinoIconGlyph.Location : Wino.Core.Domain.Enums.WinoIconGlyph.Clock, 16, WinoStyle.SecondaryText)
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            UserInteractionEnabled = false,
            IsAccessibilityElement = false
        };
        WinoLayout.Size(icon, 20, 20);
        var line = WinoLayout.HStack(14, icon, lines);
        line.UserInteractionEnabled = false;
        WinoLayout.Fill(line, control, 8, 16, 8, 16);
        control.HeightAnchor.ConstraintGreaterThanOrEqualTo(52).Active = true;
        var rule = new Wino.Presentation.UIKit.WinoSeparator { TranslatesAutoresizingMaskIntoConstraints = false, UserInteractionEnabled = false };
        control.AddSubview(rule);
        NSLayoutConstraint.ActivateConstraints(
        [
            rule.TopAnchor.ConstraintEqualTo(control.TopAnchor),
            rule.LeadingAnchor.ConstraintEqualTo(control.LeadingAnchor, 50),
            rule.TrailingAnchor.ConstraintEqualTo(control.TrailingAnchor)
        ]);
        control.TouchDown += (_, _) => control.BackgroundColor = WinoStyle.SelectedFill;
        control.TouchUpOutside += (_, _) => control.BackgroundColor = UIColor.Clear;
        control.TouchCancel += (_, _) => control.BackgroundColor = UIColor.Clear;
        control.TouchUpInside += (_, _) => { control.BackgroundColor = UIColor.Clear; picked(); };
        return control;
    }

    private async Task ReplaceUntouchedNotesAsync(string html)
    {
        if (!_notesFollowSuggestions || !_notesReady || _notesFailed || _notesDisposed || _notesEditor is not { } editor) return;
        try
        {
            var current = await editor.GetHtmlBodyAsync();
            if (!string.Equals(current, _baselineNotesBody, StringComparison.Ordinal))
            {
                _notesFollowSuggestions = false;
                return;
            }
            var notes = html ?? string.Empty;
            await editor.RenderHtmlAsync(notes);
            var baseline = await editor.GetHtmlBodyAsync();
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                _originalNotesHtml = notes;
                _baselineNotesBody = baseline;
            });
        }
        catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException)
        {
            Serilog.Log.Debug(exception, "The event notes editor closed before a suggestion's notes were shown");
        }
    }
}
