using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Mail.ViewModels.Calendar.Printing;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>
/// "Print calendar" (Windows CalendarPrintDialog, Mac CalendarPrintSheet) as a form sheet: layout, range (with a custom
/// From and To), what to include and colour; Cancel leading, Print trailing, Save as PDF as an action under the form.
/// The resolved range is shown under the range choice; an invalid range shows the shared validation text in red and
/// disables Print and Save as PDF.
/// </summary>
public sealed partial class UIKitDialogService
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
        => PresentAsync<CalendarPrintDialogResult?>(async presenter =>
        {
            var action = CalendarPrintAction.Print;
            var form = new FormSheet(Translator.CalendarPrint_DialogTitle, null, Translator.MailOperation_Print) { PrefersLargeDetent = true };

            var layout = new UISegmentedControl { TranslatesAutoresizingMaskIntoConstraints = false };
            layout.InsertSegment(Translator.CalendarPrint_LayoutAgenda, 0, false);
            layout.InsertSegment(Translator.CalendarTypeSelector_Month, 1, false);
            layout.SelectedSegment = defaults.Layout == CalendarPrintLayout.Month ? 1 : 0;
            layout.HeightAnchor.ConstraintGreaterThanOrEqualTo(36).Active = true;
            WinoAccessibility.Label(layout, Translator.CalendarPrint_Layout);
            form.AddRow(Translator.CalendarPrint_Layout, layout);

            var range = new FormSheetPopUp(
                [Translator.CalendarPrint_RangeCurrentView, Translator.Today, Translator.CalendarPrint_RangeThisWeek,
                    Translator.CalendarPrint_RangeThisMonth, Translator.CalendarPrint_RangeCustom],
                Math.Max(0, Array.IndexOf(CalendarPrintRangeKinds, defaults.RangeKind)));
            WinoAccessibility.Label(range, Translator.CalendarPrint_Range);
            var resolved = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText, 0);
            var from = CalendarPrintDatePicker(defaults.From, Translator.CalendarPrint_From);
            var to = CalendarPrintDatePicker(defaults.To, Translator.CalendarPrint_To);
            var custom = WinoLayout.VStack(WinoStyle.Space1, CalendarPrintDateRow(Translator.CalendarPrint_From, from), CalendarPrintDateRow(Translator.CalendarPrint_To, to));
            custom.Alignment = UIStackViewAlignment.Fill;
            var validation = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.Critical, 0);
            validation.Hidden = true;
            var rangeStack = WinoLayout.VStack(WinoStyle.Space2, range, resolved, custom, validation);
            rangeStack.Alignment = UIStackViewAlignment.Fill;
            form.AddRow(Translator.CalendarPrint_Range, rangeStack);

            var location = CalendarPrintSwitch(Translator.CalendarEventCompose_Location, defaults.IncludeLocation, out var locationRow);
            var description = CalendarPrintSwitch(Translator.CalendarPrint_IncludeDescription, defaults.IncludeDescription, out var descriptionRow);
            var declined = CalendarPrintSwitch(Translator.CalendarPrint_IncludeDeclined, defaults.IncludeDeclined, out var declinedRow);
            var color = CalendarPrintSwitch(Translator.CalendarPrint_Color, defaults.PrintInColor, out var colorRow);
            var include = WinoLayout.VStack(WinoStyle.Space2, locationRow, descriptionRow, declinedRow, colorRow);
            include.Alignment = UIStackViewAlignment.Fill;
            form.AddRow(Translator.CalendarPrint_Include, include);

            var note = WinoStyle.Label(Translator.CalendarPrint_CalendarsNote, WinoStyle.Description, WinoStyle.SecondaryText, 0);
            form.AddRow(null, note);

            var saveConfiguration = UIButtonConfiguration.GrayButtonConfiguration;
            saveConfiguration.Title = Translator.CalendarPrint_SaveAsPdf;
            var savePdf = new UIButton(UIButtonType.System) { Configuration = saveConfiguration };
            savePdf.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
            savePdf.PrimaryActionTriggered += (_, _) =>
            {
                action = CalendarPrintAction.SaveAsPdf;
                form.Close(true);
            };
            form.AddFullWidth(savePdf);

            CalendarPrintOptions CreateOptions()
            {
                var index = range.SelectedIndex;
                return new(
                    layout.SelectedSegment == 1 ? CalendarPrintLayout.Month : CalendarPrintLayout.Agenda,
                    index >= 0 && index < CalendarPrintRangeKinds.Length ? CalendarPrintRangeKinds[index] : CalendarPrintRangeKind.CurrentView,
                    CalendarPrintDate(from),
                    CalendarPrintDate(to),
                    location.On,
                    description.On,
                    declined.On,
                    color.On);
            }

            string? error = null;
            void Refresh()
            {
                var options = CreateOptions();
                var (start, end) = CalendarPrintRange.Resolve(options, context);
                var problem = CalendarPrintRange.Validate(options.Layout, start, end);
                custom.Hidden = options.RangeKind != CalendarPrintRangeKind.Custom;
                description.Enabled = options.Layout == CalendarPrintLayout.Agenda;
                descriptionRow.Alpha = description.Enabled ? 1f : 0.45f;
                resolved.Text = problem is null ? CalendarPrintRange.Describe(options.Layout, start, end, null) : string.Empty;
                resolved.Hidden = problem is not null;
                validation.Text = problem ?? string.Empty;
                validation.Hidden = problem is null;
                if (problem is not null && problem != error)
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(problem));
                error = problem;
                savePdf.Enabled = problem is null;
                form.Refresh();
            }

            form.CanConfirm = () => error is null;
            layout.ValueChanged += (_, _) => Refresh();
            range.Changed += (_, _) => Refresh();
            from.ValueChanged += (_, _) => Refresh();
            to.ValueChanged += (_, _) => Refresh();
            Refresh();

            var confirmed = await form.PresentAsync(presenter);
            return confirmed ? new CalendarPrintDialogResult(CreateOptions(), action) : null;
        }, null);

    private static UIDatePicker CalendarPrintDatePicker(DateOnly date, string label)
    {
        var picker = new UIDatePicker
        {
            Mode = UIDatePickerMode.Date,
            PreferredDatePickerStyle = UIDatePickerStyle.Compact,
            Date = (NSDate)DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Local),
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        picker.AccessibilityLabel = label;
        return picker;
    }

    private static UIView CalendarPrintDateRow(string label, UIDatePicker picker)
    {
        var caption = WinoStyle.Label(label, WinoStyle.Body, WinoStyle.PrimaryText);
        var row = WinoLayout.HStack(WinoStyle.Space3, caption, WinoLayout.Spacer(), picker);
        row.Alignment = UIStackViewAlignment.Center;
        row.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
        return row;
    }

    private static DateOnly CalendarPrintDate(UIDatePicker picker)
        => DateOnly.FromDateTime(DateTime.SpecifyKind((DateTime)picker.Date, DateTimeKind.Utc).ToLocalTime());

    private static UISwitch CalendarPrintSwitch(string label, bool on, out UIView row)
    {
        var toggle = new UISwitch { On = on, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(toggle, label);
        var caption = WinoStyle.Label(label, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        var stack = WinoLayout.HStack(WinoStyle.Space3, caption, toggle);
        stack.Alignment = UIStackViewAlignment.Center;
        WinoLayout.Priorities(toggle, UILayoutConstraintAxis.Horizontal, 750, 1000);
        row = stack;
        return toggle;
    }
}
