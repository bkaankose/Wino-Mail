using Android.Widget;
using AndroidX.AppCompat.App;
using Google.Android.Material.CheckBox;
using Google.Android.Material.DatePicker;
using Google.Android.Material.RadioButton;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.Calendar.Printing;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>
/// The Print calendar dialog (Windows CalendarPrintDialog): layout, date range with the resolved days or the inline
/// range error, From and To for a custom range, what to include and colour, then Print. Saving as PDF is the system
/// print dialog's PDF printer, so there is no separate Save as PDF button.
/// </summary>
public sealed partial class AndroidDialogService
{
    private static readonly CalendarPrintRangeKind[] CalendarPrintRangeKinds =
    [
        CalendarPrintRangeKind.CurrentView,
        CalendarPrintRangeKind.Today,
        CalendarPrintRangeKind.ThisWeek,
        CalendarPrintRangeKind.ThisMonth,
        CalendarPrintRangeKind.Custom
    ];

    public Task<CalendarPrintDialogResult?> ShowCalendarPrintDialogAsync(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
        => FormAsync<CalendarPrintDialogResult?>(activity =>
        {
            var form = new AndroidFormDialog<CalendarPrintDialogResult?>(activity, Translator.CalendarPrint_DialogTitle, null, Translator.MailOperation_Print);
            var from = defaults.From;
            var to = defaults.To;

            form.Add(Caption(activity, Translator.CalendarPrint_Layout));
            var layouts = new RadioGroup(activity) { Orientation = Orientation.Horizontal };
            var agenda = new MaterialRadioButton(activity) { Id = global::Android.Views.View.GenerateViewId(), Text = Translator.CalendarPrint_LayoutAgenda };
            var month = new MaterialRadioButton(activity) { Id = global::Android.Views.View.GenerateViewId(), Text = Translator.CalendarTypeSelector_Month };
            layouts.AddView(agenda);
            layouts.AddView(month, new RadioGroup.LayoutParams(RadioGroup.LayoutParams.WrapContent, RadioGroup.LayoutParams.WrapContent)
            {
                MarginStart = WinoTokens.Px(activity, Resource.Dimension.wino_space_l)
            });
            layouts.Check(defaults.Layout == CalendarPrintLayout.Month ? month.Id : agenda.Id);
            form.Add(layouts, Resource.Dimension.wino_space_2xs);

            var range = form.AddPopUp(Translator.CalendarPrint_Range,
                [Translator.CalendarPrint_RangeCurrentView, Translator.Today, Translator.CalendarPrint_RangeThisWeek, Translator.CalendarPrint_RangeThisMonth, Translator.CalendarPrint_RangeCustom],
                Math.Max(0, Array.IndexOf(CalendarPrintRangeKinds, defaults.RangeKind)));
            var resolved = form.Add(Caption(activity, string.Empty), Resource.Dimension.wino_space_2xs);
            resolved.AccessibilityLiveRegion = global::Android.Views.AccessibilityLiveRegion.Polite;

            var custom = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            var fromButton = SettingsBinder.CreateDropdown(activity, 0);
            var toButton = SettingsBinder.CreateDropdown(activity, 0);
            custom.AddView(DateColumn(activity, Translator.CalendarPrint_From, fromButton), new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WrapContent, 1f));
            custom.AddView(DateColumn(activity, Translator.CalendarPrint_To, toButton), new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WrapContent, 1f)
            {
                MarginStart = WinoTokens.Px(activity, Resource.Dimension.wino_space_s)
            });
            form.Add(custom, Resource.Dimension.wino_space_s);

            var include = form.Add(WinoTokens.Style(new TextView(activity) { Text = Translator.CalendarPrint_Include }, WinoTextStyle.BodyStrong), Resource.Dimension.wino_space_l);
            AndroidX.Core.View.ViewCompat.SetAccessibilityHeading(include, true);
            var location = form.Add(new MaterialCheckBox(activity) { Text = Translator.CalendarEventCompose_Location, Checked = defaults.IncludeLocation }, Resource.Dimension.wino_space_hairline);
            var description = form.Add(new MaterialCheckBox(activity) { Text = Translator.CalendarPrint_IncludeDescription, Checked = defaults.IncludeDescription }, Resource.Dimension.wino_space_hairline);
            var declined = form.Add(new MaterialCheckBox(activity) { Text = Translator.CalendarPrint_IncludeDeclined, Checked = defaults.IncludeDeclined }, Resource.Dimension.wino_space_hairline);
            var color = form.Add(new MaterialCheckBox(activity) { Text = Translator.CalendarPrint_Color, Checked = defaults.PrintInColor }, Resource.Dimension.wino_space_hairline);
            form.Add(Caption(activity, Translator.CalendarPrint_CalendarsNote), Resource.Dimension.wino_space_s);

            CalendarPrintOptions Options() => new(
                month.Checked ? CalendarPrintLayout.Month : CalendarPrintLayout.Agenda,
                range.SelectedIndex >= 0 && range.SelectedIndex < CalendarPrintRangeKinds.Length ? CalendarPrintRangeKinds[range.SelectedIndex] : CalendarPrintRangeKind.CurrentView,
                from,
                to,
                location.Checked,
                description.Checked,
                declined.Checked,
                color.Checked);

            string? Error()
            {
                var options = Options();
                var (start, end) = CalendarPrintRange.Resolve(options, context);
                return CalendarPrintRange.Validate(options.Layout, start, end);
            }

            void Update()
            {
                var options = Options();
                var (start, end) = CalendarPrintRange.Resolve(options, context);
                var error = CalendarPrintRange.Validate(options.Layout, start, end);
                custom.Visibility = options.RangeKind == CalendarPrintRangeKind.Custom ? global::Android.Views.ViewStates.Visible : global::Android.Views.ViewStates.Gone;
                description.Enabled = options.Layout == CalendarPrintLayout.Agenda;
                fromButton.Text = from.ToDateTime(TimeOnly.MinValue).ToString("D");
                toButton.Text = to.ToDateTime(TimeOnly.MinValue).ToString("D");
                resolved.Text = error is null ? CalendarPrintRange.Describe(options.Layout, start, end, null) : string.Empty;
                resolved.Visibility = error is null ? global::Android.Views.ViewStates.Visible : global::Android.Views.ViewStates.Gone;
                form.ShowError(error);
                form.Refresh();
            }

            layouts.CheckedChange += (_, _) => Update();
            range.Changed += (_, _) => Update();
            fromButton.Click += (_, _) => PickCalendarPrintDate(activity, Translator.CalendarPrint_From, from, day => { from = day; Update(); });
            toButton.Click += (_, _) => PickCalendarPrintDate(activity, Translator.CalendarPrint_To, to, day => { to = day; Update(); });

            form.CanConfirm = () => Error() is null;
            form.Primary = () =>
            {
                if (Error() is { } error) form.ShowError(error);
                else form.Finish(new CalendarPrintDialogResult(Options(), CalendarPrintAction.Print));
                return Task.CompletedTask;
            };
            Update();
            return form;
        }, null);

    private static TextView Caption(AppCompatActivity activity, string text)
    {
        var caption = WinoTokens.Style(new TextView(activity) { Text = text }, WinoTextStyle.Caption);
        caption.SetTextColor(WinoColors.SecondaryText(activity));
        return caption;
    }

    private static LinearLayout DateColumn(AppCompatActivity activity, string label, Google.Android.Material.Button.MaterialButton button)
    {
        var column = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        column.AddView(Caption(activity, label));
        button.ContentDescription = label;
        column.AddView(button, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, LinearLayout.LayoutParams.WrapContent)
        {
            TopMargin = WinoTokens.Px(activity, Resource.Dimension.wino_space_2xs)
        });
        return column;
    }

    private static void PickCalendarPrintDate(AppCompatActivity activity, string title, DateOnly current, Action<DateOnly> picked)
    {
        if (activity.SupportFragmentManager is not { IsStateSaved: false } manager) return;
        // The picker works in UTC midnights.
        long selection = new DateTimeOffset(current.Year, current.Month, current.Day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var picker = MaterialDatePicker.Builder.DatePicker()
            .SetTitleText(title)
            .SetSelection(Java.Lang.Long.ValueOf(selection))
            .Build();
        picker.AddOnPositiveButtonClickListener(new SnoozeDateListener(milliseconds =>
            picked(DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime))));
        picker.Show(manager, "wino.calendar_print.date");
    }
}
