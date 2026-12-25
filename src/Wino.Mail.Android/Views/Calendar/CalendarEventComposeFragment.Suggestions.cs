using Android.Content;
using Android.Text;
using Android.Views;
using Android.Widget;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>
/// Past events under the title of a new event and past locations under the location (#1291; Windows
/// CalendarEventComposePage AutoSuggestBoxes). Picking a past event fills its details through the ViewModel.
/// </summary>
public sealed partial class CalendarEventComposeFragment
{
    private static readonly TimeSpan SuggestionDelay = TimeSpan.FromMilliseconds(150);

    private ListPopupWindow? _titlePopup;
    private ListPopupWindow? _locationPopup;
    private EditText? _notes;
    private bool _settingText;
    private bool _notesFollowSuggestions;
    private int _titleQuery;
    private int _locationQuery;
    private List<CalendarEventTitleSuggestion> _titleSuggestions = [];
    private List<string> _locationSuggestions = [];

    private void SetTextQuietly(EditText field, string text)
    {
        _settingText = true;
        try { field.Text = text; }
        finally { _settingText = false; }
    }

    private void AttachTitleSuggestions(Context context, CalendarEventComposePageViewModel viewModel, EditText title)
    {
        // The full-screen landscape keyboard would hide the list.
        title.ImeOptions |= (global::Android.Views.InputMethods.ImeAction)global::Android.Views.InputMethods.ImeFlags.NoExtractUi;
        title.AfterTextChanged += async (_, _) =>
        {
            if (_settingText || !title.HasFocus) return;
            var text = title.Text ?? string.Empty;
            var query = ++_titleQuery;
            await Task.Delay(SuggestionDelay);
            if (query != _titleQuery || View is null) return;
            List<CalendarEventTitleSuggestion> suggestions;
            try { suggestions = await viewModel.SuggestTitlesAsync(text); }
            catch (Exception exception) { ReportError(exception); return; }
            // A newer keystroke owns the list.
            if (query != _titleQuery || View is null || title.Text != text) return;
            if (suggestions.Count == 0) { Dismiss(_titlePopup); return; }

            _titleSuggestions = suggestions;
            var popup = _titlePopup ??= CreatePopup(context, title, position => ChooseTitle(viewModel, title, position));
            popup.SetAdapter(new SuggestionAdapter(context, suggestions.ConvertAll(item => (item.Title, item.HasDetailText ? item.DetailText : null))));
            ShowSuggestions(popup, title);
        };
        title.FocusChange += (_, args) => { if (!args.HasFocus) Dismiss(_titlePopup); };
    }

    private void AttachLocationSuggestions(Context context, CalendarEventComposePageViewModel viewModel, EditText location)
    {
        // The full-screen landscape keyboard would hide the list.
        location.ImeOptions |= (global::Android.Views.InputMethods.ImeAction)global::Android.Views.InputMethods.ImeFlags.NoExtractUi;
        location.AfterTextChanged += async (_, _) =>
        {
            if (_settingText || !location.HasFocus) return;
            var text = location.Text ?? string.Empty;
            var query = ++_locationQuery;
            await Task.Delay(SuggestionDelay);
            if (query != _locationQuery || View is null) return;
            List<string> suggestions;
            try { suggestions = await viewModel.SuggestLocationsAsync(text); }
            catch (Exception exception) { ReportError(exception); return; }
            if (query != _locationQuery || View is null || location.Text != text) return;
            if (suggestions.Count == 0) { Dismiss(_locationPopup); return; }

            _locationSuggestions = suggestions;
            var popup = _locationPopup ??= CreatePopup(context, location, position => ChooseLocation(viewModel, location, position));
            popup.SetAdapter(new SuggestionAdapter(context, suggestions.ConvertAll(item => (item, (string?)null))));
            ShowSuggestions(popup, location);
        };
        location.FocusChange += (_, args) => { if (!args.HasFocus) Dismiss(_locationPopup); };
    }

    private async void ChooseTitle(CalendarEventComposePageViewModel viewModel, EditText title, int position)
    {
        Dismiss(_titlePopup);
        if (position < 0 || position >= _titleSuggestions.Count) return;
        _titleQuery++;
        try { await viewModel.ApplyTitleSuggestionAsync(_titleSuggestions[position]); }
        catch (Exception exception) { ReportError(exception); }
        title.SetSelection(title.Text?.Length ?? 0);
    }

    private void ChooseLocation(CalendarEventComposePageViewModel viewModel, EditText location, int position)
    {
        Dismiss(_locationPopup);
        if (position < 0 || position >= _locationSuggestions.Count) return;
        _locationQuery++;
        var chosen = _locationSuggestions[position];
        SetTextQuietly(location, chosen);
        viewModel.Location = chosen;
        location.SetSelection(location.Text?.Length ?? 0);
    }

    /// <summary>
    /// A suggestion's notes replace notes that are still as the page opened them (empty, or a previous suggestion's);
    /// notes the user wrote stay.
    /// </summary>
    private Task ReplaceUntouchedNotesAsync(string html)
    {
        if (!_notesFollowSuggestions || _notes is null) return Task.CompletedTask;
        if (_notesEdited)
        {
            _notesFollowSuggestions = false;
            return Task.CompletedTask;
        }

        _originalNotesHtml = html ?? string.Empty;
        Entry?.State.Remove(NotesStateKey);
        var text = AndroidX.Core.Text.HtmlCompat.FromHtml(_originalNotesHtml, AndroidX.Core.Text.HtmlCompat.FromHtmlModeCompact)?.ToString().Trim() ?? string.Empty;
        SetTextQuietly(_notes, text);
        return Task.CompletedTask;
    }

    private void ReleaseSuggestions()
    {
        Dismiss(_titlePopup);
        Dismiss(_locationPopup);
        _titlePopup = null;
        _locationPopup = null;
        _notes = null;
    }

    private static void Dismiss(ListPopupWindow? popup)
    {
        if (popup is { IsShowing: true }) popup.Dismiss();
    }

    private static ListPopupWindow CreatePopup(Context context, View anchor, Action<int> chosen)
    {
        var popup = new ListPopupWindow(context)
        {
            AnchorView = anchor,
            // Typing continues in the field while the list shows.
            InputMethodMode = ListPopupWindowInputMethodMode.Needed,
            Modal = false,
            Width = anchor.Width
        };
        var background = new global::Android.Graphics.Drawables.GradientDrawable();
        background.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_radius_large));
        background.SetColor(WinoColors.ZoneFill(context));
        background.SetStroke(WinoTokens.Px(context, Resource.Dimension.wino_calendar_grid_stroke), WinoColors.CardStroke(context));
        popup.SetBackgroundDrawable(background);
        popup.ItemClick += (_, args) => chosen(args.Position);
        return popup;
    }

    /// <summary>A suggestion row: the title and, for a past event, its calendar, length and location.</summary>
    private sealed class SuggestionAdapter(Context context, IReadOnlyList<(string Title, string? Detail)> items) : BaseAdapter
    {
        public override int Count => items.Count;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var (titleText, detailText) = items[position];
            var row = new LinearLayout(context) { Orientation = Orientation.Vertical };
            int horizontal = WinoTokens.Px(context, Resource.Dimension.wino_space_l);
            int vertical = WinoTokens.Px(context, Resource.Dimension.wino_space_s);
            row.SetPadding(horizontal, vertical, horizontal, vertical);
            row.SetMinimumHeight(WinoTokens.Px(context, Resource.Dimension.wino_size_touch));
            row.SetGravity(GravityFlags.CenterVertical);
            var title = WinoTokens.Style(new TextView(context) { Text = titleText }, WinoTextStyle.BodyLarge);
            title.SetTextColor(WinoColors.PrimaryText(context));
            title.SetSingleLine(true);
            title.Ellipsize = TextUtils.TruncateAt.End;
            row.AddView(title);
            row.ContentDescription = titleText;
            if (!string.IsNullOrEmpty(detailText))
            {
                var detail = WinoTokens.Style(new TextView(context) { Text = detailText }, WinoTextStyle.Caption);
                detail.SetTextColor(WinoColors.SecondaryText(context));
                detail.SetSingleLine(true);
                detail.Ellipsize = TextUtils.TruncateAt.End;
                row.AddView(detail);
                row.ContentDescription = $"{titleText}, {detailText}";
            }
            return row;
        }
    }
}
