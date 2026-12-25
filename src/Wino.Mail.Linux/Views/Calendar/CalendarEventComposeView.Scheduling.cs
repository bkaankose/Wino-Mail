using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;

namespace Wino.Mail.Linux.Views.Calendar;

/// <summary>The scheduling assistant in the composer (#1349): its button, the status line and the card under the time fields, and the shared calendars in the side pane.</summary>
internal sealed partial class CalendarEventComposeView
{
    private readonly Gtk.Button _findTime = Gtk.Button.New();
    private readonly Gtk.Label _findTimeText = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _availabilityStatus = Gtk.Label.New(string.Empty);
    private readonly Gtk.Box _schedulingHost = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Box _sharedCalendars = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
    private readonly Gtk.Box _sharedCalendarList = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
    private SchedulingAssistantView? _scheduling;
    private BindingScope? _sharedCalendarScope;

    private Gtk.Box BuildScheduling(Gtk.Box when)
    {
        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        content.Append(WinoIcons.Label(WinoIconGlyph.People, 16));
        content.Append(_findTimeText);
        _findTime.SetChild(content);
        _findTime.SetHalign(Gtk.Align.Start);
        _availabilityStatus.AddCssClass("caption");
        _availabilityStatus.SetXalign(0);
        _availabilityStatus.SetWrap(true);
        _availabilityStatus.SetWrapMode(Pango.WrapMode.WordChar);
        _availabilityStatus.AccessibleRole = Gtk.AccessibleRole.Status;
        _schedulingHost.SetVisible(false);
        when.Append(_findTime);
        when.Append(_availabilityStatus);

        // Below the glyph row, not inside it: a horizontal row takes the card's height at its smallest width as its own
        // minimum, which leaves a gap under the card.
        _schedulingHost.SetMarginStart(32);
        var section = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        section.Append(Row(WinoIconGlyph.Clock, when));
        section.Append(_schedulingHost);
        return section;
    }

    private void BuildSharedCalendars(Gtk.Box side)
    {
        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var icon = WinoIcons.Label(WinoIconGlyph.People, 16);
        icon.AddCssClass("dim-label");
        var title = Gtk.Label.New(Translator.SchedulingAssistant_SharedWithYou);
        title.AddCssClass("heading");
        title.SetXalign(0);
        header.Append(icon);
        header.Append(title);
        _sharedCalendars.Append(header);
        _sharedCalendars.Append(_sharedCalendarList);
        side.Append(_sharedCalendars);
    }

    private void BindScheduling()
    {
        var scheduling = ViewModel.Scheduling;
        var bind = Bind.For(scheduling);
        bind.BindText(_findTimeText, nameof(SchedulingAssistantViewModel.ToggleText), static vm => vm.ToggleText);
        bind.BindCommand(_findTime, scheduling.ToggleCommand);
        bind.Bind(nameof(SchedulingAssistantViewModel.StatusText), static vm => vm.StatusText, text =>
        {
            _availabilityStatus.SetText(text);
            _availabilityStatus.SetVisible(scheduling.HasStatus);
        });
        bind.BindCssClass(_availabilityStatus, "error", nameof(SchedulingAssistantViewModel.HasConflict), static vm => vm.HasConflict);
        bind.Bind(nameof(SchedulingAssistantViewModel.IsOpen), static vm => vm.IsOpen, isOpen =>
        {
            if (isOpen && _scheduling is null) _schedulingHost.Append((_scheduling = Bindings.Own(new SchedulingAssistantView(scheduling, Dispatcher, ReportError))).Root);
            _schedulingHost.SetVisible(isOpen);
        });
        bind.Bind(nameof(SchedulingAssistantViewModel.SharedCalendars), static vm => vm.SharedCalendars, ApplySharedCalendars);
    }

    private void ApplySharedCalendars(List<SchedulingSharedCalendarViewModel> calendars)
    {
        _sharedCalendarScope?.Dispose();
        var scope = _sharedCalendarScope = Bindings.Own(new BindingScope());
        while (_sharedCalendarList.GetFirstChild() is { } child) _sharedCalendarList.Remove(child);
        foreach (var calendar in calendars)
        {
            var dot = new CalendarColorDot();
            dot.SetColor(calendar.ColorHex, calendar.Name);
            var text = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
            text.SetValign(Gtk.Align.Center);
            text.Append(Line(calendar.Name));
            if (calendar.HasOwner)
            {
                var owner = Line(calendar.OwnerAddress);
                owner.AddCssClass("caption");
                owner.AddCssClass("dim-label");
                text.Append(owner);
            }
            var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            content.Append(dot.Root);
            content.Append(text);
            var check = Gtk.CheckButton.New();
            check.SetChild(content);
            check.SetTooltipText(calendar.HasOwner ? $"{calendar.Name}\n{calendar.OwnerAddress}" : calendar.Name);
            WinoA11y.Rename(check, calendar.HasOwner ? $"{calendar.Name}, {calendar.OwnerAddress}" : calendar.Name);
            new GtkBinder<SchedulingSharedCalendarViewModel>(calendar, scope, Dispatcher, ReportError)
                .BindActive(check, nameof(SchedulingSharedCalendarViewModel.IsShown), static item => item.IsShown, static (item, value) => item.IsShown = value);
            _sharedCalendarList.Append(check);
        }
        _sharedCalendars.SetVisible(calendars.Count > 0);

        static Gtk.Label Line(string text)
        {
            var label = Gtk.Label.New(text);
            label.SetXalign(0);
            label.SetEllipsize(Pango.EllipsizeMode.End);
            return label;
        }
    }

#if DEBUG
    internal string DescribeScheduling()
        => $"open={ViewModel.Scheduling.IsOpen} button='{_findTimeText.GetText()}' status='{_availabilityStatus.GetText()}' statusVisible={_availabilityStatus.GetVisible()} conflict={_availabilityStatus.HasCssClass("error")} " +
           $"start={ViewModel.StartDate:yyyy-MM-dd} {ViewModel.StartTime:hh\\:mm} end={ViewModel.EndDate:yyyy-MM-dd} {ViewModel.EndTime:hh\\:mm} " +
           $"shared=[{string.Join(", ", ViewModel.Scheduling.SharedCalendars.Select(static calendar => $"{calendar.Name}={calendar.IsShown}"))}] {_scheduling?.Describe()}";

    /// <summary>The pointer and keyboard paths of the timeline, which assistive technology cannot produce.</summary>
    internal void DebugTimeline(string command, double position)
    {
        if (_scheduling is not { } scheduling) return;
        switch (command)
        {
            case "click": scheduling.Timeline.DebugClick(position); break;
            case "left": scheduling.Timeline.DebugKey(Gdk.Constants.KEY_Left); break;
            case "right": scheduling.Timeline.DebugKey(Gdk.Constants.KEY_Right); break;
        }
    }
#endif
}
