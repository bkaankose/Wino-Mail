using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Calendar.Printing;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Dialogs;

/// <summary>
/// "Print calendar" (Windows CalendarPrintDialog) as a window sheet: layout, range (with a custom From and To), what to
/// include and colour, then Print (Return), Save as PDF or Cancel (Escape). The resolved range is shown under the range
/// choice; an invalid range shows the shared validation text in red and disables Print and Save as PDF.
/// </summary>
internal sealed class CalendarPrintSheet
{
    private const double SheetWidth = 440;

    private static readonly CalendarPrintRangeKind[] RangeKinds =
    [
        CalendarPrintRangeKind.CurrentView,
        CalendarPrintRangeKind.Today,
        CalendarPrintRangeKind.ThisWeek,
        CalendarPrintRangeKind.ThisMonth,
        CalendarPrintRangeKind.Custom
    ];

    private readonly CalendarPrintRangeContext _context;
    private readonly NSWindow _sheet;
    private readonly NSButton _agenda;
    private readonly NSButton _month;
    private readonly NSPopUpButton _range;
    private readonly NSTextField _resolved;
    private readonly NSStackView _customRow;
    private readonly NSDatePicker _from;
    private readonly NSDatePicker _to;
    private readonly NSTextField _validation;
    private readonly NSButton _location;
    private readonly NSButton _description;
    private readonly NSButton _declined;
    private readonly NSButton _color;
    private readonly NSButton _print;
    private readonly NSButton _savePdf;
    private readonly NSButton _cancel;
    private Action<CalendarPrintDialogResult?>? _finish;

    public CalendarPrintSheet(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
    {
        _context = context;
        _sheet = new NSWindow(new CGRect(0, 0, SheetWidth, 400), NSWindowStyle.Titled, NSBackingStore.Buffered, false);
        _sheet.ReleaseWhenClosed(false);
        _sheet.Title = Translator.CalendarPrint_DialogTitle;

        var heading = WinoStyle.Label(Translator.CalendarPrint_DialogTitle, WinoStyle.Heading);

        _agenda = Radio(Translator.CalendarPrint_LayoutAgenda);
        _month = Radio(Translator.CalendarTypeSelector_Month);
        (defaults.Layout == CalendarPrintLayout.Month ? _month : _agenda).State = NSCellStateValue.On;
        _agenda.Activated += (_, _) => SelectLayout(_agenda);
        _month.Activated += (_, _) => SelectLayout(_month);
        var layoutRow = WinoLayout.HStack(WinoStyle.Space3, _agenda, _month);
        WinoAccessibility.Label(layoutRow, Translator.CalendarPrint_Layout);
        var layout = Section(Translator.CalendarPrint_Layout, layoutRow);

        _range = new NSPopUpButton { PullsDown = false, TranslatesAutoresizingMaskIntoConstraints = false };
        foreach (var title in new[] { Translator.CalendarPrint_RangeCurrentView, Translator.Today, Translator.CalendarPrint_RangeThisWeek,
                     Translator.CalendarPrint_RangeThisMonth, Translator.CalendarPrint_RangeCustom })
            _range.AddItem(title);
        _range.SelectItem(Math.Max(0, Array.IndexOf(RangeKinds, defaults.RangeKind)));
        _range.WidthAnchor.ConstraintGreaterThanOrEqualTo(240).Active = true;
        WinoAccessibility.Label(_range, Translator.CalendarPrint_Range);
        _range.Activated += (_, _) => Refresh();

        _resolved = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        _from = DatePicker(defaults.From, Translator.CalendarPrint_From);
        _to = DatePicker(defaults.To, Translator.CalendarPrint_To);
        _customRow = WinoLayout.HStack(WinoStyle.Space2,
            WinoStyle.Label(Translator.CalendarPrint_From, WinoStyle.Body), _from,
            WinoStyle.Label(Translator.CalendarPrint_To, WinoStyle.Body), _to);
        _customRow.SetCustomSpacing((nfloat)WinoStyle.Space4, _from);
        _validation = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.Critical, 0);
        _validation.Hidden = true;
        var rangeStack = WinoLayout.VStack(6, _range, _resolved, _customRow, _validation);
        rangeStack.Alignment = NSLayoutAttribute.Leading;
        rangeStack.DetachesHiddenViews = true;
        var range = Section(Translator.CalendarPrint_Range, rangeStack);

        _location = Check(Translator.CalendarEventCompose_Location, defaults.IncludeLocation);
        _description = Check(Translator.CalendarPrint_IncludeDescription, defaults.IncludeDescription);
        _declined = Check(Translator.CalendarPrint_IncludeDeclined, defaults.IncludeDeclined);
        _color = Check(Translator.CalendarPrint_Color, defaults.PrintInColor);
        var checks = WinoLayout.VStack(6, _location, _description, _declined, _color);
        checks.Alignment = NSLayoutAttribute.Leading;
        var include = Section(Translator.CalendarPrint_Include, checks);

        var note = WinoStyle.Label(Translator.CalendarPrint_CalendarsNote, WinoStyle.Caption, WinoStyle.SecondaryText, 0);

        _savePdf = new NSButton { Title = Translator.CalendarPrint_SaveAsPdf, BezelStyle = NSBezelStyle.Rounded };
        _cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b" };
        _print = new NSButton { Title = Translator.MailOperation_Print, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\r" };
        var buttons = WinoLayout.HStack(WinoStyle.Space2, _savePdf, WinoLayout.Spacer(), _cancel, _print);

        var stack = WinoLayout.VStack(WinoStyle.Space4, heading, layout, range, include, note, buttons);
        stack.Alignment = NSLayoutAttribute.Leading;
        stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
        foreach (var view in new NSView[] { buttons, note, range })
            view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -40).Active = true;
        foreach (var label in new[] { _resolved, _validation, note })
            label.PreferredMaxLayoutWidth = (nfloat)(SheetWidth - 40);
        stack.WidthAnchor.ConstraintEqualTo((nfloat)SheetWidth).Active = true;
        WinoLayout.Fill(stack, _sheet.ContentView!);

        Refresh();
        _sheet.SetContentSize(stack.FittingSize);
    }

    private static NSButton Radio(string title)
    {
        var button = new NSButton { Title = title, TranslatesAutoresizingMaskIntoConstraints = false };
        button.SetButtonType(NSButtonType.Radio);
        return button;
    }

    private void SelectLayout(NSButton chosen)
    {
        _agenda.State = chosen == _agenda ? NSCellStateValue.On : NSCellStateValue.Off;
        _month.State = chosen == _month ? NSCellStateValue.On : NSCellStateValue.Off;
        Refresh();
    }

    private static NSButton Check(string title, bool on)
    {
        var button = NSButton.CreateCheckbox(title, () => { });
        button.State = on ? NSCellStateValue.On : NSCellStateValue.Off;
        button.TranslatesAutoresizingMaskIntoConstraints = false;
        return button;
    }

    private NSDatePicker DatePicker(DateOnly date, string label)
    {
        var picker = new NSDatePicker
        {
            DatePickerStyle = NSDatePickerStyle.TextFieldAndStepper,
            DatePickerElements = NSDatePickerElementFlags.YearMonthDateDay,
            Bezeled = true,
            DateValue = (NSDate)DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Local),
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(picker, label);
        picker.Activated += (_, _) => Refresh();
        return picker;
    }

    private static NSStackView Section(string title, NSView content)
    {
        var section = WinoLayout.VStack(6, WinoStyle.Label(title, WinoStyle.BodyStrong), content);
        section.Alignment = NSLayoutAttribute.Leading;
        return section;
    }

    private CalendarPrintLayout Layout => _month.State == NSCellStateValue.On ? CalendarPrintLayout.Month : CalendarPrintLayout.Agenda;

    private CalendarPrintRangeKind RangeKind
        => _range.IndexOfSelectedItem is var index && index >= 0 && index < RangeKinds.Length ? RangeKinds[index] : CalendarPrintRangeKind.CurrentView;

    private static DateOnly ToDateOnly(NSDate value) => DateOnly.FromDateTime(((DateTime)value).ToLocalTime());

    private CalendarPrintOptions CreateOptions()
        => new(
            Layout,
            RangeKind,
            ToDateOnly(_from.DateValue),
            ToDateOnly(_to.DateValue),
            _location.State == NSCellStateValue.On,
            _description.State == NSCellStateValue.On,
            _declined.State == NSCellStateValue.On,
            _color.State == NSCellStateValue.On);

    private void Refresh()
    {
        var options = CreateOptions();
        var (start, end) = CalendarPrintRange.Resolve(options, _context);
        var error = CalendarPrintRange.Validate(options.Layout, start, end);

        _customRow.Hidden = options.RangeKind != CalendarPrintRangeKind.Custom;
        _description.Enabled = options.Layout == CalendarPrintLayout.Agenda;
        _resolved.StringValue = error is null ? CalendarPrintRange.Describe(options.Layout, start, end, null) : string.Empty;
        _resolved.Hidden = error is not null;
        var wasValid = _validation.Hidden;
        _validation.StringValue = error ?? string.Empty;
        _validation.Hidden = error is null;
        if (error is not null && wasValid)
            NSAccessibility.PostNotification(_validation, new NSString("AXAnnouncementRequested"),
                NSDictionary.FromObjectAndKey(new NSString(error), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
        _print.Enabled = error is null;
        _savePdf.Enabled = error is null;
        if (_sheet.ContentView?.Subviews.FirstOrDefault() is { } stack) _sheet.SetContentSize(stack.FittingSize);
    }

    /// <summary>The chosen options and action; null when the sheet was cancelled.</summary>
    public Task<CalendarPrintDialogResult?> PresentAsync(NSWindow parent)
    {
        var completion = new TaskCompletionSource<CalendarPrintDialogResult?>(TaskCreationOptions.RunContinuationsAsynchronously);

        _finish = result =>
        {
            if (!completion.TrySetResult(result)) return;
            parent.EndSheet(_sheet);
        };

        _cancel.Activated += (_, _) => _finish?.Invoke(null);
        _print.Activated += (_, _) => _finish?.Invoke(new CalendarPrintDialogResult(CreateOptions(), CalendarPrintAction.Print));
        _savePdf.Activated += (_, _) => _finish?.Invoke(new CalendarPrintDialogResult(CreateOptions(), CalendarPrintAction.SaveAsPdf));

        _sheet.InitialFirstResponder = _range;

        NSObject? closing = null;
        closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => _finish?.Invoke(null), parent);
        parent.BeginSheet(_sheet, _ =>
        {
            if (closing is not null) { NSNotificationCenter.DefaultCenter.RemoveObserver(closing); closing.Dispose(); closing = null; }
            completion.TrySetResult(null);
            _finish = null;
            _sheet.Dispose();
        });
        return completion.Task;
    }
}
