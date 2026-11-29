using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Controls.Linux.Calendar;
using Wino.Mail.ViewModels.Calendar.Printing;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// The Print calendar dialog (Windows CalendarPrintDialog): layout, date range with the resolved range under it, From
/// and To for a custom range, what to include, and whether to print it or save it as PDF. Print and Save as PDF are
/// insensitive while the range cannot be printed; the reason shows under the range. Cancel, Escape and a closing owner
/// return null.
/// </summary>
internal sealed class CalendarPrintDialog
{
    private const int ContentWidth = 460;

    private static readonly CalendarPrintRangeKind[] RangeKinds =
    [
        CalendarPrintRangeKind.CurrentView,
        CalendarPrintRangeKind.Today,
        CalendarPrintRangeKind.ThisWeek,
        CalendarPrintRangeKind.ThisMonth,
        CalendarPrintRangeKind.Custom
    ];

    private readonly CalendarPrintRangeContext _context;
    private readonly FormDialog _form = new(Translator.CalendarPrint_DialogTitle, null, Translator.MailOperation_Print);
    private readonly Gtk.Button _savePdf;
    private readonly Gtk.CheckButton _agenda = Gtk.CheckButton.New();
    private readonly Gtk.CheckButton _month = Gtk.CheckButton.New();
    private readonly Adw.ComboRow _range = Adw.ComboRow.New();
    private readonly DateRow _from;
    private readonly DateRow _to;
    private readonly Gtk.Label _validation = Gtk.Label.New(string.Empty);
    private readonly Gtk.CheckButton _location = Gtk.CheckButton.New();
    private readonly Gtk.CheckButton _description = Gtk.CheckButton.New();
    private readonly Gtk.CheckButton _declined = Gtk.CheckButton.New();
    private readonly Gtk.CheckButton _color = Gtk.CheckButton.New();
    private readonly Adw.ActionRow _descriptionRow;
    private CalendarPrintAction _action = CalendarPrintAction.Print;
    private string? _error;
    private bool _ready;

    private CalendarPrintDialog(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
    {
        _context = context;
        _form.ContentWidth = ContentWidth;
        _savePdf = _form.AddSecondaryButton(Translator.CalendarPrint_SaveAsPdf);
        WinoA11y.Rename(_savePdf, Translator.CalendarPrint_SaveAsPdf);

        var layout = _form.AddGroup(Translator.CalendarPrint_Layout);
        _month.SetGroup(_agenda);
        layout.Add(CheckRow(Translator.CalendarPrint_LayoutAgenda, _agenda));
        layout.Add(CheckRow(Translator.CalendarTypeSelector_Month, _month));

        var range = _form.AddGroup();
        _range.SetUseMarkup(false);
        _range.SetTitle(Translator.CalendarPrint_Range);
        _range.SetModel(Gtk.StringList.New(
        [
            Translator.CalendarPrint_RangeCurrentView,
            Translator.Today,
            Translator.CalendarPrint_RangeThisWeek,
            Translator.CalendarPrint_RangeThisMonth,
            Translator.CalendarPrint_RangeCustom
        ]));
        WinoA11y.Label(_range, Translator.CalendarPrint_Range);
        var firstDay = context.FirstDayOfWeek;
        _from = new DateRow(Translator.CalendarPrint_From, firstDay);
        _to = new DateRow(Translator.CalendarPrint_To, firstDay);
        range.Add(_range);
        range.Add(_from.Row);
        range.Add(_to.Row);
        _validation.SetXalign(0);
        _validation.SetWrap(true);
        _validation.AddCssClass("error");
        _validation.AddCssClass("caption");
        _validation.SetMarginTop(6);
        _validation.SetVisible(false);
        _form.Add(_validation);

        var include = _form.AddGroup(Translator.CalendarPrint_Include);
        include.Add(CheckRow(Translator.CalendarEventCompose_Location, _location));
        _descriptionRow = CheckRow(Translator.CalendarPrint_IncludeDescription, _description);
        include.Add(_descriptionRow);
        include.Add(CheckRow(Translator.CalendarPrint_IncludeDeclined, _declined));
        include.Add(CheckRow(Translator.CalendarPrint_Color, _color));

        var note = Gtk.Label.New(Translator.CalendarPrint_CalendarsNote);
        note.SetXalign(0);
        note.SetWrap(true);
        note.AddCssClass("dim-label");
        note.AddCssClass("caption");
        _form.Add(note);

        (defaults.Layout == CalendarPrintLayout.Month ? _month : _agenda).SetActive(true);
        _range.SetSelected((uint)Math.Max(0, Array.IndexOf(RangeKinds, defaults.RangeKind)));
        _from.Date = defaults.From;
        _to.Date = defaults.To;
        _location.SetActive(defaults.IncludeLocation);
        _description.SetActive(defaults.IncludeDescription);
        _declined.SetActive(defaults.IncludeDeclined);
        _color.SetActive(defaults.PrintInColor);

        _form.CanConfirm = () => _error is null;
        _form.Own(GtkSignals.OnNotify(_month, "active", Refresh));
        _form.Own(GtkSignals.OnNotify(_range, "selected", Refresh));
        _from.Changed += Refresh;
        _to.Changed += Refresh;
        _form.Own(_from);
        _form.Own(_to);
        _form.Own(GtkSignals.OnClicked(_savePdf, () =>
        {
            if (_error is not null) return;
            _action = CalendarPrintAction.SaveAsPdf;
            _form.Close(true);
        }));

        _ready = true;
        Refresh();
        _form.SetInitialFocus(_range);
    }

#if DEBUG
    private static CalendarPrintDialog? _current;
#endif

    public static async Task<CalendarPrintDialogResult?> ShowAsync(Gtk.Widget owner, CalendarPrintOptions defaults, CalendarPrintRangeContext context)
    {
        var dialog = new CalendarPrintDialog(defaults, context);
#if DEBUG
        _current = dialog;
#endif
        try
        {
            return await dialog._form.PresentAsync(owner) ? new CalendarPrintDialogResult(dialog.CreateOptions(), dialog._action) : null;
        }
        finally
        {
#if DEBUG
            if (ReferenceEquals(_current, dialog)) _current = null;
#endif
        }
    }

    private CalendarPrintLayout Layout => _month.GetActive() ? CalendarPrintLayout.Month : CalendarPrintLayout.Agenda;

    private CalendarPrintRangeKind RangeKind
        => _range.GetSelected() is var index && index < RangeKinds.Length ? RangeKinds[index] : CalendarPrintRangeKind.CurrentView;

    private CalendarPrintOptions CreateOptions()
        => new(
            Layout,
            RangeKind,
            _from.Date ?? _context.CurrentViewStart,
            _to.Date ?? _context.CurrentViewEnd,
            _location.GetActive(),
            _description.GetActive(),
            _declined.GetActive(),
            _color.GetActive());

    private void Refresh()
    {
        if (!_ready) return;

        var options = CreateOptions();
        var (start, end) = CalendarPrintRange.Resolve(options, _context);
        _error = CalendarPrintRange.Validate(options.Layout, start, end);

        var custom = options.RangeKind == CalendarPrintRangeKind.Custom;
        _from.Row.SetVisible(custom);
        _to.Row.SetVisible(custom);
        _descriptionRow.SetSensitive(options.Layout == CalendarPrintLayout.Agenda);

        _range.SetSubtitle(_error is null ? CalendarPrintRange.Describe(options.Layout, start, end, null) : string.Empty);
        _validation.SetText(_error ?? string.Empty);
        _validation.SetVisible(_error is not null);

        _savePdf.SetSensitive(_error is null);
        _form.Refresh();
    }

    private static Adw.ActionRow CheckRow(string title, Gtk.CheckButton check)
    {
        var row = Adw.ActionRow.New();
        row.SetUseMarkup(false);
        row.SetTitle(title);
        check.SetValign(Gtk.Align.Center);
        WinoA11y.Label(check, title);
        row.AddPrefix(check);
        row.SetActivatableWidget(check);
        return row;
    }

    /// <summary>A row with a button showing a date; a click opens the date picker popover.</summary>
    private sealed class DateRow : IDisposable
    {
        private readonly Gtk.Button _button = Gtk.Button.New();
        private readonly WinoDatePickerPopover _popover;
        private readonly IDisposable _clicked;
        private readonly EventHandler<DateOnly> _picked;
        private readonly string _title;
        private DateOnly? _date;

        public DateRow(string title, DayOfWeek firstDayOfWeek)
        {
            _title = title;
            Row = Adw.ActionRow.New();
            Row.SetUseMarkup(false);
            Row.SetTitle(title);
            _button.SetValign(Gtk.Align.Center);
            WinoA11y.HasPopup(_button);
            Row.AddSuffix(_button);
            Row.SetActivatableWidget(_button);
            _popover = new WinoDatePickerPopover(_button) { FirstDayOfWeek = firstDayOfWeek };
            _picked = (_, date) => Pick(date);
            _popover.DateSelected += _picked;
            _clicked = GtkSignals.OnClicked(_button, () =>
            {
                _popover.SelectedDate = _date;
                _popover.Popup();
            });
        }

        public Adw.ActionRow Row { get; }

        public DateOnly? Date
        {
            get => _date;
            set
            {
                _date = value;
                var text = value is { } date ? date.ToDateTime(TimeOnly.MinValue).ToString("d", CultureInfo.CurrentCulture) : _title;
                _button.SetLabel(text);
                WinoA11y.Rename(_button, value is null ? _title : $"{_title}: {text}");
            }
        }

        public event Action? Changed;

        /// <summary>A pick as the popover makes it, for checks without a pointer.</summary>
        public void Pick(DateOnly date)
        {
            Date = date;
            Changed?.Invoke();
        }

        public void Dispose()
        {
            _clicked.Dispose();
            _popover.DateSelected -= _picked;
            Changed = null;
            _popover.Dispose();
        }
    }

#if DEBUG
    private static readonly string[] DebugRangeNames = ["current", "today", "week", "month", "custom"];

    internal static string? DebugDescribe()
    {
        if (_current is not { } dialog) return null;
        var options = dialog.CreateOptions();
        var (start, end) = CalendarPrintRange.Resolve(options, dialog._context);
        return string.Create(CultureInfo.InvariantCulture,
            $"layout={options.Layout} range={options.RangeKind} from={options.From:yyyy-MM-dd} to={options.To:yyyy-MM-dd} resolved={start:yyyy-MM-dd}..{end:yyyy-MM-dd}\n" +
            $"caption='{dialog._range.GetSubtitle()}' validation='{(dialog._validation.GetVisible() ? dialog._validation.GetText() : string.Empty)}' customVisible={dialog._from.Row.GetVisible()}\n" +
            $"location={options.IncludeLocation} description={options.IncludeDescription} descriptionEnabled={dialog._descriptionRow.GetSensitive()} declined={options.IncludeDeclined} color={options.PrintInColor}\n" +
            $"printEnabled={dialog._error is null} pdfEnabled={dialog._savePdf.GetSensitive()} context={dialog._context.CurrentViewStart:yyyy-MM-dd}..{dialog._context.CurrentViewEnd:yyyy-MM-dd} today={dialog._context.Today:yyyy-MM-dd} firstDay={dialog._context.FirstDayOfWeek}");
    }

    /// <summary>
    /// <c>layout agenda|month</c>, <c>range current|today|week|month|custom</c>, <c>from|to yyyy-MM-dd</c>,
    /// <c>location|description|declined|color on|off</c> through the widgets; <c>print</c>, <c>pdf</c>, <c>cancel</c>.
    /// </summary>
    internal static bool DebugApply(string verb, string[] args)
    {
        if (_current is not { } dialog) return false;
        var value = args.Length > 0 ? args[0] : string.Empty;
        switch (verb)
        {
            case "layout" when value is "agenda" or "month":
                (value == "month" ? dialog._month : dialog._agenda).SetActive(true);
                return true;
            case "range" when Array.IndexOf(DebugRangeNames, value) is var index && index >= 0:
                dialog._range.SetSelected((uint)index);
                return true;
            case "from" or "to" when DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date):
                (verb == "from" ? dialog._from : dialog._to).Pick(date);
                return true;
            case "location" or "description" or "declined" or "color" when value is "on" or "off":
                var check = verb switch
                {
                    "location" => dialog._location,
                    "description" => dialog._description,
                    "declined" => dialog._declined,
                    _ => dialog._color
                };
                check.SetActive(value == "on");
                return true;
            case "print":
                dialog._form.DebugConfirm();
                return true;
            case "pdf":
                if (!dialog._savePdf.GetSensitive()) return false;
                dialog._savePdf.Activate();
                return true;
            case "cancel":
                dialog._form.Close(false);
                return true;
            default:
                return false;
        }
    }
#endif
}
